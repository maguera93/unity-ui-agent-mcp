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
    /// EditMode tests for capture_game_view's max_side: the longest side is scaled down to the limit,
    /// captures already within it are unchanged, and a limit below 16 px is rejected.
    /// </summary>
    [TestFixture]
    public class CaptureMaxSideTests
    {
        string _folder;

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            _folder = Path.Combine(Path.GetTempPath(), "uiagent-maxside-tests-" + Guid.NewGuid().ToString("N"));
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
        public void MaxSide_ScalesLongestSideAndKeepsProportions()
        {
            var result = CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["width"] = 400,
                ["height"] = 200,
                ["max_side"] = 100,
            });

            Assert.AreEqual(100, (int)result["width"]);
            Assert.AreEqual(50, (int)result["height"]);
            Assert.AreEqual(400, (int)result["sourceWidth"]);
            Assert.AreEqual(200, (int)result["sourceHeight"]);
            AssertPngSize(result, 100, 50);
        }

        [Test]
        public void MaxSide_LargerThanCapture_LeavesSizeUnchanged()
        {
            var result = CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["width"] = 64,
                ["height"] = 32,
                ["max_side"] = 100,
            });

            Assert.AreEqual(64, (int)result["width"]);
            Assert.AreEqual(32, (int)result["height"]);
            AssertPngSize(result, 64, 32);
        }

        [Test]
        public void MaxSide_AppliesToTargetResolution()
        {
            SetTarget(400, 200);

            var result = CommandRegistry.Execute("capture_game_view", new JObject { ["max_side"] = 100 });

            Assert.AreEqual(100, (int)result["width"]);
            Assert.AreEqual(50, (int)result["height"]);
            Assert.AreEqual(400, (int)result["sourceWidth"]);
        }

        [Test]
        public void MaxSide_BelowMinimum_ThrowsActionableError()
        {
            var error = Assert.Throws<ArgumentException>(() => CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["max_side"] = 8,
            }));

            StringAssert.Contains("max_side must be at least 16 pixels", error.Message);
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
