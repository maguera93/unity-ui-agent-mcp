using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// Asset commands. import_font makes a .ttf or .otf under Assets into a Unity Font and, when
    /// TextMeshPro is installed, a TMP Font Asset named "&lt;name&gt; SDF.asset" next to it.
    /// Asset changes do not go through Undo, so a failed call deletes what it created itself.
    /// </summary>
    static class AssetCommands
    {
        static readonly string[] FontExtensions = { ".ttf", ".otf" };
        const string FontAssetTypeName = "TMPro.TMP_FontAsset, Unity.TextMeshPro";

        public static JToken ImportFont(JObject p)
        {
            var path = JsonParams.String(p, "path");
            var generateTmp = JsonParams.Bool(p, "tmpFontAsset", true);
            var replace = JsonParams.Bool(p, "replace", false);

            if (!path.StartsWith("Assets/", StringComparison.Ordinal))
            {
                throw new ArgumentException($"path '{path}' must be inside the project's Assets folder, e.g. 'Assets/Fonts/Inter.ttf'. Copy the font file into Assets first.");
            }

            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (!FontExtensions.Contains(extension))
            {
                throw new ArgumentException($"Unsupported font file '{path}'. Use a .ttf or .otf file.");
            }

            var font = LoadFont(path);
            if (font == null)
            {
                throw new ArgumentException($"No Font found at '{path}'. Check the path, and that the file is a valid .ttf or .otf inside Assets.");
            }

            var result = new JObject { ["font"] = path, ["tmpFontAsset"] = null };
            if (!generateTmp)
            {
                return result;
            }

            var fontAssetType = Type.GetType(FontAssetTypeName);
            if (fontAssetType == null)
            {
                result["note"] = "TextMeshPro is not installed, so only the Unity Font was imported. Install com.unity.textmeshpro to generate a TMP Font Asset.";
                return result;
            }

            // Without TMP Essential Resources, TextMeshPro would open its modal importer window.
            // Checked before anything is deleted, so a retry finds the project as it was.
            TmpReflection.RequireEssentials();

            var assetPath = path.Substring(0, path.LastIndexOf('/') + 1) + Path.GetFileNameWithoutExtension(path) + " SDF.asset";
            if (AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath) != null)
            {
                if (!replace)
                {
                    throw new ArgumentException($"A TMP Font Asset already exists at '{assetPath}'. Pass replace=true to regenerate it (the old asset is deleted), or rename the font file.");
                }

                AssetDatabase.DeleteAsset(assetPath);
            }

            CreateTmpFontAsset(fontAssetType, font, assetPath);
            result["tmpFontAsset"] = assetPath;
            return result;
        }

        /// <summary>
        /// import_sprite: makes a .png under Assets a Single sprite. "border": [left, bottom, right, top]
        /// in pixels turns it into a 9-slice sprite; without it the current border is kept.
        /// </summary>
        public static JToken ImportSprite(JObject p)
        {
            var path = JsonParams.String(p, "path");
            var pixelsPerUnit = JsonParams.Int(p, "pixelsPerUnit", 100);

            if (!path.StartsWith("Assets/", StringComparison.Ordinal))
            {
                throw new ArgumentException($"path '{path}' must be inside the project's Assets folder, e.g. 'Assets/UI/panel.png'. Copy the PNG into Assets first.");
            }

            if (!string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Unsupported image '{path}'. Use a .png file.");
            }

            // A PNG written to disk but not yet imported has no importer: import it now, as LoadFont does.
            if (!(AssetImporter.GetAtPath(path) is TextureImporter) && File.Exists(Path.GetFullPath(Path.Combine(Application.dataPath, "..", path))))
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            }

            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer))
            {
                throw new ArgumentException($"No image found at '{path}'. Check the path, and that the PNG is inside Assets.");
            }

            importer.GetSourceTextureWidthAndHeight(out var width, out var height);
            var border = JsonParams.Has(p, "border") ? ReadBorder(p["border"]) : importer.spriteBorder;

            if (border.x < 0 || border.y < 0 || border.z < 0 || border.w < 0
                || border.x + border.z > width || border.y + border.w > height)
            {
                throw new ArgumentException($"border [{border.x}, {border.y}, {border.z}, {border.w}] does not fit the image ({width}x{height}): left + right must be at most {width} and bottom + top at most {height}. Use smaller values.");
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spriteBorder = border;
            importer.spritePixelsPerUnit = pixelsPerUnit;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.SaveAndReimport();

            return new JObject
            {
                ["sprite"] = path,
                ["border"] = new JArray(border.x, border.y, border.z, border.w),
                ["sliced"] = border != Vector4.zero,
                ["pixelsPerUnit"] = pixelsPerUnit,
                ["width"] = width,
                ["height"] = height,
            };
        }

        static Vector4 ReadBorder(JToken value)
        {
            if (!(value is JArray array) || array.Count != 4 || array.Any(v => v.Type != JTokenType.Integer && v.Type != JTokenType.Float))
            {
                throw new ArgumentException("border must be an array of four numbers: [left, bottom, right, top] in pixels, e.g. [16, 16, 16, 16].");
            }

            return new Vector4((float)array[0], (float)array[1], (float)array[2], (float)array[3]);
        }

        static Font LoadFont(string path)
        {
            // A file copied into Assets on disk may not be imported yet; import it before loading.
            var font = AssetDatabase.LoadAssetAtPath<Font>(path);
            if (font == null && File.Exists(Path.GetFullPath(Path.Combine(Application.dataPath, "..", path))))
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                font = AssetDatabase.LoadAssetAtPath<Font>(path);
            }

            return font;
        }

        static void CreateTmpFontAsset(Type fontAssetType, Font font, string assetPath)
        {
            // TMP_FontAsset.CreateFontAsset(Font) is the same call the Font Asset Creator uses with its defaults.
            var create = fontAssetType.GetMethod("CreateFontAsset", new[] { typeof(Font) });
            var asset = create?.Invoke(null, new object[] { font }) as ScriptableObject;
            if (asset == null)
            {
                throw new ArgumentException("TextMeshPro could not generate a Font Asset from this font. Check the font file, or create the asset with Window > TextMeshPro > Font Asset Creator.");
            }

            try
            {
                AssetDatabase.CreateAsset(asset, assetPath);

                // The material and the dynamic atlas belong to the asset; store them as sub-assets so they survive reimport.
                var material = fontAssetType.GetProperty("material")?.GetValue(asset) as Material;
                if (material != null)
                {
                    AssetDatabase.AddObjectToAsset(material, asset);
                }

                if (fontAssetType.GetProperty("atlasTextures")?.GetValue(asset) is Texture2D[] atlases)
                {
                    foreach (var atlas in atlases.Where(a => a != null))
                    {
                        AssetDatabase.AddObjectToAsset(atlas, asset);
                    }
                }

                AssetDatabase.SaveAssets();
            }
            catch
            {
                // Nothing half-made is left behind: the caller gets the error, not a stray asset.
                AssetDatabase.DeleteAsset(assetPath);
                throw;
            }
        }
    }
}
