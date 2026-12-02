using System;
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
        int _windowsBefore;

        [SetUp]
        public void SetUp()
        {
            if (!TmpReflection.Installed || !File.Exists(SettingsPath))
            {
                Assert.Ignore("Needs TextMeshPro with TMP Essential Resources in the test host.");
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            _backup = Path.Combine(Path.GetTempPath(), "uuia-tmp-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_backup);
            File.Copy(SettingsPath, Path.Combine(_backup, "settings.asset"));
            File.Copy(SettingsPath + ".meta", Path.Combine(_backup, "settings.asset.meta"));

            // TextMeshPro may already show its window in the test host (for example, Unity 6 with
            // older essentials). The tests only check that they do not open another one.
            _windowsBefore = ImporterWindowCount();
        }

        [TearDown]
        public void TearDown()
        {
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
            Assert.AreEqual(_windowsBefore, ImporterWindowCount(), "checking for the default font must not open TextMeshPro's importer window");
        }

        [UnityTest]
        public IEnumerator MissingEssentials_TmpImportsThemSilently_AndAsksForARetry()
        {
            AssetDatabase.DeleteAsset(SettingsPath);
            Assert.IsFalse(TmpReflection.EssentialsPresent(), "the settings asset is gone");

            var go = new GameObject("Label", typeof(RectTransform));
            var error = Assert.Throws<ArgumentException>(() => TextComponents.Create(go, "Hi", TextComponents.Tmp),
                "textEngine 'tmp' cannot create the text until the essentials are imported");
            StringAssert.Contains("Retry this call in a few seconds", error.Message, "the error tells the agent what to do");
            Assert.IsNull(TmpReflection.FindOn(go), "the failed call adds no TextMeshPro component");

            // Unity runs the package import on a later Editor update.
            var end = EditorApplication.timeSinceStartup + 20;
            while (!TmpReflection.EssentialsPresent() && EditorApplication.timeSinceStartup < end)
            {
                yield return null;
            }

            Assert.IsTrue(TmpReflection.EssentialsPresent(), "the silent import restores the settings asset");
            Assert.IsTrue(TmpReflection.EnsureEssentials(), "EnsureEssentials reports them present");
            Assert.IsTrue(TmpReflection.IsTmp(TextComponents.Create(go, "Hi", TextComponents.Tmp)), "the retry creates TextMeshPro text");

            yield return WaitSeconds(1.5);
            Assert.AreEqual(_windowsBefore, ImporterWindowCount(), "the import opens no window");
        }

        static IEnumerator WaitSeconds(double seconds)
        {
            var end = EditorApplication.timeSinceStartup + seconds;
            while (EditorApplication.timeSinceStartup < end)
            {
                yield return null;
            }
        }

        static int ImporterWindowCount()
        {
            return Resources.FindObjectsOfTypeAll<EditorWindow>().Count(w => w.GetType().Name == ImporterWindowName);
        }
    }
}
