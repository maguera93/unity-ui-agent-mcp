using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// set_target_design(path): stores the mockup the agent has to reproduce, together with its resolution.
    ///
    /// The target is kept per project in EditorPrefs, keyed by the project's Assets folder, so two
    /// projects on the same machine do not share their target. Nothing in the scene is modified,
    /// so there is nothing to undo.
    /// </summary>
    static class TargetCommands
    {
        static readonly string[] SupportedExtensions = { ".png", ".jpg", ".jpeg" };

        /// <summary>EditorPrefs key that holds the target of the open project.</summary>
        public static string StorageKey => "UiAgent.TargetDesign:" + Application.dataPath;

        public static JToken SetTargetDesign(JObject p)
        {
            var requested = JsonParams.String(p, "path");
            if (string.IsNullOrWhiteSpace(requested))
            {
                throw new ArgumentException("set_target_design needs 'path': the path of the mockup image (PNG or JPG).");
            }

            var fullPath = ResolvePath(requested);
            if (!File.Exists(fullPath))
            {
                throw new ArgumentException($"No file found at '{fullPath}'. Pass the path of an existing PNG or JPG mockup.");
            }

            var extension = Path.GetExtension(fullPath).ToLowerInvariant();
            if (Array.IndexOf(SupportedExtensions, extension) < 0)
            {
                throw new ArgumentException($"Unsupported mockup format '{extension}' in '{fullPath}'. Use PNG or JPG.");
            }

            var size = ReadSize(fullPath);
            var target = new TargetDesign(fullPath, size.x, size.y);
            var adjusted = FitCanvasScalers(target);
            EditorPrefs.SetString(StorageKey, target.ToJson().ToString(Newtonsoft.Json.Formatting.None));

            var result = target.ToJson();
            result.Add("canvasesAdjusted", adjusted);
            return result;
        }

        /// <summary>
        /// Sets every root Canvas of the open scene (or Prefab Mode stage) to Scale With Screen Size
        /// with the target resolution as reference, so the UI is laid out at the mockup's size.
        /// Canvases without a CanvasScaler get one. Each change is recorded for Undo.
        /// </summary>
        static int FitCanvasScalers(TargetDesign target)
        {
            var canvases = SceneQuery.FindRootCanvases();
            if (canvases.Count == 0)
            {
                return 0;
            }

            Undo.SetCurrentGroupName("set_target_design: fit canvas scalers");
            var reference = new Vector2(target.Width, target.Height);

            foreach (var canvas in canvases)
            {
                var scaler = canvas.GetComponent<CanvasScaler>();
                if (scaler == null)
                {
                    scaler = Undo.AddComponent<CanvasScaler>(canvas.gameObject);
                }
                else
                {
                    Undo.RecordObject(scaler, "set_target_design: fit canvas scaler");
                }

                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = reference;
            }

            return canvases.Count;
        }

        /// <summary>The stored target design of this project, or null if none was set (or the stored value is unreadable).</summary>
        public static TargetDesign Current()
        {
            var stored = EditorPrefs.GetString(StorageKey, null);
            if (string.IsNullOrEmpty(stored))
            {
                return null;
            }

            try
            {
                var json = JObject.Parse(stored);
                return new TargetDesign((string)json["path"], (int)json["width"], (int)json["height"]);
            }
            catch (Exception)
            {
                return null;
            }
        }

        static string ResolvePath(string requested)
        {
            // Relative paths are taken from the project root (the folder that contains Assets/).
            var root = Path.GetDirectoryName(Application.dataPath) ?? Directory.GetCurrentDirectory();
            var combined = Path.IsPathRooted(requested) ? requested : Path.Combine(root, requested);
            return Path.GetFullPath(combined);
        }

        static Vector2Int ReadSize(string fullPath)
        {
            var bytes = File.ReadAllBytes(fullPath);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(texture, bytes) || texture.width <= 0 || texture.height <= 0)
                {
                    throw new ArgumentException($"'{fullPath}' is not a readable image. Re-export the mockup as PNG or JPG.");
                }

                return new Vector2Int(texture.width, texture.height);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        public sealed class TargetDesign
        {
            public TargetDesign(string path, int width, int height)
            {
                Path = path;
                Width = width;
                Height = height;
            }

            public string Path { get; }
            public int Width { get; }
            public int Height { get; }

            public JObject ToJson()
            {
                return new JObject
                {
                    ["path"] = Path,
                    ["width"] = Width,
                    ["height"] = Height,
                };
            }
        }
    }
}
