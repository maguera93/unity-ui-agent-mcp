using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// check_layout: lays the UI out at each given resolution and reports visible elements that
    /// overlap a sibling, extend past the screen edge ("outOfBounds") or lie fully off screen ("offScreen").
    ///
    /// Read-only: each Screen Space - Overlay root is switched to a camera rendering into a temporary
    /// texture of the requested size, so the positions are the real ones at that size. The canvases,
    /// their scalers and the temporary objects are restored afterwards, and nothing is written to the
    /// scene or to the assets. Camera and World canvases are not checked.
    /// </summary>
    static class LayoutCheck
    {
        const int MaxSizes = 8;
        const int MaxSide = 4096;
        const float Tolerance = 0.5f;

        public static JToken Check(JObject p)
        {
            if (!(p["resolutions"] is JArray list) || list.Count == 0)
            {
                throw new ArgumentException("resolutions must be a non-empty array of [width, height] pairs, such as [[1920, 1080], [1280, 720]].");
            }

            if (list.Count > MaxSizes)
            {
                throw new ArgumentException($"resolutions can hold at most {MaxSizes} sizes per call, got {list.Count}. Split the list into several calls.");
            }

            var sizes = new List<(int width, int height)>();
            for (var i = 0; i < list.Count; i++)
            {
                if (!(list[i] is JArray pair) || pair.Count != 2 || pair.Any(v => v.Type != JTokenType.Integer))
                {
                    throw new ArgumentException($"resolutions[{i}] must be [width, height] in whole pixels.");
                }

                var w = (int)pair[0];
                var h = (int)pair[1];
                if (w < 16 || h < 16 || w > MaxSide || h > MaxSide)
                {
                    throw new ArgumentException($"resolutions[{i}] is {w}x{h}; each side must be between 16 and {MaxSide} pixels.");
                }

                sizes.Add((w, h));
            }

            var checks = new JArray();
            foreach (var (width, height) in sizes)
            {
                checks.Add(CheckAt(width, height));
            }

            return new JObject { ["checks"] = checks };
        }

        static JObject CheckAt(int width, int height)
        {
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var cameraObject = new GameObject("UiAgentLayoutCheckCamera") { hideFlags = HideFlags.HideAndDontSave };
            var switched = new List<(Canvas canvas, RenderMode mode, Camera camera, float planeDistance)>();
            var issues = new JArray();
            var counted = 0;

            try
            {
                var uiCamera = cameraObject.AddComponent<Camera>();
                uiCamera.enabled = false;
                uiCamera.clearFlags = CameraClearFlags.Nothing;
                uiCamera.orthographic = true;
                uiCamera.nearClipPlane = 0.01f;
                uiCamera.farClipPlane = 100f;
                uiCamera.cullingMask = ~0;
                uiCamera.targetTexture = target;

                var roots = SceneQuery.FindRootCanvases().Where(c => c.renderMode == RenderMode.ScreenSpaceOverlay).ToList();
                foreach (var canvas in roots)
                {
                    switched.Add((canvas, canvas.renderMode, canvas.worldCamera, canvas.planeDistance));
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = uiCamera;
                    canvas.planeDistance = 1f;
                    RefreshScaler(canvas);
                }

                Canvas.ForceUpdateCanvases();

                // Screen rectangles of every visible Graphic under the switched roots, in pixels of the target.
                var elements = new List<(RectTransform rect, Rect screen, string path)>();
                var seen = new HashSet<RectTransform>();
                var corners = new Vector3[4];
                foreach (var canvas in roots)
                {
                    foreach (var graphic in canvas.GetComponentsInChildren<Graphic>(false))
                    {
                        if (!graphic.isActiveAndEnabled || graphic.color.a <= 0f || graphic.canvas == null)
                        {
                            continue;
                        }

                        if (!roots.Contains(graphic.canvas.rootCanvas) || !seen.Add(graphic.rectTransform))
                        {
                            continue;
                        }

                        graphic.rectTransform.GetWorldCorners(corners);
                        var minX = float.MaxValue;
                        var minY = float.MaxValue;
                        var maxX = float.MinValue;
                        var maxY = float.MinValue;
                        foreach (var corner in corners)
                        {
                            var s = RectTransformUtility.WorldToScreenPoint(uiCamera, corner);
                            minX = Mathf.Min(minX, s.x);
                            minY = Mathf.Min(minY, s.y);
                            maxX = Mathf.Max(maxX, s.x);
                            maxY = Mathf.Max(maxY, s.y);
                        }

                        var screen = Rect.MinMaxRect(minX, minY, maxX, maxY);
                        if (screen.width <= 0f || screen.height <= 0f)
                        {
                            continue;
                        }

                        elements.Add((graphic.rectTransform, screen, SceneQuery.GetPath(graphic.transform)));
                    }
                }

                counted = elements.Count;

                foreach (var e in elements)
                {
                    var r = e.screen;
                    if (r.xMax < 0f || r.yMax < 0f || r.xMin > width || r.yMin > height)
                    {
                        issues.Add(Issue("offScreen", e.path, null));
                    }
                    else if (r.xMin < -Tolerance || r.yMin < -Tolerance || r.xMax > width + Tolerance || r.yMax > height + Tolerance)
                    {
                        issues.Add(Issue("outOfBounds", e.path, null));
                    }
                }

                // Overlaps are checked between siblings only: children inside their parent are intended.
                for (var i = 0; i < elements.Count; i++)
                {
                    for (var j = i + 1; j < elements.Count; j++)
                    {
                        var a = elements[i];
                        var b = elements[j];
                        if (a.rect.parent != b.rect.parent)
                        {
                            continue;
                        }

                        var overlapW = Mathf.Min(a.screen.xMax, b.screen.xMax) - Mathf.Max(a.screen.xMin, b.screen.xMin);
                        var overlapH = Mathf.Min(a.screen.yMax, b.screen.yMax) - Mathf.Max(a.screen.yMin, b.screen.yMin);
                        if (overlapW > Tolerance && overlapH > Tolerance)
                        {
                            issues.Add(Issue("overlap", a.path, b.path));
                        }
                    }
                }
            }
            finally
            {
                foreach (var entry in switched)
                {
                    if (entry.canvas == null)
                    {
                        continue;
                    }

                    entry.canvas.renderMode = entry.mode;
                    entry.canvas.worldCamera = entry.camera;
                    entry.canvas.planeDistance = entry.planeDistance;
                    RefreshScaler(entry.canvas);
                }

                Canvas.ForceUpdateCanvases();
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }

            return new JObject
            {
                ["width"] = width,
                ["height"] = height,
                ["elements"] = counted,
                ["issues"] = issues,
            };
        }

        static JObject Issue(string type, string path, string other)
        {
            var issue = new JObject { ["type"] = type, ["path"] = path };
            if (other != null)
            {
                issue["other"] = other;
            }

            return issue;
        }

        /// <summary>CanvasScaler only recalculates the scale in OnEnable/Update, so toggle it to apply the new size.</summary>
        static void RefreshScaler(Canvas canvas)
        {
            var scaler = canvas.GetComponent<CanvasScaler>();
            if (scaler != null && scaler.enabled)
            {
                scaler.enabled = false;
                scaler.enabled = true;
            }
        }
    }
}
