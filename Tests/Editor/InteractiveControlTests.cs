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
            var toggle = GameObject.Find("Canvas/Sound").GetComponent<Toggle>();
            Assert.IsTrue(toggle.isOn);
            Assert.IsTrue(toggle.graphic.enabled, "the checkmark Image stays enabled so the Toggle can show it at runtime");
        }

        [Test]
        public void UpdateElement_ParentOfScrollRect_GoesToContent()
        {
            Exec("create_ui_element", @"{""type"": ""scrollrect"", ""name"": ""List""}");
            Exec("create_ui_element", @"{""type"": ""text"", ""name"": ""Row""}");

            Exec("update_ui_element", @"{""path"": ""Canvas/Row"", ""parent"": ""Canvas/List""}");

            Assert.IsNotNull(GameObject.Find("Canvas/List/Viewport/Content/Row"), "moved row is inside Content");
        }

        [Test]
        public void UpdateElement_TextOnScrollRect_IsNotSearchedInContent()
        {
            Exec("build_ui_tree", @"{""root"": {""type"": ""scrollrect"", ""name"": ""List"", ""children"": [{""type"": ""text"", ""name"": ""Row"", ""text"": ""old""}]}}");

            var error = ExecError("update_ui_element", @"{""path"": ""Canvas/List"", ""text"": ""new""}");

            StringAssert.Contains("has no Text component", error);
            Assert.AreEqual("old", GetText("Canvas/List/Viewport/Content/Row"), "the row keeps its text");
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
        public void UpdateSlider_WholeNumbersAndValueOnExistingSlider()
        {
            Exec("create_ui_element", @"{""type"": ""slider"", ""name"": ""Volume"", ""minValue"": 0, ""maxValue"": 10}");

            Exec("update_ui_element", @"{""path"": ""Canvas/Volume"", ""wholeNumbers"": true, ""value"": 4}");

            var slider = GameObject.Find("Canvas/Volume").GetComponent<Slider>();
            Assert.IsTrue(slider.wholeNumbers);
            Assert.AreEqual(4f, slider.value);
        }

        [Test]
        public void UpdateToggle_IsOnChangesExistingToggle()
        {
            Exec("create_ui_element", @"{""type"": ""toggle"", ""name"": ""Music""}");

            Exec("update_ui_element", @"{""path"": ""Canvas/Music"", ""isOn"": true}");

            Assert.IsTrue(GameObject.Find("Canvas/Music").GetComponent<Toggle>().isOn);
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

        [Test]
        public void CreateInputField_HasTextAreaTextAndPlaceholder()
        {
            Exec("create_ui_element", @"{""type"": ""inputfield"", ""name"": ""Name"", ""placeholder"": ""Your name"", ""text"": ""Ada""}");

            var input = GameObject.Find("Canvas/Name")?.GetComponent<InputField>();
            Assert.IsNotNull(input, "InputField added to the root");
            Assert.IsNotNull(GameObject.Find("Canvas/Name/Text Area").GetComponent<RectMask2D>(), "text area is masked");
            Assert.AreEqual("Ada", input.text, "text is applied to the entry text, not the placeholder");
            Assert.AreEqual("Your name", input.placeholder.GetComponent<Text>().text, "placeholder is applied");
        }

        [Test]
        public void UpdateInputField_CharacterLimitAndPlaceholder()
        {
            Exec("create_ui_element", @"{""type"": ""inputfield"", ""name"": ""Code""}");

            Exec("update_ui_element", @"{""path"": ""Canvas/Code"", ""characterLimit"": 4, ""placeholder"": ""PIN""}");

            var input = GameObject.Find("Canvas/Code").GetComponent<InputField>();
            Assert.AreEqual(4, input.characterLimit);
            Assert.AreEqual("PIN", input.placeholder.GetComponent<Text>().text);
        }

        [Test]
        public void CreateInputField_RejectsTmpEngine()
        {
            var error = ExecError("create_ui_element", @"{""type"": ""inputfield"", ""textEngine"": ""tmp""}");

            StringAssert.Contains("legacy UI Text", error);
        }

        [Test]
        public void CreateDropdown_HasCaptionArrowAndInactiveTemplate()
        {
            Exec("create_ui_element", @"{""type"": ""dropdown"", ""name"": ""Quality""}");

            var dropdown = GameObject.Find("Canvas/Quality")?.GetComponent<Dropdown>();
            Assert.IsNotNull(dropdown, "Dropdown added to the root");
            Assert.IsNotNull(dropdown.captionText, "caption label is wired");
            Assert.IsNotNull(dropdown.itemText, "item label is wired");
            Assert.IsNotNull(dropdown.template, "template is wired");
            Assert.IsFalse(dropdown.template.gameObject.activeSelf, "template stays inactive");
            var itemCheck = dropdown.template.Find("Viewport/Content/Item/Item Checkmark").GetComponent<Image>();
            Assert.IsTrue(itemCheck.enabled, "item checkmark stays enabled");
            Assert.IsNotNull(GameObject.Find("Canvas/Quality/Arrow"), "arrow child exists");
        }

        [Test]
        public void CreateDropdown_OptionsAndSelectedIndex()
        {
            Exec("create_ui_element", @"{""type"": ""dropdown"", ""name"": ""Quality"", ""options"": [""Low"", ""High""], ""selectedIndex"": 1}");

            var dropdown = GameObject.Find("Canvas/Quality").GetComponent<Dropdown>();
            Assert.AreEqual(2, dropdown.options.Count);
            Assert.AreEqual("High", dropdown.options[1].text);
            Assert.AreEqual(1, dropdown.value);
            Assert.AreEqual("High", GameObject.Find("Canvas/Quality/Label").GetComponent<Text>().text);
        }

        [Test]
        public void UpdateDropdown_SelectedIndexOutOfRange_Throws()
        {
            Exec("create_ui_element", @"{""type"": ""dropdown"", ""name"": ""Quality"", ""options"": [""Low""]}");

            var error = ExecError("update_ui_element", @"{""path"": ""Canvas/Quality"", ""selectedIndex"": 3}");

            StringAssert.Contains("out of range", error);
        }

        [Test]
        public void CreateDropdown_OptionsMustBeStrings()
        {
            var error = ExecError("create_ui_element", @"{""type"": ""dropdown"", ""options"": [""Low"", 2]}");

            StringAssert.Contains("must be strings", error);
        }

        [Test]
        public void CreateScrollRect_HasViewportAndVerticalContent()
        {
            Exec("create_ui_element", @"{""type"": ""scrollrect"", ""name"": ""List""}");

            var scroll = GameObject.Find("Canvas/List")?.GetComponent<ScrollRect>();
            Assert.IsNotNull(scroll, "ScrollRect added to the root");
            Assert.IsNotNull(scroll.viewport, "viewport is wired");
            Assert.IsNotNull(scroll.content, "content is wired");
            Assert.IsTrue(scroll.vertical);
            Assert.IsFalse(scroll.horizontal);
            Assert.IsNotNull(GameObject.Find("Canvas/List/Viewport").GetComponent<RectMask2D>(), "viewport is masked");
        }

        [Test]
        public void ChildrenOfScrollRect_GoIntoContent()
        {
            Exec("build_ui_tree", @"{""root"": {""type"": ""scrollrect"", ""name"": ""List"", ""children"": [{""type"": ""text"", ""name"": ""Row""}]}}");

            Assert.IsNotNull(GameObject.Find("Canvas/List/Viewport/Content/Row"), "row is inside Content");
            Assert.IsNull(GameObject.Find("Canvas/List/Row"), "row is not a direct child of the ScrollRect");
        }

        [Test]
        public void ScrollRectLayout_GoesToContent()
        {
            Exec("create_ui_element", @"{""type"": ""scrollrect"", ""name"": ""List"", ""layout"": {""type"": ""vertical"", ""spacing"": 10}}");

            Assert.IsNotNull(GameObject.Find("Canvas/List/Viewport/Content").GetComponent<VerticalLayoutGroup>());
            Assert.IsNull(GameObject.Find("Canvas/List").GetComponent<VerticalLayoutGroup>());
        }

        [Test]
        public void UpdateScrollRect_HorizontalOnly()
        {
            Exec("create_ui_element", @"{""type"": ""scrollrect"", ""name"": ""Strip""}");

            Exec("update_ui_element", @"{""path"": ""Canvas/Strip"", ""horizontal"": true, ""vertical"": false}");

            var scroll = GameObject.Find("Canvas/Strip").GetComponent<ScrollRect>();
            Assert.IsTrue(scroll.horizontal);
            Assert.IsFalse(scroll.vertical);
            Assert.AreEqual(0f, scroll.content.anchorMin.x);
            Assert.AreEqual(0f, scroll.content.anchorMax.x, "content hugs the left edge when scrolling horizontally");
            Assert.AreEqual(0f, scroll.content.anchorMin.y, "content stretches vertically to the viewport");
            Assert.AreEqual(1f, scroll.content.anchorMax.y);
            Assert.AreEqual(UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize, scroll.content.GetComponent<UnityEngine.UI.ContentSizeFitter>().horizontalFit);
        }

        [Test]
        public void UpdateScrollRect_NotAScrollRect_SaysToUseType()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Plain""}");

            var error = ExecError("update_ui_element", @"{""path"": ""Canvas/Plain"", ""vertical"": false}");

            StringAssert.Contains("Use type scrollrect", error);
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
