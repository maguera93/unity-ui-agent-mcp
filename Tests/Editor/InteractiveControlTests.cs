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
    /// Interactive controls created through create_ui_element: Toggle and Slider (SP4 H5.1.1).
    /// InputField, Dropdown and ScrollRect are covered when their commands land.
    /// </summary>
    [TestFixture]
    public class InteractiveControlTests
    {
        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        }

        [Test]
        public void CreateToggle_HasToggleWithBackgroundCheckmarkAndLabel()
        {
            Exec("create_ui_element", @"{""type"": ""toggle"", ""name"": ""Sound"", ""text"": ""Sound on""}");

            var toggle = GameObject.Find("Canvas/Sound")?.GetComponent<Toggle>();
            Assert.IsNotNull(toggle, "toggle component added to the root");
            Assert.IsNotNull(toggle.targetGraphic, "background is the target graphic");
            Assert.IsNotNull(toggle.graphic, "checkmark is the toggle graphic");
            Assert.IsNotNull(GameObject.Find("Canvas/Sound/Checkmark"), "checkmark child exists");
            Assert.AreEqual("Sound on", GetText("Canvas/Sound/Label"), "label text is applied");
        }

        [Test]
        public void CreateToggle_IsOnDefaultsToFalse_AndCanBeSet()
        {
            Exec("create_ui_element", @"{""type"": ""toggle"", ""name"": ""Sound""}");
            Assert.IsFalse(GameObject.Find("Canvas/Sound").GetComponent<Toggle>().isOn);

            Exec("update_ui_element", @"{""path"": ""Canvas/Sound"", ""isOn"": true}");
            Assert.IsTrue(GameObject.Find("Canvas/Sound").GetComponent<Toggle>().isOn);
        }

        [Test]
        public void CreateSlider_HasSliderWithFillAndHandle()
        {
            Exec("create_ui_element", @"{""type"": ""slider"", ""name"": ""Volume""}");

            var slider = GameObject.Find("Canvas/Volume")?.GetComponent<Slider>();
            Assert.IsNotNull(slider, "slider component added to the root");
            Assert.IsNotNull(slider.fillRect, "fillRect is wired");
            Assert.IsNotNull(slider.handleRect, "handleRect is wired");
            Assert.IsNotNull(slider.targetGraphic, "handle image is the target graphic");
            Assert.IsNotNull(GameObject.Find("Canvas/Volume/Fill Area/Fill"), "fill child exists");
            Assert.IsNotNull(GameObject.Find("Canvas/Volume/Handle Slide Area/Handle"), "handle child exists");
        }

        [Test]
        public void CreateSlider_AppliesRangeAndValue()
        {
            Exec("create_ui_element", @"{""type"": ""slider"", ""name"": ""Volume"", ""minValue"": 0, ""maxValue"": 10, ""wholeNumbers"": true, ""value"": 7}");

            var slider = GameObject.Find("Canvas/Volume").GetComponent<Slider>();
            Assert.AreEqual(0f, slider.minValue);
            Assert.AreEqual(10f, slider.maxValue);
            Assert.IsTrue(slider.wholeNumbers);
            Assert.AreEqual(7f, slider.value);
        }

        [Test]
        public void CreateSlider_RejectsMinNotBelowMax()
        {
            var error = ExecError("create_ui_element", @"{""type"": ""slider"", ""minValue"": 5, ""maxValue"": 5}");

            StringAssert.Contains("minValue", error);
            Assert.IsNull(GameObject.Find("Canvas/Slider"), "a failed create leaves nothing behind");
        }

        [Test]
        public void ValueOnNonSlider_SaysToUseTypeSlider()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Plain""}");

            var error = ExecError("update_ui_element", @"{""path"": ""Canvas/Plain"", ""value"": 0.5}");

            StringAssert.Contains("Use type slider", error);
        }

        [Test]
        public void BuildTree_CreatesToggleAndSliderNodes()
        {
            var result = Exec("build_ui_tree", @"{""root"": {""type"": ""panel"", ""name"": ""Settings"", ""children"": [
                {""type"": ""toggle"", ""name"": ""Music""},
                {""type"": ""slider"", ""name"": ""Volume"", ""value"": 0.25}]}}");

            Assert.AreEqual(3, (int)result["createdCount"]);
            Assert.IsNotNull(GameObject.Find("Canvas/Settings/Music").GetComponent<Toggle>());
            Assert.AreEqual(0.25f, GameObject.Find("Canvas/Settings/Volume").GetComponent<Slider>().value, 0.0001f);
        }

        [Test]
        public void Undo_RemovesToggle()
        {
            Exec("create_ui_element", @"{""type"": ""toggle"", ""name"": ""Sound""}");

            Undo.PerformUndo();

            Assert.IsNull(GameObject.Find("Canvas/Sound"));
        }

        static string GetText(string path)
        {
            var go = GameObject.Find(path);
            var graphic = go == null ? null : TextComponents.Find(go, includeChildren: false);
            return graphic == null ? null : TextComponents.GetText(graphic);
        }

        static JToken Exec(string command, string json)
        {
            return CommandRegistry.Execute(command, JObject.Parse(json));
        }

        static string ExecError(string command, string json)
        {
            try
            {
                Exec(command, json);
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }
    }
}
