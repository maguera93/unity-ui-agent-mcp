using System;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// EditMode tests for capture_game_view with a target design set: the capture takes the
    /// mockup's size unless the caller passes width and height explicitly.
    /// </summary>
    [TestFixture]
    public class CaptureTargetTests
    {
        string _folder;

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            _folder = Path.Combine(Path.GetTempPath(), "uiagent-capture-tests-" + Guid.NewGuid().ToString("N"));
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
        public void Capture_WithTarget_UsesMockupResolution()
        {
            SetTarget(64, 32);

            var result = CommandRegistry.Execute("capture_game_view", new JObject());

            Assert.AreEqual(64, (int)result["width"]);
            Assert.AreEqual(32, (int)result["height"]);
            AssertPngSize(result, 64, 32);
        }

        [Test]
        public void Capture_WithTargetAndExplicitSize_ExplicitSizeWins()
        {
            SetTarget(64, 32);

            var result = CommandRegistry.Execute("capture_game_view", new JObject { ["width"] = 100, ["height"] = 50 });

            Assert.AreEqual(100, (int)result["width"]);
            Assert.AreEqual(50, (int)result["height"]);
            AssertPngSize(result, 100, 50);
        }

        [Test]
        public void Capture_TargetAboveCaptureLimit_ThrowsActionableError()
        {
            SetTarget(5000, 100);

            var error = Assert.Throws<ArgumentException>(() => CommandRegistry.Execute("capture_game_view", new JObject()));

            StringAssert.Contains("5000x100", error.Message);
            StringAssert.Contains("Pass 'width' and 'height'", error.Message);
        }

        void SetTarget(int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var path = Path.Combine(_folder, $"mockup_{width}x{height}.png");
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);

            CommandRegistry.Execute("set_target_design", new JObject { ["path"] = path });
        }

        static void AssertPngSize(JToken result, int width, int height)
        {
            var bytes = Convert.FromBase64String((string)result["pngBase64"]);
            var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Assert.IsTrue(ImageConversion.LoadImage(decoded, bytes), "the capture is a valid PNG");
                Assert.AreEqual(width, decoded.width, "PNG width");
                Assert.AreEqual(height, decoded.height, "PNG height");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(decoded);
            }
        }
    }
}
