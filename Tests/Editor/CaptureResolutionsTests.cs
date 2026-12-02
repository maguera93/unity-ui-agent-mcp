using System;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// EditMode tests for capture_game_view with "resolutions": one capture per size, in order,
    /// on the same background, and bad lists are rejected before anything is rendered.
    /// </summary>
    [TestFixture]
    public class CaptureResolutionsTests
    {
        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void Resolutions_ReturnsOneCapturePerSizeInOrder()
        {
            var result = CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["resolutions"] = new JArray(new JArray(64, 32), new JArray(32, 64)),
                ["background"] = "#FF0000",
            });

            var captures = (JArray)result["captures"];
            Assert.AreEqual(2, captures.Count);
            Assert.AreEqual(64, (int)captures[0]["width"]);
            Assert.AreEqual(32, (int)captures[0]["height"]);
            Assert.AreEqual(32, (int)captures[1]["width"]);
            Assert.AreEqual(64, (int)captures[1]["height"]);
        }

        [Test]
        public void Resolutions_EachPngHasItsOwnSizeAndTheSharedBackground()
        {
            var result = CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["resolutions"] = new JArray(new JArray(40, 20), new JArray(20, 40)),
                ["background"] = "#00FF00",
            });

            foreach (var capture in (JArray)result["captures"])
            {
                var width = (int)capture["width"];
                var height = (int)capture["height"];
                var texture = Decode((string)capture["pngBase64"]);

                Assert.AreEqual(width, texture.width);
                Assert.AreEqual(height, texture.height);
                AssertColor(texture.GetPixel(0, 0), Color.green);
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void Resolutions_DuplicateSizesAreCapturedTwice()
        {
            var result = CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["resolutions"] = new JArray(new JArray(32, 32), new JArray(32, 32)),
            });

            var captures = (JArray)result["captures"];
            Assert.AreEqual(2, captures.Count);
            Assert.AreNotEqual((string)captures[0]["file"], (string)captures[1]["file"], "each capture has its own file");
        }

        [Test]
        public void Resolutions_NotAnArrayIsRejected()
        {
            var ex = Assert.Throws<ArgumentException>(() => CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["resolutions"] = "1920x1080",
            }));

            StringAssert.Contains("non-empty array", ex.Message);
        }

        [Test]
        public void Resolutions_EmptyListIsRejected()
        {
            Assert.Throws<ArgumentException>(() => CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["resolutions"] = new JArray(),
            }));
        }

        [Test]
        public void Resolutions_MoreThanEightIsRejected()
        {
            var list = new JArray();
            for (var i = 0; i < 9; i++)
            {
                list.Add(new JArray(64, 64));
            }

            var ex = Assert.Throws<ArgumentException>(() => CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["resolutions"] = list,
            }));

            StringAssert.Contains("at most 8", ex.Message);
        }

        [Test]
        public void Resolutions_BadPairShapeIsRejected()
        {
            var ex = Assert.Throws<ArgumentException>(() => CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["resolutions"] = new JArray(new JArray(64, 64), new JArray(64)),
            }));

            StringAssert.Contains("resolutions[1]", ex.Message);
        }

        [Test]
        public void Resolutions_FractionalSizeIsRejected()
        {
            Assert.Throws<ArgumentException>(() => CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["resolutions"] = new JArray { new JArray(64.5, 64) },
            }));
        }

        [Test]
        public void Resolutions_SizeOutOfRangeIsRejectedBeforeRendering()
        {
            var ex = Assert.Throws<ArgumentException>(() => CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["resolutions"] = new JArray(new JArray(64, 64), new JArray(8, 8)),
            }));

            StringAssert.Contains("resolutions[1] is 8x8", ex.Message);
        }

        [Test]
        public void Resolutions_CannotBeCombinedWithWidthHeightRegionOrMaxSide()
        {
            foreach (var key in new[] { "width", "height", "region", "maxSide" })
            {
                var parameters = new JObject { ["resolutions"] = new JArray { new JArray(64, 64) } };
                parameters[key] = key == "region" ? new JArray(0, 0, 8, 8) : (JToken)32;

                var ex = Assert.Throws<ArgumentException>(() => CommandRegistry.Execute("capture_game_view", parameters));
                StringAssert.Contains($"'{key}' cannot be combined", ex.Message);
            }
        }

        static Texture2D Decode(string base64)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            Assert.IsTrue(ImageConversion.LoadImage(texture, Convert.FromBase64String(base64)), "the capture is a valid PNG");
            return texture;
        }

        static void AssertColor(Color actual, Color expected)
        {
            Assert.AreEqual(expected.r, actual.r, 0.02f, "red");
            Assert.AreEqual(expected.g, actual.g, 0.02f, "green");
            Assert.AreEqual(expected.b, actual.b, 0.02f, "blue");
        }
    }
}
