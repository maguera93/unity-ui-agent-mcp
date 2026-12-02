using System;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;
using UnityEngine.UI;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// set_component_property (SP4 H5.3.1 and H5.3.2): SerializedObject writes, type checks, errors and Undo.
    /// Each type is checked on a built-in serialized field of a real component (the test assembly is an Editor
    /// assembly, so it cannot add its own MonoBehaviour).
    /// </summary>
    [TestFixture]
    public class PropertyCommandTests
    {
        const string AssetFolderName = "UiAgentPropertyTests";
        const string SpritePath = "Assets/UiAgentPropertyTests/Dot.png";
        const string TexturePath = "Assets/UiAgentPropertyTests/Plain.png";

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Box"", ""color"": ""#000000""}");
            Exec("create_ui_element", @"{""type"": ""toggle"", ""name"": ""Sound""}");
            Exec("create_ui_element", @"{""type"": ""text"", ""name"": ""Title"", ""text"": ""Hi"", ""textEngine"": ""legacy""}");
            Exec("create_ui_element", @"{""type"": ""image"", ""name"": ""Picture""}");
            Exec("create_ui_element", @"{""type"": ""dropdown"", ""name"": ""Choice"", ""options"": [""A"", ""B""]}");
            Exec("update_ui_element", @"{""path"": ""Canvas/Box"", ""rectMask2D"": true}");
            new GameObject("Cam", typeof(Camera));
            new GameObject("Map", typeof(Grid), typeof(Tilemap));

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

        // ---- H5.3.1: basic types and Undo ------------------------------------------------

        [Test]
        public void SetColor_ChangesImageColor()
        {
            Exec("set_component_property", @"{""path"": ""Canvas/Box"", ""component"": ""Image"", ""property"": ""m_Color"", ""value"": ""#FF0000""}");

            AssertColor(Color.red, GameObject.Find("Canvas/Box").GetComponent<Image>().color);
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

        // ---- H5.3.2: integers, the remaining types, ObjectReference and errors -----------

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
        public void SetVector4_ChangesRectMaskPadding()
        {
            Exec("set_component_property", @"{""path"": ""Canvas/Box"", ""component"": ""RectMask2D"", ""property"": ""m_Padding"", ""value"": [1, 2, 3, 4]}");

            Assert.AreEqual(new Vector4(1, 2, 3, 4), Field("Canvas/Box", typeof(RectMask2D), "m_Padding").vector4Value);
        }

        [Test]
        public void SetVector4_WrongLength_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Canvas/Box"", ""component"": ""RectMask2D"", ""property"": ""m_Padding"", ""value"": [1, 2, 3]}");

            StringAssert.Contains("expects [x, y, z, w]", error);
        }

        [Test]
        public void SetVector4_IsOneUndoStep()
        {
            Exec("set_component_property", @"{""path"": ""Canvas/Box"", ""component"": ""RectMask2D"", ""property"": ""m_Padding"", ""value"": [1, 2, 3, 4]}");

            Undo.PerformUndo();

            Assert.AreEqual(Vector4.zero, Field("Canvas/Box", typeof(RectMask2D), "m_Padding").vector4Value);
        }

        [Test]
        public void SetRect_ChangesCameraViewportRect()
        {
            Exec("set_component_property", @"{""path"": ""Cam"", ""component"": ""Camera"", ""property"": ""m_NormalizedViewPortRect"", ""value"": [0.5, 0, 0.25, 1]}");

            Assert.AreEqual(new Rect(0.5f, 0f, 0.25f, 1f), Field("Cam", typeof(Camera), "m_NormalizedViewPortRect").rectValue);
        }

        [Test]
        public void SetRect_WrongLength_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Cam"", ""component"": ""Camera"", ""property"": ""m_NormalizedViewPortRect"", ""value"": [0, 0, 1]}");

            StringAssert.Contains("expects [x, y, width, height]", error);
        }

        [Test]
        public void SetVector2Int_ChangesRectMaskSoftness()
        {
            Exec("set_component_property", @"{""path"": ""Canvas/Box"", ""component"": ""RectMask2D"", ""property"": ""m_Softness"", ""value"": [3, 4]}");

            Assert.AreEqual(new Vector2Int(3, 4), Field("Canvas/Box", typeof(RectMask2D), "m_Softness").vector2IntValue);
        }

        [Test]
        public void SetVector2Int_FractionalValue_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Canvas/Box"", ""component"": ""RectMask2D"", ""property"": ""m_Softness"", ""value"": [1.5, 2]}");

            StringAssert.Contains("whole numbers", error);
        }

        [Test]
        public void SetVector3Int_ChangesTilemapOrigin()
        {
            Exec("set_component_property", @"{""path"": ""Map"", ""component"": ""Tilemap"", ""property"": ""m_Origin"", ""value"": [1, 2, 3]}");

            Assert.AreEqual(new Vector3Int(1, 2, 3), Field("Map", typeof(Tilemap), "m_Origin").vector3IntValue);
        }

        [Test]
        public void SetVector3Int_FractionalValue_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Map"", ""component"": ""Tilemap"", ""property"": ""m_Origin"", ""value"": [1, 2, 3.5]}");

            StringAssert.Contains("whole numbers", error);
        }

        [Test]
        public void SetObjectReference_LoadsSpriteFromAssets()
        {
            Exec("set_component_property", @"{""path"": ""Canvas/Picture"", ""component"": ""Image"", ""property"": ""m_Sprite"", ""value"": ""Assets/UiAgentPropertyTests/Dot.png""}");

            var sprite = Field("Canvas/Picture", typeof(Image), "m_Sprite").objectReferenceValue as Sprite;
            Assert.IsNotNull(sprite, "the sprite is assigned");
            Assert.AreEqual("Dot", sprite.name);
        }

        [Test]
        public void ObjectReference_Null_ClearsField()
        {
            Exec("set_component_property", @"{""path"": ""Canvas/Picture"", ""component"": ""Image"", ""property"": ""m_Sprite"", ""value"": ""Assets/UiAgentPropertyTests/Dot.png""}");

            Exec("set_component_property", @"{""path"": ""Canvas/Picture"", ""component"": ""Image"", ""property"": ""m_Sprite"", ""value"": null}");

            Assert.IsNull(GameObject.Find("Canvas/Picture").GetComponent<Image>().sprite);
        }

        [Test]
        public void ObjectReference_WrongAssetType_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Canvas/Picture"", ""component"": ""Image"", ""property"": ""m_Sprite"", ""value"": ""Assets/UiAgentPropertyTests/Plain.png""}");

            StringAssert.Contains("expects a Sprite asset", error);
            StringAssert.Contains("Texture2D", error);
            Assert.IsNull(GameObject.Find("Canvas/Picture").GetComponent<Image>().sprite, "nothing is assigned");
        }

        [Test]
        public void ObjectReference_OutsideAssets_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Canvas/Picture"", ""component"": ""Image"", ""property"": ""m_Sprite"", ""value"": ""Packages/x/Dot.png""}");

            StringAssert.Contains("must be a project path under Assets/", error);
        }

        [Test]
        public void ObjectReference_MissingAsset_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Canvas/Picture"", ""component"": ""Image"", ""property"": ""m_Sprite"", ""value"": ""Assets/UiAgentPropertyTests/Nope.png""}");

            StringAssert.Contains("No asset at 'Assets/UiAgentPropertyTests/Nope.png'", error);
        }

        [Test]
        public void ObjectReference_NotAString_IsRejected()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Canvas/Picture"", ""component"": ""Image"", ""property"": ""m_Sprite"", ""value"": 7}");

            StringAssert.Contains("expects an asset path under Assets/", error);
        }

        [Test]
        public void UnsupportedType_ListsSupportedTypes()
        {
            var error = ExecError("set_component_property", @"{""path"": ""Canvas/Choice"", ""component"": ""Dropdown"", ""property"": ""m_Options"", ""value"": 1}");

            StringAssert.Contains("does not support", error);
            StringAssert.Contains("Supported: int, float, bool, string", error);
            StringAssert.Contains("ObjectReference", error);
        }

        // ---- helpers -----------------------------------------------------------------------

        static SerializedProperty Field(string path, Type componentType, string propertyPath)
        {
            var component = GameObject.Find(path).GetComponent(componentType);
            var serialized = new SerializedObject(component);
            serialized.Update();
            return serialized.FindProperty(propertyPath);
        }

        static void WritePng(string assetPath, bool sprite)
        {
            var texture = new Texture2D(4, 4);
            File.WriteAllBytes(assetPath, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);

            if (sprite)
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.SaveAndReimport();
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            }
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
