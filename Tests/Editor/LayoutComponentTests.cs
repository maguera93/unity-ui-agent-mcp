using System;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>Layout components through "layout" on create_ui_element (SP4 H5.2.1): vertical, horizontal, grid, sizeFit and validation.</summary>
    [TestFixture]
    public class LayoutComponentTests
    {
        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        }

        [Test]
        public void GridLayout_AppliesCellSizeSpacingAndColumns()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Grid"", ""layout"": {""type"": ""grid"", ""cellSize"": [120, 80], ""spacing"": 10, ""columns"": 3}}");

            var grid = GameObject.Find("Canvas/Grid").GetComponent<GridLayoutGroup>();
            Assert.IsNotNull(grid, "grid layout added");
            Assert.AreEqual(new Vector2(120, 80), grid.cellSize);
            Assert.AreEqual(new Vector2(10, 10), grid.spacing);
            Assert.AreEqual(GridLayoutGroup.Constraint.FixedColumnCount, grid.constraint);
            Assert.AreEqual(3, grid.constraintCount);
        }

        [Test]
        public void Layout_ReplacesAnExistingGroup()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Box"", ""layout"": {""type"": ""vertical""}}");
            Exec("update_ui_element", @"{""path"": ""Canvas/Box"", ""layout"": {""type"": ""horizontal""}}");

            var box = GameObject.Find("Canvas/Box");
            Assert.IsNull(box.GetComponent<VerticalLayoutGroup>(), "old group removed");
            Assert.IsNotNull(box.GetComponent<HorizontalLayoutGroup>(), "new group added");
        }

        [Test]
        public void SizeFit_AddsContentSizeFitter()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Card"", ""layout"": {""type"": ""vertical"", ""sizeFit"": ""vertical""}}");

            var fitter = GameObject.Find("Canvas/Card").GetComponent<ContentSizeFitter>();
            Assert.IsNotNull(fitter);
            Assert.AreEqual(ContentSizeFitter.FitMode.PreferredSize, fitter.verticalFit);
            Assert.AreEqual(ContentSizeFitter.FitMode.Unconstrained, fitter.horizontalFit);
        }

        [Test]
        public void SizeFitNone_OnScrollRect_KeepsContentGrowing()
        {
            Exec("create_ui_element", @"{""type"": ""scrollrect"", ""name"": ""List"", ""layout"": {""type"": ""vertical"", ""sizeFit"": ""none""}}");
            Exec("build_ui_tree", @"{""root"": {""type"": ""scrollrect"", ""name"": ""Rows"", ""layout"": {""type"": ""vertical"", ""sizeFit"": ""both""}, ""children"": [{""type"": ""text"", ""name"": ""Row""}]}}");

            var content = GameObject.Find("Canvas/List/Viewport/Content");
            var fitter = content.GetComponent<ContentSizeFitter>();
            Assert.IsNotNull(fitter, "the scroll's ContentSizeFitter survives sizeFit none");
            Assert.AreEqual(ContentSizeFitter.FitMode.PreferredSize, fitter.verticalFit, "content still grows with its rows");

            var rowsFitter = GameObject.Find("Canvas/Rows/Viewport/Content").GetComponent<ContentSizeFitter>();
            Assert.AreEqual(ContentSizeFitter.FitMode.PreferredSize, rowsFitter.verticalFit, "sizeFit both does not replace the scroll fitter on Content");
            Assert.AreEqual(ContentSizeFitter.FitMode.Unconstrained, rowsFitter.horizontalFit, "vertical-only scroll keeps horizontal unconstrained");
        }

        [Test]
        public void Padding_MustBeFourNumbers()
        {
            var error = ExecError("create_ui_element", @"{""type"": ""panel"", ""layout"": {""padding"": [10, 10]}}");

            StringAssert.Contains("four numbers", error);
        }

        [Test]
        public void Spacing_CannotBeNegative()
        {
            var error = ExecError("create_ui_element", @"{""type"": ""panel"", ""layout"": {""spacing"": -4}}");

            StringAssert.Contains("spacing must be 0 or more", error);
        }

        [Test]
        public void Grid_RejectsNonPositiveCellSize()
        {
            var error = ExecError("create_ui_element", @"{""type"": ""panel"", ""layout"": {""type"": ""grid"", ""cellSize"": [0, 80]}}");

            StringAssert.Contains("cellSize must be two positive numbers", error);
        }

        [Test]
        public void UnknownLayoutType_ListsGrid()
        {
            var error = ExecError("create_ui_element", @"{""type"": ""panel"", ""layout"": {""type"": ""flow""}}");

            StringAssert.Contains("grid", error);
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
