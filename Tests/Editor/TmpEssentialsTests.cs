using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// A project with TextMeshPro but without TMP Essential Resources must never get TextMeshPro's
    /// modal importer window: it blocks an agent until someone closes it. textEngine 'tmp' imports
    /// the essentials silently instead. The tests delete the "TMP Settings" asset and restore it.
    /// </summary>
    [TestFixture]
    public class TmpEssentialsTests
    {
        const string SettingsPath = "Assets/TextMesh Pro/Resources/TMP Settings.asset";
        const string ImporterWindowName = "TMP_PackageResourceImporterWindow";

        string _backup;

        [SetUp]
        public void SetUp()
        {
            if (!TmpReflection.Installed || !File.Exists(SettingsPath))
            {
                Assert.Ignore("Needs TextMeshPro with TMP Essential Resources in the test host.");
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            _backup = Path.Combine(Path.GetTempPath(), "uuia-tmp-settings-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_backup);
            File.Copy(SettingsPath, Path.Combine(_backup, "settings.asset"));
            File.Copy(SettingsPath + ".meta", Path.Combine(_backup, "settings.asset.meta"));
        }

        [TearDown]
        public void TearDown()
        {
            CloseImporterWindows();
            if (_backup == null)
            {
                return;
            }

            if (!File.Exists(SettingsPath))
            {
                File.Copy(Path.Combine(_backup, "settings.asset"), SettingsPath);
                File.Copy(Path.Combine(_backup, "settings.asset.meta"), SettingsPath + ".meta");
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }

            Directory.Delete(_backup, true);
            _backup = null;
        }

        [Test]
        public void ImportResourcesMethod_IsFound()
        {
            Assert.IsNotNull(TmpReflection.ImportResourcesMethod(),
                "TMP_PackageResourceImporter.ImportResources(bool, bool, bool) must be reachable by reflection to import the essentials silently");
        }

        [UnityTest]
        public IEnumerator MissingEssentials_AutoFallsBackToLegacy_WithoutImporterWindow()
        {
            AssetDatabase.DeleteAsset(SettingsPath);

            Assert.IsFalse(TmpReflection.EssentialsPresent(), "the settings asset is gone");
            Assert.IsNull(TmpReflection.DefaultFont(), "no default font without the settings asset");
            Assert.IsFalse(TextComponents.UsesTmpByDefault(), "'auto' falls back to legacy text");

            // TextMeshPro opens its window about one second after TMP_Settings is read without the asset.
            yield return WaitSeconds(1.5);
            Assert.IsFalse(ImporterWindowOpen(), "checking for the default font must not open TextMeshPro's importer window");
        }

        [UnityTest]
        public IEnumerator MissingEssentials_TmpImportsThemSilently()
        {
            AssetDatabase.DeleteAsset(SettingsPath);
            Assert.IsFalse(TmpReflection.EssentialsPresent(), "the settings asset is gone");

            Assert.IsTrue(TmpReflection.EnsureEssentials(), "EnsureEssentials imports TMP Essential Resources");
            Assert.IsTrue(File.Exists(SettingsPath), "the import restores the settings asset");
            Assert.IsNotNull(TmpReflection.DefaultFont(), "TextMeshPro has its default font again");

            yield return WaitSeconds(1.5);
            Assert.IsFalse(ImporterWindowOpen(), "the import shows no window");
        }

        static IEnumerator WaitSeconds(double seconds)
        {
            var end = EditorApplication.timeSinceStartup + seconds;
            while (EditorApplication.timeSinceStartup < end)
            {
                yield return null;
            }
        }

        static bool ImporterWindowOpen()
        {
            return Resources.FindObjectsOfTypeAll<EditorWindow>().Any(w => w.GetType().Name == ImporterWindowName);
        }

        static void CloseImporterWindows()
        {
            foreach (var window in Resources.FindObjectsOfTypeAll<EditorWindow>().Where(w => w.GetType().Name == ImporterWindowName))
            {
                window.Close();
            }
        }
    }
}
