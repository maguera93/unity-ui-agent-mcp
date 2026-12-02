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
    /// EditMode tests for the "font" parameter: a .ttf/.otf for legacy UI Text, a TMP Font Asset for
    /// TextMeshPro, and an error that names the right file when the two do not match.
    /// The font is copied from the test host into a throwaway folder under Assets and removed afterwards.
    /// </summary>
    [TestFixture]
    public class TextFontTests
    {
        const string Folder = "Assets/UiAgentFontParamTests";
        const string TtfPath = Folder + "/Param.ttf";
        const string SourceFont = "Assets/TextMesh Pro/Fonts/LiberationSans.ttf";
        const string TmpAssetPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";

        // A property, so a constant condition does not make a branch unreachable (CS0162).
        static bool TmpPresent => TmpSupport.IsAvailable;

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets", "UiAgentFontParamTests");
            }

            Assert.IsTrue(AssetDatabase.CopyAsset(SourceFont, TtfPath), $"copy {SourceFont} for the test");
            AssetDatabase.ImportAsset(TtfPath, ImportAssetOptions.ForceSynchronousImport);
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.Refresh();
        }

        [Test]
        public void LegacyText_TakesTheUnityFont()
        {
            var created = Exec("create_ui_element", new JObject
            {
                ["type"] = "text",
                ["name"] = "Legacy",
                ["textEngine"] = "legacy",
                ["font"] = TtfPath,
            });

            var text = SceneQuery.FindOrThrow((string)created["path"]).GetComponent<Text>();
            Assert.AreSame(AssetDatabase.LoadAssetAtPath<Font>(TtfPath), text.font);
        }

        [Test]
        public void UpdateText_ChangesTheFontOfAnExistingText()
        {
            var created = Exec("create_ui_element", new JObject { ["type"] = "text", ["textEngine"] = "legacy" });
            Exec("update_ui_element", new JObject { ["path"] = (string)created["path"], ["font"] = TtfPath });

            var text = SceneQuery.FindOrThrow((string)created["path"]).GetComponent<Text>();
            Assert.AreSame(AssetDatabase.LoadAssetAtPath<Font>(TtfPath), text.font);
        }

        [Test]
        public void LegacyText_WithAMissingFile_NamesTheExpectedFile()
        {
            var error = ExecError("create_ui_element", new JObject
            {
                ["type"] = "text",
                ["name"] = "Missing",
                ["textEngine"] = "legacy",
                ["font"] = "Assets/UiAgentFontParamTests/Nope.ttf",
            });

            StringAssert.Contains("No Unity Font at 'Assets/UiAgentFontParamTests/Nope.ttf'", error ?? "");
        }

        [Test]
        public void LegacyText_WithATmpAsset_SaysWhichFileToUse()
        {
            var error = ExecError("create_ui_element", new JObject
            {
                ["type"] = "text",
                ["name"] = "Mismatch",
                ["textEngine"] = "legacy",
                ["font"] = TmpAssetPath,
            });

            if (TmpPresent)
            {
                StringAssert.Contains("is a TMP Font Asset, but this text uses legacy UI Text", error ?? "");
            }
            else
            {
                StringAssert.Contains("No Unity Font at", error ?? "", "without TextMeshPro that path does not exist");
            }
        }

        [Test]
        public void TmpText_TakesTheTmpFontAsset_OrRefusesAUnityFont()
        {
            if (TmpPresent && TextComponents.UsesTmpByDefault())
            {
                var created = Exec("create_ui_element", new JObject
                {
                    ["type"] = "text",
                    ["name"] = "Tmp",
                    ["textEngine"] = "tmp",
                    ["font"] = TmpAssetPath,
                });

                var graphic = SceneQuery.FindOrThrow((string)created["path"]).GetComponent<Graphic>();
                var font = graphic.GetType().GetProperty("font").GetValue(graphic);
                Assert.AreSame(AssetDatabase.LoadAssetAtPath<ScriptableObject>(TmpAssetPath), font,
                    "the TMP text uses the TMP Font Asset");

                var error = ExecError("create_ui_element", new JObject
                {
                    ["type"] = "text",
                    ["name"] = "TmpMismatch",
                    ["textEngine"] = "tmp",
                    ["font"] = TtfPath,
                });
                StringAssert.Contains("is a Unity Font, but this text uses TextMeshPro", error ?? "");
            }
            else
            {
                var error = ExecError("create_ui_element", new JObject
                {
                    ["type"] = "text",
                    ["name"] = "TmpNoPackage",
                    ["textEngine"] = "tmp",
                    ["font"] = TmpAssetPath,
                });
                StringAssert.Contains("needs TextMeshPro", error ?? "", "without TextMeshPro, textEngine tmp says to install it");
            }
        }

        static JToken Exec(string command, JObject parameters)
        {
            return CommandRegistry.Execute(command, parameters);
        }

        static string ExecError(string command, JObject parameters)
        {
            try
            {
                Exec(command, parameters);
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }
    }
}
