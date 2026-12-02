using System;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// EditMode tests for preserveAspect: it sets Image.preserveAspect on an image or panel, can be
    /// switched off again, and says so when the object has no Image.
    /// </summary>
    [TestFixture]
    public class PreserveAspectTests
    {
        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void Image_PreserveAspectIsSetAndCanBeCleared()
        {
            var created = Exec("create_ui_element", new JObject { ["type"] = "image", ["name"] = "Logo", ["preserveAspect"] = true });
            var image = SceneQuery.FindOrThrow((string)created["path"]).GetComponent<Image>();
            Assert.IsTrue(image.preserveAspect, "preserveAspect true is applied on create");

            Exec("update_ui_element", new JObject { ["path"] = (string)created["path"], ["preserveAspect"] = false });
            Assert.IsFalse(image.preserveAspect, "preserveAspect false is applied on update");
        }

        [Test]
        public void Panel_AlsoAcceptsPreserveAspect()
        {
            var created = Exec("create_ui_element", new JObject { ["type"] = "panel", ["name"] = "Card", ["preserveAspect"] = true });
            Assert.IsTrue(SceneQuery.FindOrThrow((string)created["path"]).GetComponent<Image>().preserveAspect);
        }

        [Test]
        public void Text_WithoutImage_SaysWhatToUse()
        {
            var error = ExecError("create_ui_element", new JObject { ["type"] = "text", ["name"] = "Caption", ["preserveAspect"] = true });

            StringAssert.Contains("has no Image for preserveAspect. Use type image or panel", error ?? "");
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
