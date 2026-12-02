using System;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// A create that fails part-way must leave nothing behind in the scene: the object (and, for a
    /// button, its label) is registered with Undo before anything can throw, so the revert removes it.
    /// </summary>
    [TestFixture]
    public class UndoOnFailureTests
    {
        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void Text_WithUnknownEngine_LeavesNoObjectInTheScene()
        {
            CommandRegistry.Execute("create_ui_element", new JObject { ["type"] = "panel", ["name"] = "Keep" });
            var before = CountTransforms();

            var error = ExecError("create_ui_element", new JObject { ["type"] = "text", ["name"] = "Ghost", ["textEngine"] = "nope" });

            StringAssert.Contains("Unknown textEngine 'nope'", error ?? "");
            Assert.AreEqual(before, CountTransforms(), "the failed create left no GameObject behind");
            Assert.IsNull(GameObject.Find("Ghost"), "the failed object is gone");
        }

        [Test]
        public void Button_WithUnknownEngine_LeavesNoLabelOrObjectBehind()
        {
            CommandRegistry.Execute("create_ui_element", new JObject { ["type"] = "panel", ["name"] = "Keep" });
            var before = CountTransforms();

            var error = ExecError("create_ui_element", new JObject { ["type"] = "button", ["name"] = "GhostButton", ["textEngine"] = "nope" });

            StringAssert.Contains("Unknown textEngine 'nope'", error ?? "");
            Assert.AreEqual(before, CountTransforms(), "the failed button left neither itself nor its label behind");
        }

        static int CountTransforms()
        {
            return UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
        }

        static string ExecError(string command, JObject parameters)
        {
            try
            {
                CommandRegistry.Execute(command, parameters);
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }
    }
}
