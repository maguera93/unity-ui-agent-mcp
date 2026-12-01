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
    /// EditMode tests for set_target_design: validation, stored resolution and the error messages.
    /// Fixtures are written to a temporary folder outside the repository and deleted afterwards.
    /// </summary>
    [TestFixture]
    public class TargetCommandsTests
    {
        string _folder;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "uiagent-target-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            EditorPrefs.DeleteKey(TargetCommands.StorageKey);
        }

        [TearDown]
        public void TearDown()
        {
            EditorPrefs.DeleteKey(TargetCommands.StorageKey);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        [Test]
        public void SetTargetDesign_StoresPathAndResolution()
        {
            var png = WritePng("mockup.png", 64, 32);

            var result = Exec("set_target_design", new JObject { ["path"] = png });

            Assert.AreEqual(64, (int)result["width"]);
            Assert.AreEqual(32, (int)result["height"]);
            Assert.AreEqual(png, (string)result["path"]);

            var stored = TargetCommands.Current();
            Assert.IsNotNull(stored, "the target is stored in EditorPrefs");
            Assert.AreEqual(png, stored.Path);
            Assert.AreEqual(64, stored.Width);
            Assert.AreEqual(32, stored.Height);
        }

        [Test]
        public void SetTargetDesign_JpgIsAccepted()
        {
            var jpg = WriteJpg("mockup.jpg", 40, 20);

            var result = Exec("set_target_design", new JObject { ["path"] = jpg });

            Assert.AreEqual(40, (int)result["width"]);
            Assert.AreEqual(20, (int)result["height"]);
        }

        [Test]
        public void SetTargetDesign_SecondCallReplacesTheFirst()
        {
            Exec("set_target_design", new JObject { ["path"] = WritePng("a.png", 64, 32) });
            var second = WritePng("b.png", 10, 12);

            Exec("set_target_design", new JObject { ["path"] = second });

            var stored = TargetCommands.Current();
            Assert.AreEqual(second, stored.Path);
            Assert.AreEqual(10, stored.Width);
            Assert.AreEqual(12, stored.Height);
        }

        [Test]
        public void SetTargetDesign_MissingPathParameter_Throws()
        {
            var error = Assert.Throws<ArgumentException>(() => Exec("set_target_design", new JObject()));

            StringAssert.Contains("needs 'path'", error.Message);
            Assert.IsNull(TargetCommands.Current(), "nothing is stored on failure");
        }

        [Test]
        public void SetTargetDesign_MissingFile_ThrowsActionableError()
        {
            var missing = Path.Combine(_folder, "nope.png");

            var error = Assert.Throws<ArgumentException>(() => Exec("set_target_design", new JObject { ["path"] = missing }));

            StringAssert.Contains("No file found at", error.Message);
            StringAssert.Contains("Pass the path of an existing PNG or JPG mockup", error.Message);
            Assert.IsNull(TargetCommands.Current(), "nothing is stored on failure");
        }

        [Test]
        public void SetTargetDesign_UnsupportedExtension_Throws()
        {
            var gif = Path.Combine(_folder, "mockup.gif");
            File.WriteAllBytes(gif, new byte[] { 0x47, 0x49, 0x46 });

            var error = Assert.Throws<ArgumentException>(() => Exec("set_target_design", new JObject { ["path"] = gif }));

            StringAssert.Contains("Unsupported mockup format '.gif'", error.Message);
        }

        [Test]
        public void SetTargetDesign_CorruptImage_ThrowsActionableError()
        {
            var broken = Path.Combine(_folder, "broken.png");
            File.WriteAllBytes(broken, new byte[] { 1, 2, 3, 4, 5 });

            var error = Assert.Throws<ArgumentException>(() => Exec("set_target_design", new JObject { ["path"] = broken }));

            StringAssert.Contains("is not a readable image", error.Message);
            Assert.IsNull(TargetCommands.Current(), "nothing is stored on failure");
        }

        [Test]
        public void SetTargetDesign_IsRegisteredInCommandRegistry()
        {
            CollectionAssert.Contains(new System.Collections.Generic.List<string>(CommandRegistry.Names), "set_target_design");
        }

        [Test]
        public void SetTargetDesign_FitsRootCanvasScalerToTargetResolution()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var canvas = CreateCanvas("Canvas", true);
            var png = WritePng("mockup.png", 64, 32);

            var result = Exec("set_target_design", new JObject { ["path"] = png });

            var scaler = canvas.GetComponent<CanvasScaler>();
            Assert.AreEqual(CanvasScaler.ScaleMode.ScaleWithScreenSize, scaler.uiScaleMode);
            Assert.AreEqual(new Vector2(64, 32), scaler.referenceResolution);
            Assert.AreEqual(1, (int)result["canvasesAdjusted"]);
        }

        [Test]
        public void SetTargetDesign_AddsCanvasScalerWhenMissing()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var canvas = CreateCanvas("Canvas", false);
            var png = WritePng("mockup.png", 10, 12);

            Exec("set_target_design", new JObject { ["path"] = png });

            var scaler = canvas.GetComponent<CanvasScaler>();
            Assert.IsNotNull(scaler, "a CanvasScaler is added to the root canvas");
            Assert.AreEqual(new Vector2(10, 12), scaler.referenceResolution);
        }

        [Test]
        public void SetTargetDesign_CanvasChangeIsUndoable()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var canvas = CreateCanvas("Canvas", true);
            var png = WritePng("mockup.png", 64, 32);

            Exec("set_target_design", new JObject { ["path"] = png });
            Assert.AreEqual(new Vector2(64, 32), canvas.GetComponent<CanvasScaler>().referenceResolution);

            Undo.PerformUndo();

            var scaler = canvas.GetComponent<CanvasScaler>();
            Assert.AreEqual(CanvasScaler.ScaleMode.ConstantPixelSize, scaler.uiScaleMode, "Ctrl+Z restores the scaler mode");
        }

        [Test]
        public void SetTargetDesign_WithoutCanvas_AdjustsZeroCanvases()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var png = WritePng("mockup.png", 64, 32);

            var result = Exec("set_target_design", new JObject { ["path"] = png });

            Assert.AreEqual(0, (int)result["canvasesAdjusted"]);
        }

        static Canvas CreateCanvas(string name, bool withScaler)
        {
            var go = new GameObject(name, typeof(Canvas));
            go.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            if (withScaler)
            {
                var scaler = go.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            }

            return go.GetComponent<Canvas>();
        }

        string WritePng(string name, int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var path = Path.Combine(_folder, name);
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            return path;
        }

        string WriteJpg(string name, int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            var path = Path.Combine(_folder, name);
            File.WriteAllBytes(path, texture.EncodeToJPG());
            UnityEngine.Object.DestroyImmediate(texture);
            return path;
        }

        static JToken Exec(string command, JObject parameters)
        {
            return CommandRegistry.Execute(command, parameters);
        }
    }
}
