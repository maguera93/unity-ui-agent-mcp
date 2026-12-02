using System;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// EditMode tests for corner_radius. A 1000x1000 panel with cornerRadius 120 is captured and
    /// compared with a committed reference capture by SSIM on luminance; a square panel is the control.
    /// Two environment variables regenerate committed files after an intended change:
    /// UIAGENT_WRITE_ASSETS=1 rewrites Editor/Assets/RoundedRect.png and its importer settings, and
    /// UIAGENT_WRITE_REFERENCE=1 rewrites Tests/Editor/Reference/rounded_panel_r200.png. Commit the results.
    /// </summary>
    [TestFixture]
    public class RoundedCornerTests
    {
        // SSIM scale is -1..1. Thresholds are fixed; see the task notes for the observed values.
        const double MinRoundedSsim = 0.98;
        const double MaxSquareSsim = 0.97;
        // The canvas scales the UI into the 256 px capture, so the panel and its radius are large
        // enough that the corners stay visible after scaling.
        const int PanelPx = 800;
        const int RadiusPx = 200;
        const string ReferenceRelativePath = "Tests/Editor/Reference/rounded_panel_r200.png";

        [OneTimeSetUp]
        public void WriteAssetsWhenRequested()
        {
            if (Environment.GetEnvironmentVariable("UIAGENT_WRITE_ASSETS") != "1")
            {
                return;
            }

            var png = Path.Combine(PackageRoot(), "Editor", "Assets", "RoundedRect.png");
            Directory.CreateDirectory(Path.GetDirectoryName(png));
            File.WriteAllBytes(png, RoundedPng(RoundedSprite.BaseRadius));

            AssetDatabase.ImportAsset(RoundedSprite.AssetPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(RoundedSprite.AssetPath);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spriteBorder = new Vector4(RoundedSprite.BaseRadius, RoundedSprite.BaseRadius, RoundedSprite.BaseRadius, RoundedSprite.BaseRadius);
            importer.spritePixelsPerUnit = 100;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
        }

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void PackageSprite_IsImportedAsNineSliceWithCornerBorder()
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(RoundedSprite.AssetPath);
            Assert.IsNotNull(importer, "the package ships Editor/Assets/RoundedRect.png");
            Assert.AreEqual(TextureImporterType.Sprite, importer.textureType);
            Assert.AreEqual(SpriteImportMode.Single, importer.spriteImportMode);
            Assert.AreEqual(new Vector4(64, 64, 64, 64), importer.spriteBorder, "border equals the 64 px corner");
            Assert.IsFalse(importer.mipmapEnabled, "UI sprites have no mipmaps");
            Assert.AreEqual(new Vector4(64, 64, 64, 64), RoundedSprite.Load().border);
        }

        [Test]
        public void RoundedPanel_UsesMultiplierThatKeepsTheRadius()
        {
            var card = CreatePanel(RadiusPx);

            Assert.AreEqual(Image.Type.Sliced, card.type);
            Assert.AreEqual(RoundedSprite.BaseRadius / (float)RadiusPx, card.pixelsPerUnitMultiplier, 1e-5f,
                "pixelsPerUnitMultiplier = 64 / cornerRadius");
        }

        [Test]
        public void RoundedPanel_MatchesCommittedReference()
        {
            var capture = CapturePanel(RadiusPx);
            var reference = LoadReference(capture, mayWrite: true);

            var score = Ssim(Luminance(capture), Luminance(reference), capture.width, capture.height);

            Assert.GreaterOrEqual(score, MinRoundedSsim,
                $"rounded panel SSIM {score:F4} is below {MinRoundedSsim}. Check the package sprite, or rewrite the reference if the change is intended (see the class summary).");
        }

        [Test]
        public void SquarePanel_DoesNotMatchTheRoundedReference()
        {
            var square = CapturePanel(0);
            var reference = LoadReference(square, mayWrite: false);

            var score = Ssim(Luminance(square), Luminance(reference), square.width, square.height);

            Assert.Less(score, MaxSquareSsim,
                $"square panel SSIM {score:F4} is not below {MaxSquareSsim}: the control would not show that the corners matter.");
        }

        [Test]
        public void CornerRadius_ErrorsSayWhatToDo()
        {
            var text = Exec("create_ui_element", @"{""type"": ""text"", ""name"": ""Caption""}") as JObject;
            Assert.IsNotNull(text);

            var onText = ExecError("update_ui_element", new JObject { ["path"] = (string)text["path"], ["cornerRadius"] = 12 });
            StringAssert.Contains("has no Image for cornerRadius. Use type panel, image or button.", onText ?? "");

            var negative = ExecError("create_ui_element", @"{""type"": ""panel"", ""name"": ""Neg"", ""cornerRadius"": -3}");
            StringAssert.Contains("cornerRadius must be 0 or a positive number of pixels, got -3.", negative ?? "");

            var both = ExecError("create_ui_element", @"{""type"": ""panel"", ""name"": ""Both"", ""cornerRadius"": 8, ""sprite"": ""Assets/none.png""}");
            StringAssert.Contains("pass either sprite or cornerRadius", both ?? "");
        }

        Image CreatePanel(int cornerRadius)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var created = Exec("create_ui_element", new JObject
            {
                ["type"] = "panel",
                ["name"] = "Card",
                ["sizeDelta"] = new JArray(PanelPx, PanelPx),
                ["color"] = "#FFFFFF",
                ["cornerRadius"] = cornerRadius,
            });

            var card = SceneQuery.FindOrThrow((string)created["path"]).GetComponent<Image>();
            Debug.Log("[RoundedDiag] radius=" + cornerRadius + " canvas=" + card.canvas.name + " scaleFactor=" + card.canvas.scaleFactor
                + " renderMode=" + card.canvas.renderMode + " sprite=" + (card.sprite == null ? "null" : card.sprite.name)
                + " override=" + (card.overrideSprite == null ? "null" : card.overrideSprite.name)
                + " type=" + card.type + " multiplier=" + card.pixelsPerUnitMultiplier + " rect=" + ((RectTransform)card.transform).rect);
            return card;
        }

        Texture2D CapturePanel(int cornerRadius)
        {
            CreatePanel(cornerRadius);

            var result = Exec("capture_game_view", new JObject
            {
                ["width"] = 256,
                ["height"] = 256,
                ["background"] = "#000000",
            });

            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            Assert.IsTrue(texture.LoadImage(Convert.FromBase64String((string)result["pngBase64"])), "the capture is a readable PNG");
            LogCorner(cornerRadius, texture);
            return texture;
        }

        /// <summary>Finds the panel's bright box in the capture and logs the pixel at its true corner (min + 2 px).</summary>
        static void LogCorner(int cornerRadius, Texture2D texture)
        {
            var pixels = texture.GetPixels32();
            var w = texture.width;
            var h = texture.height;
            var minX = w; var minY = h; var maxX = -1; var maxY = -1;
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var c = pixels[y * w + x];
                    if (0.299f * c.r + 0.587f * c.g + 0.114f * c.b > 128f)
                    {
                        minX = Math.Min(minX, x); minY = Math.Min(minY, y);
                        maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
                    }
                }
            }

            if (maxX < 0)
            {
                Debug.Log("[RoundedDiag] radius=" + cornerRadius + " no bright panel found in capture");
                return;
            }

            var s = pixels[(minY + 2) * w + (minX + 2)];
            var corner = pixels[minY * w + minX];
            Debug.Log("[RoundedDiag] radius=" + cornerRadius + " capture=" + w + "x" + h + " box=(" + minX + "," + minY + ")-(" + maxX + "," + maxY
                + ") size=" + (maxX - minX + 1) + "x" + (maxY - minY + 1)
                + " sample(min+2)=rgba(" + s.r + "," + s.g + "," + s.b + "," + s.a + ") corner(min)=rgba(" + corner.r + "," + corner.g + "," + corner.b + "," + corner.a + ")");

            var dir = Environment.GetEnvironmentVariable("UIAGENT_DIAG_DIR");
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, "capture_r" + cornerRadius + ".png"), texture.EncodeToPNG());
            }
        }
        static Texture2D LoadReference(Texture2D capture, bool mayWrite)
        {
            var path = Path.Combine(PackageRoot(), ReferenceRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (mayWrite && Environment.GetEnvironmentVariable("UIAGENT_WRITE_REFERENCE") == "1")
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, capture.EncodeToPNG());
            }

            Assert.IsTrue(File.Exists(path), $"No reference capture at {path}. Run once with UIAGENT_WRITE_REFERENCE=1 and commit the file.");

            var reference = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            Assert.IsTrue(reference.LoadImage(File.ReadAllBytes(path)), "the reference is a readable PNG");
            Assert.AreEqual(capture.width, reference.width, "the reference has the capture size");
            Assert.AreEqual(capture.height, reference.height, "the reference has the capture size");
            return reference;
        }

        static string PackageRoot()
        {
            return UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(RoundedCornerTests).Assembly).resolvedPath;
        }

        /// <summary>The package sprite: a (2R+2) square, white, anti-aliased rounded corners of radius R.</summary>
        static byte[] RoundedPng(int radius)
        {
            var size = 2 * radius + 2;
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var alpha = (byte)Mathf.RoundToInt(Coverage(x + 0.5f, y + 0.5f, size, radius) * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, alpha);
                }
            }

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.SetPixels32(pixels);
            texture.Apply();
            var bytes = texture.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(texture);
            return bytes;
        }

        /// <summary>Anti-aliased coverage of a size x size square with rounded corners, from the signed distance to the shape.</summary>
        static float Coverage(float x, float y, int size, int radius)
        {
            var half = size * 0.5f;
            var qx = Mathf.Abs(x - half) - (half - radius);
            var qy = Mathf.Abs(y - half) - (half - radius);
            var outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
            var distance = outside + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
            return Mathf.Clamp01(0.5f - distance);
        }

        static float[] Luminance(Texture2D texture)
        {
            var pixels = texture.GetPixels32();
            var values = new float[pixels.Length];
            for (var i = 0; i < pixels.Length; i++)
            {
                values[i] = 0.299f * pixels[i].r + 0.587f * pixels[i].g + 0.114f * pixels[i].b;
            }

            return values;
        }

        /// <summary>Mean SSIM over all 8x8 windows (Wang et al. 2004) for 8-bit luminance.</summary>
        static double Ssim(float[] a, float[] b, int width, int height)
        {
            const int window = 8;
            const double c1 = 6.5025;   // (0.01 * 255)^2
            const double c2 = 58.5225;  // (0.03 * 255)^2
            double total = 0;
            var count = 0;

            for (var y = 0; y + window <= height; y++)
            {
                for (var x = 0; x + window <= width; x++)
                {
                    double sumA = 0, sumB = 0, sumAA = 0, sumBB = 0, sumAB = 0;
                    for (var j = 0; j < window; j++)
                    {
                        for (var i = 0; i < window; i++)
                        {
                            var index = (y + j) * width + (x + i);
                            double va = a[index], vb = b[index];
                            sumA += va;
                            sumB += vb;
                            sumAA += va * va;
                            sumBB += vb * vb;
                            sumAB += va * vb;
                        }
                    }

                    const double n = window * window;
                    var meanA = sumA / n;
                    var meanB = sumB / n;
                    var varA = sumAA / n - meanA * meanA;
                    var varB = sumBB / n - meanB * meanB;
                    var cov = sumAB / n - meanA * meanB;

                    total += (2 * meanA * meanB + c1) * (2 * cov + c2)
                             / ((meanA * meanA + meanB * meanB + c1) * (varA + varB + c2));
                    count++;
                }
            }

            return total / count;
        }

        static JToken Exec(string command, JObject parameters)
        {
            return CommandRegistry.Execute(command, parameters);
        }

        static JToken Exec(string command, string json)
        {
            return CommandRegistry.Execute(command, JObject.Parse(json));
        }

        static string ExecError(string command, JObject parameters)
        {
            try
            {
                Exec(command, parameters);
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }

        static string ExecError(string command, string json)
        {
            return ExecError(command, JObject.Parse(json));
        }
    }
}
