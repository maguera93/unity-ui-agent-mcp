using System;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// EditMode tests for capture_game_view's region: the result is the cropped rectangle, given
    /// in pixels with the origin at the top-left, in array or object form, and bad regions are rejected.
    /// </summary>
    [TestFixture]
    public class CaptureRegionTests
    {
        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void Region_OriginIsTopLeft_TopRegionIsTheLightBar()
        {
            // A white bar covers the top half of a 64x64 capture over a black background.
            CreateTopBar(64, 64);

            var top = CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["width"] = 64,
                ["height"] = 64,
                ["background"] = "#000000",
                ["region"] = new JArray(0, 0, 64, 16),
            });
            var bottom = CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["width"] = 64,
                ["height"] = 64,
                ["background"] = "#000000",
                ["region"] = new JArray(0, 48, 64, 16),
            });

            Assert.Greater(AverageBrightness(top), 0.9f, "the top region is inside the light bar");
            Assert.Less(AverageBrightness(bottom), 0.1f, "the bottom region is the dark background");
        }

        [Test]
        public void Region_Array_ReturnsCroppedSizeAndPixels()
        {
            var result = CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["width"] = 64,
                ["height"] = 32,
                ["background"] = "#FF0000",
                ["region"] = new JArray(4, 2, 20, 10),
            });

            Assert.AreEqual(20, (int)result["width"]);
            Assert.AreEqual(10, (int)result["height"]);
            AssertPngIsSolid(result, 20, 10, Color.red);
        }

        [Test]
        public void Region_Object_IsAcceptedLikeArray()
        {
            var result = CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["width"] = 64,
                ["height"] = 32,
                ["background"] = "#FF0000",
                ["region"] = new JObject { ["x"] = 0, ["y"] = 0, ["width"] = 8, ["height"] = 4 },
            });

            Assert.AreEqual(8, (int)result["width"]);
            Assert.AreEqual(4, (int)result["height"]);
            AssertPngIsSolid(result, 8, 4, Color.red);
        }

        [Test]
        public void Region_AppliesAfterMaxSide()
        {
            var result = CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["width"] = 400,
                ["height"] = 200,
                ["maxSide"] = 100,
                ["region"] = new JArray(0, 0, 50, 25),
            });

            Assert.AreEqual(50, (int)result["width"]);
            Assert.AreEqual(25, (int)result["height"]);
            Assert.AreEqual(400, (int)result["sourceWidth"]);
        }

        [Test]
        public void Region_OutsideCapture_ThrowsActionableError()
        {
            var error = Assert.Throws<ArgumentException>(() => CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["width"] = 64,
                ["height"] = 32,
                ["region"] = new JArray(60, 0, 10, 10),
            }));

            StringAssert.Contains("is outside the 64x32 capture", error.Message);
            StringAssert.Contains("origin at the top-left", error.Message);
        }

        [Test]
        public void Region_WrongShape_ThrowsActionableError()
        {
            var error = Assert.Throws<ArgumentException>(() => CommandRegistry.Execute("capture_game_view", new JObject
            {
                ["width"] = 64,
                ["height"] = 32,
                ["region"] = new JArray(1, 2, 3),
            }));

            StringAssert.Contains("region must be [x, y, width, height]", error.Message);
        }

        static void CreateTopBar(int width, int height)
        {
            var canvasObject = new GameObject("Canvas", typeof(Canvas));
            canvasObject.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(width, height);

            var bar = new GameObject("Bar", typeof(RectTransform), typeof(Image));
            bar.transform.SetParent(canvasObject.transform, false);
            var rect = (RectTransform)bar.transform;
            rect.anchorMin = new Vector2(0, 1);
            rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(width, height / 2f);
            bar.GetComponent<Image>().color = Color.white;
        }

        static float AverageBrightness(JToken result)
        {
            var bytes = Convert.FromBase64String((string)result["pngBase64"]);
            var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Assert.IsTrue(ImageConversion.LoadImage(decoded, bytes), "the capture is a valid PNG");
                var pixels = decoded.GetPixels();
                var sum = 0f;
                foreach (var pixel in pixels)
                {
                    sum += (pixel.r + pixel.g + pixel.b) / 3f;
                }

                return sum / pixels.Length;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(decoded);
            }
        }

        static void AssertPngIsSolid(JToken result, int width, int height, Color expected)
        {
            var bytes = Convert.FromBase64String((string)result["pngBase64"]);
            var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Assert.IsTrue(ImageConversion.LoadImage(decoded, bytes), "the capture is a valid PNG");
                Assert.AreEqual(width, decoded.width, "PNG width");
                Assert.AreEqual(height, decoded.height, "PNG height");

                var pixels = decoded.GetPixels();
                foreach (var pixel in pixels)
                {
                    Assert.AreEqual(expected.r, pixel.r, 0.02f, "red channel");
                    Assert.AreEqual(expected.g, pixel.g, 0.02f, "green channel");
                    Assert.AreEqual(expected.b, pixel.b, 0.02f, "blue channel");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(decoded);
            }
        }
    }
}
