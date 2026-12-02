using System;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// EditMode tests for import_sprite: a PNG under Assets becomes a Single sprite whose border
    /// (left, bottom, right, top) makes it 9-slice; bad borders and paths are rejected with a message.
    /// The PNG is generated at test time in a throwaway folder under Assets, removed afterwards.
    /// </summary>
    [TestFixture]
    public class SpriteImportTests
    {
        const string Folder = "Assets/UiAgentSpriteTests";
        const string Png = Folder + "/panel.png";

        [SetUp]
        public void SetUp()
        {
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets", "UiAgentSpriteTests");
            }

            var texture = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            var pixels = new Color32[64 * 64];
            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new Color32(255, 255, 255, 255);
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            File.WriteAllBytes(FullPath(Png), texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(Png, ImportAssetOptions.ForceSynchronousImport);
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.Refresh();
        }

        [Test]
        public void ImportSprite_SetsSingleSpriteWithNineSliceBorder()
        {
            var result = Exec("import_sprite", new JObject
            {
                ["path"] = Png,
                ["border"] = new JArray(16, 12, 16, 12),
            });

            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(Png);
            Assert.IsNotNull(sprite, "the PNG is imported as a Sprite");
            Assert.AreEqual(new Vector4(16, 12, 16, 12), sprite.border, "border is left, bottom, right, top");
            Assert.IsTrue((bool)result["sliced"], "the result says the sprite is 9-slice");
            Assert.AreEqual(100, (int)result["pixelsPerUnit"], "pixels per unit default to 100");
        }

        [Test]
        public void ImportSprite_WithoutBorder_KeepsNoSlicing()
        {
            var result = Exec("import_sprite", new JObject { ["path"] = Png });

            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(Png);
            Assert.AreEqual(Vector4.zero, sprite.border);
            Assert.IsFalse((bool)result["sliced"]);
        }

        [Test]
        public void ImportSprite_BorderLargerThanImage_IsRejected()
        {
            var error = ExecError("import_sprite", new JObject
            {
                ["path"] = Png,
                ["border"] = new JArray(40, 0, 40, 0),
            });

            StringAssert.Contains("does not fit the image (64x64)", error ?? "");
        }

        [Test]
        public void ImportSprite_BorderWithWrongShape_IsRejected()
        {
            var error = ExecError("import_sprite", new JObject
            {
                ["path"] = Png,
                ["border"] = new JArray(8, 8),
            });

            StringAssert.Contains("border must be an array of four numbers", error ?? "");
        }

        [Test]
        public void ImportSprite_ImportsAPngWrittenToDiskButNotYetImported()
        {
            const string fresh = Folder + "/fresh.png";
            var texture = new Texture2D(8, 8, TextureFormat.RGBA32, false);
            File.WriteAllBytes(FullPath(fresh), texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            Assert.IsNull(AssetImporter.GetAtPath(fresh), "precondition: the PNG is on disk and has no importer yet");

            var result = Exec("import_sprite", new JObject { ["path"] = fresh });

            Assert.AreEqual(fresh, (string)result["sprite"]);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Sprite>(fresh), "the command imported the new PNG as a Sprite");
        }

        [Test]
        public void ImportSprite_RejectsNonPngAndPathsOutsideAssets()
        {
            StringAssert.Contains("Unsupported image", ExecError("import_sprite", new JObject { ["path"] = "Assets/UiAgentSpriteTests/panel.jpg" }) ?? "");
            StringAssert.Contains("must be inside the project's Assets folder", ExecError("import_sprite", new JObject { ["path"] = "Packages/panel.png" }) ?? "");
        }

        static string FullPath(string assetPath)
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", assetPath));
        }

        static JToken Exec(string command, JObject parameters)
        {
            return CommandRegistry.Execute(command, parameters);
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
    }
}
