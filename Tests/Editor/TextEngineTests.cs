using System;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// EditMode tests for textEngine: "legacy" always makes UI Text, "auto" makes TextMeshPro only
    /// when it is installed, "tmp" needs TextMeshPro and says how to fix it otherwise, and text
    /// edits work on whichever component was created.
    /// </summary>
    [TestFixture]
    public class TextEngineTests
    {
        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void Legacy_CreatesUiText()
        {
            var go = Create("legacy");

            Assert.IsNotNull(go.GetComponent<Text>(), "textEngine 'legacy' creates a UI Text");
            Assert.IsFalse(IsTmp(go), "textEngine 'legacy' never creates TextMeshPro");
        }

        [Test]
        public void Auto_UsesTmpExactlyWhenTmpIsUsable()
        {
            var go = Create("auto");

            Assert.AreEqual(TextComponents.UsesTmpByDefault(), IsTmp(go),
                "textEngine 'auto' creates TextMeshPro only when it is installed and has a default font asset");
            Assert.AreEqual(TmpSupport.IsAvailable && TextComponents.UsesTmpByDefault(), IsTmp(go),
                "'auto' never picks TextMeshPro when the UI_AGENT_TMP symbol is missing");
        }

        [Test]
        public void Tmp_RequestedExplicitly_WorksOnlyWhenTmpIsUsable()
        {
            var error = ExecError("create_ui_element", @"{""type"": ""text"", ""name"": ""Explicit"", ""textEngine"": ""tmp""}");

            if (TmpSupport.IsAvailable && TextComponents.UsesTmpByDefault())
            {
                Assert.IsNull(error, "textEngine 'tmp' succeeds when TextMeshPro and its default font are present");
                Assert.IsTrue(IsTmp(GameObject.Find("Explicit")), "the object has TextMeshPro text");
            }
            else
            {
                Assert.IsNotNull(error, "textEngine 'tmp' fails without TextMeshPro");
                StringAssert.Contains("Install com.unity.textmeshpro", error ?? "", "the error says what to install");
                Assert.IsNull(GameObject.Find("Explicit"), "a failed create leaves no object behind");
            }
        }

        [Test]
        public void UnknownEngine_IsRejectedWithTheValidValues()
        {
            var error = ExecError("create_ui_element", @"{""type"": ""text"", ""textEngine"": ""nope""}");

            StringAssert.Contains("Unknown textEngine 'nope'. Use auto, tmp or legacy.", error ?? "");
        }

        [Test]
        public void UpdateText_ChangesTheTextOfTheCreatedComponent()
        {
            var created = Exec("create_ui_element", @"{""type"": ""button"", ""name"": ""Ok"", ""textEngine"": ""legacy""}");
            var path = (string)created["path"];

            Exec("update_ui_element", new JObject { ["path"] = path, ["text"] = "Accept" });

            var label = SceneQuery.FindOrThrow(path + "/Label").GetComponent<Text>();
            Assert.AreEqual("Accept", label.text, "update_ui_element sets the text of a button's legacy label");
        }

        [Test]
        public void Describe_ReportsTextOfTheCreatedComponent()
        {
            var go = Create("legacy", "Shown", "Hello");

            var node = new JObject();
            TextComponents.Describe(TextComponents.Find(go, includeChildren: false), node);

            Assert.AreEqual("Hello", (string)node["text"]);
        }

        GameObject Create(string engine, string name = "Label", string text = "New Text")
        {
            var created = Exec("create_ui_element", new JObject
            {
                ["type"] = "text",
                ["name"] = name,
                ["textEngine"] = engine,
            });

            var go = SceneQuery.FindOrThrow((string)created["path"]);
            Exec("update_ui_element", new JObject { ["path"] = (string)created["path"], ["text"] = text });
            return go;
        }

        static bool IsTmp(GameObject go)
        {
            return go != null && go.GetComponent<Graphic>() != null
                && go.GetComponent<Graphic>().GetType().Name == "TextMeshProUGUI";
        }

        static JToken Exec(string command, string json)
        {
            return CommandRegistry.Execute(command, JObject.Parse(json));
        }

        static JToken Exec(string command, JObject parameters)
        {
            return CommandRegistry.Execute(command, parameters);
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
