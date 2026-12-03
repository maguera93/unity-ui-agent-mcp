using System;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// EditMode tests for save_as_prefab and save_scene. Fixtures are written under Assets/UiAgentSaveTests
    /// and deleted in TearDown. Each test creates its own scene so the scene path of the test runner is never changed.
    /// </summary>
    [TestFixture]
    public class SaveCommandsTests
    {
        const string Folder = "Assets/UiAgentSaveTests";
        GameObject _root;

        [SetUp]
        public void SetUp()
        {
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets", "UiAgentSaveTests");
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var canvas = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler));
            _root = new GameObject("Card", typeof(RectTransform), typeof(Image));
            _root.transform.SetParent(canvas.transform, false);
            var label = new GameObject("Label", typeof(RectTransform), typeof(Text));
            label.transform.SetParent(_root.transform, false);
        }

        [TearDown]
        public void TearDown()
        {
            if (PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                StageUtility.GoToMainStage();
            }

            if (_root != null)
            {
                UnityEngine.Object.DestroyImmediate(_root.transform.root.gameObject);
            }

            if (AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.DeleteAsset(Folder);
            }
        }

        [Test]
        public void SaveAsPrefab_WritesPrefabAndKeepsSceneObjectUnlinked()
        {
            var result = Exec("save_as_prefab", new JObject
            {
                ["path"] = "Canvas/Card",
                ["prefabPath"] = Folder + "/Card.prefab",
            });

            Assert.AreEqual(Folder + "/Card.prefab", (string)result["prefabPath"]);
            Assert.AreEqual("Canvas/Card", (string)result["source"]);
            Assert.AreEqual(1, (int)result["childCount"]);
            Assert.IsFalse((bool)result["sceneObjectLinked"]);
            Assert.IsFalse((bool)result["undoable"]);

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Card.prefab");
            Assert.IsNotNull(asset, "the prefab asset exists");
            Assert.IsNotNull(asset.GetComponent<Image>(), "the prefab keeps the Image");
            Assert.IsNotNull(asset.transform.Find("Label").GetComponent<Text>(), "the prefab keeps the child Text");

            Assert.IsNull(PrefabUtility.GetCorrespondingObjectFromSource(_root), "the scene object is not linked to the prefab");
        }

        [Test]
        public void SaveAsPrefab_RejectsPathOutsideAssets()
        {
            var ex = Assert.Throws<ArgumentException>(() => Exec("save_as_prefab", new JObject
            {
                ["path"] = "Canvas/Card",
                ["prefabPath"] = "Card.prefab",
            }));

            StringAssert.Contains("under Assets/", ex.Message);
        }

        [Test]
        public void SaveAsPrefab_RejectsNonPrefabExtension()
        {
            var ex = Assert.Throws<ArgumentException>(() => Exec("save_as_prefab", new JObject
            {
                ["path"] = "Canvas/Card",
                ["prefabPath"] = Folder + "/Card.asset",
            }));

            StringAssert.Contains(".prefab", ex.Message);
        }

        [Test]
        public void SaveAsPrefab_RejectsMissingFolder()
        {
            var ex = Assert.Throws<ArgumentException>(() => Exec("save_as_prefab", new JObject
            {
                ["path"] = "Canvas/Card",
                ["prefabPath"] = "Assets/DoesNotExist/Card.prefab",
            }));

            StringAssert.Contains("does not exist", ex.Message);
        }

        [Test]
        public void SaveAsPrefab_ExistingPrefabNeedsOverwrite()
        {
            Exec("save_as_prefab", new JObject { ["path"] = "Canvas/Card", ["prefabPath"] = Folder + "/Card.prefab" });

            var ex = Assert.Throws<ArgumentException>(() => Exec("save_as_prefab", new JObject
            {
                ["path"] = "Canvas/Card",
                ["prefabPath"] = Folder + "/Card.prefab",
            }));
            StringAssert.Contains("overwrite", ex.Message);

            Assert.DoesNotThrow(() => Exec("save_as_prefab", new JObject
            {
                ["path"] = "Canvas/Card",
                ["prefabPath"] = Folder + "/Card.prefab",
                ["overwrite"] = true,
            }));
        }

        [Test]
        public void SaveAsPrefab_UnknownObjectIsAnError()
        {
            Assert.Throws<ArgumentException>(() => Exec("save_as_prefab", new JObject
            {
                ["path"] = "Canvas/Missing",
                ["prefabPath"] = Folder + "/Missing.prefab",
            }));
        }

        [Test]
        public void SaveScene_SavesToNewPath()
        {
            var path = Folder + "/Extra.unity";

            var result = Exec("save_scene", new JObject { ["path"] = path });

            Assert.AreEqual(path, (string)result["scene"]);
            Assert.IsFalse((bool)result["dirty"]);
            Assert.IsTrue(File.Exists(Path.Combine(Directory.GetCurrentDirectory(), path)), "the .unity file is written");
        }

        [Test]
        public void SaveScene_RejectsPathOutsideAssets()
        {
            var ex = Assert.Throws<ArgumentException>(() => Exec("save_scene", new JObject { ["path"] = "Extra.unity" }));

            StringAssert.Contains("under Assets/", ex.Message);
        }

        [Test]
        public void SaveScene_RejectsNonSceneExtension()
        {
            var ex = Assert.Throws<ArgumentException>(() => Exec("save_scene", new JObject { ["path"] = Folder + "/Extra.txt" }));

            StringAssert.Contains(".unity", ex.Message);
        }

        [Test]
        public void SaveScene_ExistingSceneNeedsOverwrite()
        {
            var path = Folder + "/Taken.unity";
            Exec("save_scene", new JObject { ["path"] = path });

            var ex = Assert.Throws<ArgumentException>(() => Exec("save_scene", new JObject { ["path"] = path }));
            StringAssert.Contains("overwrite", ex.Message);

            Assert.DoesNotThrow(() => Exec("save_scene", new JObject { ["path"] = path, ["overwrite"] = true }));
        }

        [Test]
        public void SaveScene_UntitledSceneWithoutPathIsAnError()
        {
            var ex = Assert.Throws<ArgumentException>(() => Exec("save_scene", new JObject()));

            StringAssert.Contains("never been saved", ex.Message);
        }

        [Test]
        public void SaveScene_MissingFolderIsRejectedWithAClearError()
        {
            var ex = Assert.Throws<ArgumentException>(() => Exec("save_scene", new JObject { ["path"] = "Assets/DoesNotExist/Extra.unity" }));

            StringAssert.Contains("The folder 'Assets/DoesNotExist' does not exist", ex.Message);
        }

        [Test]
        public void SaveAsPrefab_MissingFolderNamesTheFolder()
        {
            var ex = Assert.Throws<ArgumentException>(() => Exec("save_as_prefab", new JObject
            {
                ["path"] = "Canvas/Card",
                ["prefabPath"] = "Assets/DoesNotExist/Card.prefab",
            }));

            StringAssert.Contains("'Assets/DoesNotExist'", ex.Message);
        }

        [Test]
        public void SaveAsPrefab_InPrefabMode_IsRejectedAndWritesNothing()
        {
            OpenPrefabStage();
            var target = Folder + "/FromStage.prefab";

            var ex = Assert.Throws<ArgumentException>(() => Exec("save_as_prefab", new JObject
            {
                ["path"] = "Canvas/Card",
                ["prefabPath"] = target,
            }));

            StringAssert.Contains("Prefab Mode", ex.Message);
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<GameObject>(target), "no prefab is written");
            Assert.IsFalse(System.IO.File.Exists(System.IO.Path.GetFullPath(target)), "no file is written on disk");
        }

        [Test]
        public void SaveScene_InPrefabMode_IsRejectedAndWritesNothing()
        {
            OpenPrefabStage();
            var target = Folder + "/FromStage.unity";

            var ex = Assert.Throws<ArgumentException>(() => Exec("save_scene", new JObject { ["path"] = target }));

            StringAssert.Contains("Prefab Mode", ex.Message);
            Assert.IsNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(target), "no scene is written");
            Assert.IsFalse(System.IO.File.Exists(System.IO.Path.GetFullPath(target)), "no file is written on disk");
        }

        /// <summary>Saves a small prefab and opens it, so the commands run while a Prefab is open in Prefab Mode.</summary>
        static void OpenPrefabStage()
        {
            var source = new GameObject("Stage", typeof(RectTransform), typeof(Image));
            var stagePath = Folder + "/Stage.prefab";
            PrefabUtility.SaveAsPrefabAsset(source, stagePath);
            UnityEngine.Object.DestroyImmediate(source);

            AssetDatabase.OpenAsset(AssetDatabase.LoadAssetAtPath<GameObject>(stagePath));
            Assert.IsNotNull(PrefabStageUtility.GetCurrentPrefabStage(), "the prefab stage is open");
        }

        static JToken Exec(string command, JObject parameters)
        {
            return CommandRegistry.Execute(command, parameters);
        }
    }
}
