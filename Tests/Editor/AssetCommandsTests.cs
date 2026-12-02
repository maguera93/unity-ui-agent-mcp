using System;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// EditMode tests for import_font. Each test copies the font shipped with TextMesh Pro's
    /// Essentials into a throwaway folder under Assets (in the test host copy) and removes it afterwards.
    /// </summary>
    [TestFixture]
    public class AssetCommandsTests
    {
        const string Folder = "Assets/UiAgentTests";
        const string FontPath = Folder + "/Font.ttf";
        const string SourceFont = "Assets/TextMesh Pro/Fonts/LiberationSans.ttf";

        [SetUp]
        public void SetUp()
        {
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets", "UiAgentTests");
            }

            Assert.IsTrue(AssetDatabase.CopyAsset(SourceFont, FontPath), $"copy {SourceFont} for the test");
            AssetDatabase.ImportAsset(FontPath, ImportAssetOptions.ForceSynchronousImport);
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.Refresh();
        }

        // A property, not TmpSupport.IsAvailable directly: that constant would make one branch unreachable (CS0162).
        static bool TmpPresent => TmpSupport.IsAvailable;

        [Test]
        public void ImportFont_ImportsTheFontAndGeneratesTmpAssetWhenTmpIsInstalled()
        {
            var result = Exec("import_font", new JObject { ["path"] = FontPath });

            Assert.AreEqual(FontPath, (string)result["font"]);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Font>(FontPath), "the path holds a Unity Font");

            if (TmpPresent)
            {
                const string expected = "Assets/UiAgentTests/Font SDF.asset";
                Assert.AreEqual(expected, (string)result["tmpFontAsset"], "the TMP Font Asset is named '<name> SDF.asset' next to the font");
                var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(expected);
                Assert.IsNotNull(asset, "the TMP Font Asset exists on disk");
                Assert.AreEqual("TMP_FontAsset", asset.GetType().Name);
            }
            else
            {
                Assert.IsNull((string)result["tmpFontAsset"], "without TextMeshPro no TMP Font Asset is generated");
                StringAssert.Contains("TextMeshPro is not installed", (string)result["note"] ?? "", "the result explains why");
            }
        }

        [Test]
        public void ImportFont_WithoutTmpFontAsset_OnlyImportsTheFont()
        {
            var result = Exec("import_font", new JObject { ["path"] = FontPath, ["tmpFontAsset"] = false });

            Assert.IsNull((string)result["tmpFontAsset"]);
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/UiAgentTests/Font SDF.asset"));
        }

        [Test]
        public void ImportFont_RejectsPathsOutsideAssets()
        {
            var error = ExecError("import_font", new JObject { ["path"] = "Packages/Font.ttf" });

            StringAssert.Contains("must be inside the project's Assets folder", error ?? "");
        }

        [Test]
        public void ImportFont_RejectsUnsupportedExtensions()
        {
            var error = ExecError("import_font", new JObject { ["path"] = "Assets/UiAgentTests/notes.txt" });

            StringAssert.Contains("Unsupported font file 'Assets/UiAgentTests/notes.txt'. Use a .ttf or .otf file.", error ?? "");
        }

        [Test]
        public void ImportFont_MissingFile_SaysWhereItLooked()
        {
            var error = ExecError("import_font", new JObject { ["path"] = "Assets/UiAgentTests/Missing.ttf" });

            StringAssert.Contains("No Font found at 'Assets/UiAgentTests/Missing.ttf'", error ?? "");
        }

        [Test]
        public void ImportFont_ExistingTmpAsset_NeedsReplaceAndReplaceRegenerates()
        {
            Exec("import_font", new JObject { ["path"] = FontPath });

            if (TmpPresent)
            {
                var error = ExecError("import_font", new JObject { ["path"] = FontPath });
                StringAssert.Contains("already exists", error ?? "", "a second import refuses to overwrite the TMP asset");

                var replaced = Exec("import_font", new JObject { ["path"] = FontPath, ["replace"] = true });
                Assert.AreEqual("Assets/UiAgentTests/Font SDF.asset", (string)replaced["tmpFontAsset"]);
            }
            else
            {
                Assert.IsNull(ExecError("import_font", new JObject { ["path"] = FontPath }),
                    "without TextMeshPro there is no TMP asset, so importing again is fine");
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
