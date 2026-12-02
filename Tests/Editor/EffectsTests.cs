using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>
    /// EditMode tests for outline and shadow: the components are added with the given colour and
    /// distance, Outline is not mistaken for Shadow, false removes them, and bad input is explained.
    /// </summary>
    [TestFixture]
    public class EffectsTests
    {
        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void Panel_GetsOutlineAndShadowWithColourAndDistance()
        {
            var card = Create(new JObject
            {
                ["type"] = "panel",
                ["name"] = "Card",
                ["outline"] = new JObject { ["color"] = "#FF0000", ["distance"] = new JArray(3, -3) },
                ["shadow"] = new JObject { ["color"] = "#000000", ["distance"] = new JArray(4, -4) },
            });

            var outline = card.GetComponent<Outline>();
            Assert.IsNotNull(outline, "the panel has an Outline");
            Assert.AreEqual(Color.red, outline.effectColor);
            Assert.AreEqual(new Vector2(3, -3), outline.effectDistance);

            var shadow = card.GetComponents<Shadow>().Single(s => s.GetType() == typeof(Shadow));
            Assert.AreEqual(Color.black, shadow.effectColor);
            Assert.AreEqual(new Vector2(4, -4), shadow.effectDistance);
        }

        [Test]
        public void Outline_IsNotMistakenForShadow_WhenOnlyOutlineIsRemoved()
        {
            var card = Create(new JObject
            {
                ["type"] = "panel",
                ["name"] = "Card",
                ["outline"] = new JObject { ["color"] = "#00FF00" },
                ["shadow"] = new JObject { ["color"] = "#000000" },
            });

            Exec("update_ui_element", new JObject { ["path"] = SceneQuery.GetPath(card.transform), ["outline"] = false });

            Assert.IsNull(card.GetComponent<Outline>(), "false removes the Outline");
            Assert.AreEqual(1, card.GetComponents<Shadow>().Count(s => s.GetType() == typeof(Shadow)),
                "the Shadow stays when only the outline is removed");
        }

        [Test]
        public void Text_CanHaveAShadow()
        {
            var text = Create(new JObject { ["type"] = "text", ["name"] = "Label", ["textEngine"] = "legacy", ["shadow"] = new JObject { ["distance"] = new JArray(1, -1) } });

            var shadow = text.GetComponents<Shadow>().Single(s => s.GetType() == typeof(Shadow));
            Assert.AreEqual(new Vector2(1, -1), shadow.effectDistance);
        }

        [Test]
        public void Empty_WithoutGraphic_SaysWhatToUse()
        {
            var error = ExecError("create_ui_element", new JObject { ["type"] = "empty", ["name"] = "Plain", ["outline"] = new JObject { ["color"] = "#000000" } });

            StringAssert.Contains("has no Graphic for outline. Use type panel, image, text or button.", error ?? "");
        }

        [Test]
        public void Outline_WrongShape_SaysTheExpectedForm()
        {
            var error = ExecError("create_ui_element", new JObject { ["type"] = "panel", ["name"] = "Bad", ["outline"] = 5 });

            StringAssert.Contains("outline must be an object like", error ?? "");
        }

        static GameObject Create(JObject parameters)
        {
            var created = Exec("create_ui_element", parameters);
            return SceneQuery.FindOrThrow((string)created["path"]);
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
