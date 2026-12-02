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

            new GameObject("Holder").AddComponent<PropertyTestHolder>();

            if (!AssetDatabase.IsValidFolder("Assets/" + AssetFolderName))
            {
                AssetDatabase.CreateFolder("Assets", AssetFolderName);
            }

            WritePng(SpritePath, sprite: true);
            WritePng(TexturePath, sprite: false);
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset("Assets/" + AssetFolderName);
            AssetDatabase.Refresh();
        }

        const string AssetFolderName = "UiAgentPropertyTests";
        const string SpritePath = "Assets/UiAgentPropertyTests/Dot.png";
        const string TexturePath = "Assets/UiAgentPropertyTests/Plain.png";

        static void WritePng(string assetPath, bool sprite)
        {
            var texture = new Texture2D(4, 4);
            System.IO.File.WriteAllBytes(assetPath, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);

            if (sprite)
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
                importer.textureType = TextureImporterType.Sprite;
                importer.SaveAndReimport();
            }
        }

        [Test]
        public void SetVector4_ChangesHolderField()
        {
            Exec("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""quad"", ""value"": [1, 2, 3, 4]}");

            Assert.AreEqual(new Vector4(1, 2, 3, 4), GameObject.Find("Holder").GetComponent<PropertyTestHolder>().quad);
        }

        [Test]
        public void SetRect_ChangesHolderField()
        {
            Exec("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""box"", ""value"": [0.5, 0, 0.25, 1]}");

            Assert.AreEqual(new Rect(0.5f, 0f, 0.25f, 1f), GameObject.Find("Holder").GetComponent<PropertyTestHolder>().box);
        }

        [Test]
        public void SetVector2Int_ChangesHolderField()
        {
            Exec("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""intPair"", ""value"": [3, -4]}");

            Assert.AreEqual(new Vector2Int(3, -4), GameObject.Find("Holder").GetComponent<PropertyTestHolder>().intPair);
        }

        [Test]
        public void SetVector3Int_ChangesHolderField()
        {
            Exec("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""intTriple"", ""value"": [1, 2, 3]}");

            Assert.AreEqual(new Vector3Int(1, 2, 3), GameObject.Find("Holder").GetComponent<PropertyTestHolder>().intTriple);
        }

        [Test]
        public void SetObjectReference_LoadsSpriteFromAssets()
        {
            Exec("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""sprite"", ""value"": ""Assets/UiAgentPropertyTests/Dot.png""}");

            var sprite = GameObject.Find("Holder").GetComponent<PropertyTestHolder>().sprite;
            Assert.IsNotNull(sprite, "the sprite is assigned");
            Assert.AreEqual("Dot", sprite.name);
        }

        [Test]
        public void ObjectReference_Null_ClearsField()
        {
            Exec("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""sprite"", ""value"": ""Assets/UiAgentPropertyTests/Dot.png""}");

            Exec("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""sprite"", ""value"": null}");

            Assert.IsNull(GameObject.Find("Holder").GetComponent<PropertyTestHolder>().sprite);
        }

        [Test]
        public void ObjectReference_WrongAssetType_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""sprite"", ""value"": ""Assets/UiAgentPropertyTests/Plain.png""}");

            StringAssert.Contains("expects a Sprite asset", error);
            StringAssert.Contains("Texture2D", error);
            Assert.IsNull(GameObject.Find("Holder").GetComponent<PropertyTestHolder>().sprite, "nothing is assigned");
        }

        [Test]
        public void ObjectReference_OutsideAssets_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""sprite"", ""value"": ""Packages/x/Dot.png""}");

            StringAssert.Contains("must be a project path under Assets/", error);
        }

        [Test]
        public void ObjectReference_MissingAsset_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""sprite"", ""value"": ""Assets/UiAgentPropertyTests/Nope.png""}");

            StringAssert.Contains("No asset at 'Assets/UiAgentPropertyTests/Nope.png'", error);
        }

        [Test]
        public void ObjectReference_NotAString_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""sprite"", ""value"": 7}");

            StringAssert.Contains("expects an asset path under Assets/", error);
        }

        [Test]
        public void Vector4_WrongLength_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""quad"", ""value"": [1, 2, 3]}");

            StringAssert.Contains("expects [x, y, z, w]", error);
        }

        [Test]
        public void Rect_WrongLength_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""box"", ""value"": [0, 0, 1]}");

            StringAssert.Contains("expects [x, y, width, height]", error);
        }

        [Test]
        public void Vector2Int_FractionalValue_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""intPair"", ""value"": [1.5, 2]}");

            StringAssert.Contains("whole numbers", error);
        }

        [Test]
        public void Vector3Int_FractionalValue_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""intTriple"", ""value"": [1, 2, 3.5]}");

            StringAssert.Contains("whole numbers", error);
        }

        [Test]
        public void RejectedVector4_LeavesNoUndoStep()
        {
            Exec("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""quad"", ""value"": [1, 2, 3, 4]}");

            ExecError("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""quad"", ""value"": [9, 9]}");

            Undo.PerformUndo();
            Assert.AreEqual(Vector4.zero, GameObject.Find("Holder").GetComponent<PropertyTestHolder>().quad, "the undo reverts the accepted change, not a rejected one");
        }

        [Test]
        public void Vector4_IsOneUndoStep()
        {
            Exec("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""quad"", ""value"": [1, 2, 3, 4]}");

            Undo.PerformUndo();

            Assert.AreEqual(Vector4.zero, GameObject.Find("Holder").GetComponent<PropertyTestHolder>().quad);
        }

        [Test]
        public void UnsupportedType_ListsSupportedTypes()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Holder"", ""component"": ""PropertyTestHolder"", ""property"": ""curve"", ""value"": 1}");

            StringAssert.Contains("does not support", error);
            StringAssert.Contains("Supported: int, float, bool, string", error);
            StringAssert.Contains("ObjectReference", error);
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
