using System;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>set_component_property (SP4 H5.3.1): SerializedObject writes, type checks and Undo.</summary>
    [TestFixture]
    public class PropertyCommandTests
    {
        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Box"", ""color"": ""#000000""}");
            Exec("create_ui_element", @"{""type"": ""toggle"", ""name"": ""Sound""}");
            Exec("create_ui_element", @"{""type"": ""text"", ""name"": ""Title"", ""text"": ""Hi"", ""textEngine"": ""legacy""}");
        }

        [Test]
        public void SetColor_ChangesImageColor()
        {
            Exec("set_component_property", @"{""path"": ""Canvas/Box"", ""component"": ""Image"", ""property"": ""m_Color"", ""value"": ""#FF0000""}");

            AssertColor(Color.red, GameObject.Find("Canvas/Box").GetComponent<Image>().color);
        }

        [Test]
        public void SetInt_FractionalValue_IsRejectedNotTruncated()
        {
            var before = GameObject.Find("Canvas/Title").GetComponent<Text>().fontSize;

            var error = ExecError("set_component_property", @"{""path"": ""Canvas/Title"", ""component"": ""Text"", ""property"": ""m_FontData.m_FontSize"", ""value"": 3.7}");

            StringAssert.Contains("expects an integer", error);
            Assert.AreEqual(before, GameObject.Find("Canvas/Title").GetComponent<Text>().fontSize, "the font size is unchanged");
        }

        [Test]
        public void SetInt_OutOfIntRange_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Canvas/Title"", ""component"": ""Text"", ""property"": ""m_FontData.m_FontSize"", ""value"": 3000000000}");

            StringAssert.Contains("expects an integer", error);
        }

        [Test]
        public void SetBool_ChangesToggleIsOn()
        {
            Exec("set_component_property", @"{""path"": ""Canvas/Sound"", ""component"": ""Toggle"", ""property"": ""m_IsOn"", ""value"": true}");

            Assert.IsTrue(GameObject.Find("Canvas/Sound").GetComponent<Toggle>().isOn);
        }

        [Test]
        public void SetInt_ChangesFontSize()
        {
            Exec("set_component_property", @"{""path"": ""Canvas/Title"", ""component"": ""Text"", ""property"": ""m_FontData.m_FontSize"", ""value"": 42}");

            Assert.AreEqual(42, GameObject.Find("Canvas/Title").GetComponent<Text>().fontSize);
        }

        [Test]
        public void SetEnumByName_ChangesAlignment()
        {
            Exec("set_component_property", @"{""path"": ""Canvas/Title"", ""component"": ""Text"", ""property"": ""m_FontData.m_Alignment"", ""value"": ""MiddleCenter""}");

            Assert.AreEqual(TextAnchor.MiddleCenter, GameObject.Find("Canvas/Title").GetComponent<Text>().alignment);
        }

        [Test]
        public void SetVector2_ChangesSizeDelta()
        {
            Exec("set_component_property", @"{""path"": ""Canvas/Box"", ""component"": ""RectTransform"", ""property"": ""m_SizeDelta"", ""value"": [200, 100]}");

            Assert.AreEqual(new Vector2(200, 100), GameObject.Find("Canvas/Box").GetComponent<RectTransform>().sizeDelta);
        }

        [Test]
        public void SetProperty_IsOneUndoStep()
        {
            Exec("set_component_property", @"{""path"": ""Canvas/Box"", ""component"": ""Image"", ""property"": ""m_Color"", ""value"": ""#FF0000""}");

            Undo.PerformUndo();

            AssertColor(Color.black, GameObject.Find("Canvas/Box").GetComponent<Image>().color);
        }

        [Test]
        public void UnknownProperty_NamesTheFieldAndHint()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Canvas/Box"", ""component"": ""Image"", ""property"": ""color"", ""value"": ""#FF0000""}");

            StringAssert.Contains("has no serialized property 'color'", error);
            StringAssert.Contains("m_Color", error);
        }

        [Test]
        public void MissingComponent_ListsWhatIsThere()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Canvas/Box"", ""component"": ""Toggle"", ""property"": ""m_IsOn"", ""value"": true}");

            StringAssert.Contains("has no Toggle component", error);
            StringAssert.Contains("Components on it:", error);
        }

        [Test]
        public void WrongType_SaysWhatIsExpected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Canvas/Box"", ""component"": ""Image"", ""property"": ""m_Color"", ""value"": 5}");

            StringAssert.Contains("Image.m_Color expects a hex colour", error);
        }

        [Test]
        public void RejectedValue_LeavesNoUndoStep()
        {
            var before = GameObject.Find("Canvas/Box").GetComponent<Image>().color;

            ExecError("set_component_property", @"{""path"": ""Canvas/Box"", ""component"": ""Image"", ""property"": ""m_Color"", ""value"": 5}");

            AssertColor(before, GameObject.Find("Canvas/Box").GetComponent<Image>().color);
        }

        [Test]
        public void EnumOutOfRange_ListsValidNames()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Canvas/Title"", ""component"": ""Text"", ""property"": ""m_FontData.m_Alignment"", ""value"": ""Sideways""}");

            StringAssert.Contains("is not a value of Text.m_FontData.m_Alignment", error);
            StringAssert.Contains("MiddleCenter", error);
        }

        static void AssertColor(Color expected, Color actual)
        {
            Assert.AreEqual(expected.r, actual.r, 0.01f);
            Assert.AreEqual(expected.g, actual.g, 0.01f);
            Assert.AreEqual(expected.b, actual.b, 0.01f);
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
