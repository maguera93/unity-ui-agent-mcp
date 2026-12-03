using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// capture_game_view: renders the UI to a PNG at a chosen resolution, in Edit Mode or Play Mode.
    ///
    /// Screen Space - Overlay canvases are not drawn by any camera, so they are switched to
    /// Screen Space - Camera with a temporary camera for the capture and restored afterwards.
    /// This lets the agent compare its result with the target design without entering Play Mode.
    /// </summary>
    static class CaptureCommands
    {
        const int MaxSide = 4096;

        public static JToken CaptureGameView(JObject p)
        {
            if (JsonParams.Has(p, "resolutions"))
            {
                return CaptureResolutions(p);
            }

            var defaultSize = DefaultResolution();
            var target = TargetCommands.Current();
            var usesTarget = target != null && !JsonParams.Has(p, "width") && !JsonParams.Has(p, "height");
            if (usesTarget && (target.Width > MaxSide || target.Height > MaxSide))
            {
                throw new ArgumentException($"The target design is {target.Width}x{target.Height}, larger than the {MaxSide}px capture limit. Pass 'width' and 'height' to capture a smaller size.");
            }

            var sourceWidth = Mathf.Clamp(JsonParams.Int(p, "width", (int)defaultSize.x), 16, MaxSide);
            var sourceHeight = Mathf.Clamp(JsonParams.Int(p, "height", (int)defaultSize.y), 16, MaxSide);
            var background = JsonParams.Has(p, "background")
                ? JsonParams.Color(JsonParams.String(p, "background"))
                : new Color(0.19f, 0.19f, 0.19f, 1f);

            // maxSide: scale the capture down so its longest side is at most this many pixels.
            // The UI is laid out by its CanvasScaler, so rendering at the smaller size keeps the
            // same proportions. Captures already within the limit are not changed.
            var (width, height) = ApplyMaxSide(p, sourceWidth, sourceHeight);

            // region: keep only a rectangle of the capture (pixels, origin at the top-left).
            // It is checked before rendering so a bad region fails fast.
            var region = ParseRegion(p, width, height);

            var png = Render(width, height, background);
            if (region.HasValue)
            {
                png = Crop(png, height, region.Value);
                width = region.Value.width;
                height = region.Value.height;
            }

            var directory = Path.Combine(Directory.GetCurrentDirectory(), "Temp", "UiAgent");
            Directory.CreateDirectory(directory);
            var file = Path.Combine(directory, $"capture_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
            File.WriteAllBytes(file, png);

            return new JObject
            {
                ["width"] = width,
                ["height"] = height,
                ["sourceWidth"] = sourceWidth,
                ["sourceHeight"] = sourceHeight,
                ["file"] = file,
                ["pngBase64"] = Convert.ToBase64String(png),
            };
        }

        const int MaxResolutions = 8;

        /// <summary>
        /// capture_game_view with "resolutions": [[w, h], ...] renders the UI once per size, with the same
        /// background, and returns one capture per entry in the same order. Every entry is checked before
        /// anything is rendered. "width", "height", "region" and "maxSide" cannot be combined with it.
        /// </summary>
        static JToken CaptureResolutions(JObject p)
        {
            foreach (var key in new[] { "width", "height", "region", "maxSide" })
            {
                if (JsonParams.Has(p, key))
                {
                    throw new ArgumentException($"'{key}' cannot be combined with 'resolutions'. Pass only 'resolutions' and optionally 'background'.");
                }
            }

            if (!(p["resolutions"] is JArray list) || list.Count == 0)
            {
                throw new ArgumentException("resolutions must be a non-empty array of [width, height] pairs, such as [[1920, 1080], [1280, 720]].");
            }

            if (list.Count > MaxResolutions)
            {
                throw new ArgumentException($"resolutions can hold at most {MaxResolutions} sizes per call, got {list.Count}. Split the list into several calls.");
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

            var background = JsonParams.Has(p, "background")
                ? JsonParams.Color(JsonParams.String(p, "background"))
                : new Color(0.19f, 0.19f, 0.19f, 1f);

            var directory = Path.Combine(Directory.GetCurrentDirectory(), "Temp", "UiAgent");
            Directory.CreateDirectory(directory);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");

            var captures = new JArray();
            for (var i = 0; i < sizes.Count; i++)
            {
                var (w, h) = sizes[i];
                var png = Render(w, h, background);
                var file = Path.Combine(directory, $"capture_{stamp}_{i}_{w}x{h}.png");
                File.WriteAllBytes(file, png);

                captures.Add(new JObject
                {
                    ["width"] = w,
                    ["height"] = h,
                    ["file"] = file,
                    ["pngBase64"] = Convert.ToBase64String(png),
                });
            }

            return new JObject { ["captures"] = captures };
        }

        static RectInt? ParseRegion(JObject p, int width, int height)
        {
            if (!JsonParams.Has(p, "region"))
            {
                return null;
            }

            const string Shape = "region must be [x, y, width, height] or {\"x\": .., \"y\": .., \"width\": .., \"height\": ..}, in pixels of the capture with the origin at the top-left.";
            int x, y, w, h;
            if (p["region"] is JArray array && array.Count == 4)
            {
                x = (int)array[0];
                y = (int)array[1];
                w = (int)array[2];
                h = (int)array[3];
            }
            else if (p["region"] is JObject obj && obj["x"] != null && obj["y"] != null && obj["width"] != null && obj["height"] != null)
            {
                x = (int)obj["x"];
                y = (int)obj["y"];
                w = (int)obj["width"];
                h = (int)obj["height"];
            }
            else
            {
                throw new ArgumentException(Shape);
            }

            if (w <= 0 || h <= 0 || x < 0 || y < 0 || x + w > width || y + h > height)
            {
                throw new ArgumentException($"region [{x}, {y}, {w}, {h}] is outside the {width}x{height} capture. {Shape}");
            }

            return new RectInt(x, y, w, h);
        }

        static byte[] Crop(byte[] png, int height, RectInt region)
        {
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(source, png))
                {
                    throw new InvalidOperationException("The capture could not be decoded for cropping.");
                }

                // GetPixels uses a bottom-left origin; the region is given from the top-left.
                var pixels = source.GetPixels(region.x, height - region.y - region.height, region.width, region.height);
                var cropped = new Texture2D(region.width, region.height, TextureFormat.RGBA32, false);
                try
                {
                    cropped.SetPixels(pixels);
                    cropped.Apply();
                    return cropped.EncodeToPNG();
                }
                finally
                {
                    Object.DestroyImmediate(cropped);
                }
            }
            finally
            {
                Object.DestroyImmediate(source);
            }
        }

        static (int width, int height) ApplyMaxSide(JObject p, int width, int height)
        {
            if (!JsonParams.Has(p, "maxSide"))
            {
                return (width, height);
            }

            var maxSide = JsonParams.Int(p, "maxSide", 0);
            if (maxSide < 16)
            {
                throw new ArgumentException($"maxSide must be at least 16 pixels, got {maxSide}.");
            }

            var longest = Mathf.Max(width, height);
            if (longest <= maxSide)
            {
                return (width, height);
            }

            var scale = (float)maxSide / longest;
            return (Mathf.Max(1, Mathf.RoundToInt(width * scale)), Mathf.Max(1, Mathf.RoundToInt(height * scale)));
        }

        static Vector2 DefaultResolution()
        {
            // With a target design set (set_target_design), capture at the mockup's size so the
            // result can be compared pixel by pixel with it.
            var target = TargetCommands.Current();
            if (target != null)
            {
                return new Vector2(target.Width, target.Height);
            }

            var canvas = SceneQuery.FindRootCanvases().FirstOrDefault();
            var scaler = canvas != null ? canvas.GetComponent<CanvasScaler>() : null;

            if (scaler != null && scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize)
            {
                return scaler.referenceResolution;
            }

            return new Vector2(1080f, 1920f);
        }

        static byte[] Render(int width, int height, Color background)
        {
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var previousActive = RenderTexture.active;

            var editingPrefab = SceneQuery.IsEditingPrefab;
            var cameraObject = new GameObject("UiAgentCaptureCamera");

            // A camera only renders the objects of its own scene. In Prefab Mode the prefab lives
            // in a preview scene, so the capture camera has to be moved (and scoped) there.
            // Not StageUtility.PlaceGameObjectInCurrentStage: in Prefab Mode it parents the object
            // under the prefab root, where the camera would break the render and could be saved.
            if (editingPrefab)
            {
                SceneManager.MoveGameObjectToScene(cameraObject, SceneQuery.CurrentScene());
            }

            cameraObject.hideFlags = HideFlags.HideAndDontSave;
            var switched = new List<(Canvas canvas, RenderMode mode, Camera camera, float planeDistance)>();

            try
            {
                // 1. Background: the main camera if the scene has one, otherwise a flat colour.
                //    In Prefab Mode the main camera belongs to the scene behind the prefab, so skip it.
                RenderTexture.active = target;
                GL.Clear(true, true, background);

                var main = editingPrefab ? null : Camera.main;
                if (main != null)
                {
                    var previousTarget = main.targetTexture;
                    main.targetTexture = target;
                    main.Render();
                    main.targetTexture = previousTarget;
                }

                // 2. UI: draw every root canvas through a temporary camera on top of the background.
                var uiCamera = cameraObject.AddComponent<Camera>();
                uiCamera.enabled = false;
                uiCamera.clearFlags = CameraClearFlags.Nothing;
                uiCamera.orthographic = true;
                uiCamera.nearClipPlane = 0.01f;
                uiCamera.farClipPlane = 100f;
                uiCamera.cullingMask = ~0;
                uiCamera.targetTexture = target;
                if (editingPrefab)
                {
                    var scene = SceneQuery.CurrentScene();
                    uiCamera.scene = scene;
                    uiCamera.overrideSceneCullingMask = EditorSceneManager.GetSceneCullingMask(scene);
                }

                foreach (var canvas in SceneQuery.FindRootCanvases())
                {
                    if (canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                    {
                        continue;
                    }

                    switched.Add((canvas, canvas.renderMode, canvas.worldCamera, canvas.planeDistance));
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = uiCamera;
                    canvas.planeDistance = 1f;
                    RefreshScaler(canvas);
                }

                Canvas.ForceUpdateCanvases();
                uiCamera.Render();

                // 3. Read the pixels back.
                RenderTexture.active = target;
                var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();
                var png = texture.EncodeToPNG();
                Object.DestroyImmediate(texture);
                return png;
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
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(cameraObject);
            }
        }

        /// <summary>
        /// CanvasScaler only recalculates the scale in OnEnable/Update, so toggle it to apply
        /// the new render size immediately.
        /// </summary>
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
