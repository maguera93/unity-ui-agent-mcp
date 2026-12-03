using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// EditMode tests for check_layout: overlapping siblings, elements past the edge or fully off screen,
    /// reported at each requested resolution, with the canvas restored afterwards.
    /// </summary>
    [TestFixture]
    public class LayoutCheckTests
    {
        Canvas _canvas;

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var go = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler));
            _canvas = go.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        }

        [TearDown]
        public void TearDown()
        {
            if (_canvas != null)
            {
                UnityEngine.Object.DestroyImmediate(_canvas.gameObject);
            }
        }

        [Test]
        public void OverlapAndOffScreen_AreDetectedAtBothResolutions()
        {
            // A and B are siblings that overlap; Off sits at x=400, past both 200px and 100px wide captures.
            Panel("A", 10, 10, 50, 50);
            Panel("B", 30, 30, 50, 50);
            Panel("Off", 400, 10, 50, 50);

            var checks = (JArray)Check((200, 200), (100, 100))["checks"];

            Assert.AreEqual(2, checks.Count);
            foreach (var check in checks)
            {
                var issues = (JArray)check["issues"];
                Assert.IsTrue(Has(issues, "overlap", "Canvas/A"), $"overlap A/B at {check["width"]}x{check["height"]}");
                Assert.IsTrue(Has(issues, "offScreen", "Canvas/Off"), $"off-screen element at {check["width"]}x{check["height"]}");
            }
        }

        [Test]
        public void OverlapPartnerIsReported()
        {
            Panel("A", 10, 10, 50, 50);
            Panel("B", 30, 30, 50, 50);

            var issues = (JArray)Check((200, 200))["checks"][0]["issues"];

            var overlap = issues.Single(i => (string)i["type"] == "overlap");
            Assert.AreEqual("Canvas/A", (string)overlap["path"]);
            Assert.AreEqual("Canvas/B", (string)overlap["other"]);
        }

        [Test]
        public void PartlyOutside_IsOutOfBoundsNotOffScreen()
        {
            // x=170..220 in a 200px capture: past the edge, but still partly on screen.
            Panel("Edge", 170, 10, 50, 50);

            var issues = (JArray)Check((200, 200))["checks"][0]["issues"];

            Assert.IsTrue(Has(issues, "outOfBounds", "Canvas/Edge"));
            Assert.IsFalse(Has(issues, "offScreen", "Canvas/Edge"));
        }

        [Test]
        public void CleanLayout_ReportsNoIssues()
        {
            Panel("A", 10, 10, 50, 50);
            Panel("B", 100, 10, 50, 50);

            var check = Check((200, 200))["checks"][0];

            Assert.AreEqual(0, ((JArray)check["issues"]).Count);
            Assert.AreEqual(2, (int)check["elements"]);
        }

        [Test]
        public void ChildInsideParent_IsNotAnOverlap()
        {
            var panel = Panel("Panel", 10, 10, 100, 100);
            var child = new GameObject("Child", typeof(RectTransform), typeof(Image));
            child.transform.SetParent(panel.transform, false);
            var rt = (RectTransform)child.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(20f, 20f);
            rt.anchoredPosition = new Vector2(5f, -5f);

            var issues = (JArray)Check((200, 200))["checks"][0]["issues"];

            Assert.AreEqual(0, issues.Count, "a child inside its parent is intended");
        }

        [Test]
        public void Check_RestoresTheOverlayCanvas()
        {
            Panel("A", 10, 10, 50, 50);

            Check((200, 200));

            Assert.AreEqual(RenderMode.ScreenSpaceOverlay, _canvas.renderMode);
            Assert.IsNull(_canvas.worldCamera, "the temporary camera is not left on the canvas");
        }

        [Test]
        public void Check_MissingResolutionsIsRejected()
        {
            var ex = Assert.Throws<ArgumentException>(() => CommandRegistry.Execute("check_layout", new JObject()));

            StringAssert.Contains("non-empty array", ex.Message);
        }

        [Test]
        public void Check_MoreThanEightSizesIsRejected()
        {
            var ex = Assert.Throws<ArgumentException>(() => Check(Enumerable.Repeat((64, 64), 9).ToArray()));

            StringAssert.Contains("at most 8", ex.Message);
        }

        [Test]
        public void Check_SizeOutOfRangeIsRejected()
        {
            var ex = Assert.Throws<ArgumentException>(() => Check((8, 8)));

            StringAssert.Contains("resolutions[0] is 8x8", ex.Message);
        }

        static JObject Check(params (int width, int height)[] sizes)
        {
            var resolutions = new JArray();
            foreach (var size in sizes)
            {
                resolutions.Add(new JArray(size.width, size.height));
            }

            return (JObject)CommandRegistry.Execute("check_layout", new JObject { ["resolutions"] = resolutions });
        }

        static bool Has(JArray issues, string type, string path)
        {
            return issues.Any(i => (string)i["type"] == type && (string)i["path"] == path);
        }

        GameObject Panel(string name, float x, float y, float width, float height)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_canvas.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(width, height);
            rt.anchoredPosition = new Vector2(x, -y);
            return go;
        }
    }
}
