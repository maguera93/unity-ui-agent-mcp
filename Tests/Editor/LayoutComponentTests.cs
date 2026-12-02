using System;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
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

        [Test]
        public void LayoutElement_SetsValuesAndRemovesWithFalse()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Cell"", ""layoutElement"": {""minWidth"": 100, ""flexibleWidth"": 1, ""ignoreLayout"": false}}");

            var element = GameObject.Find("Canvas/Cell").GetComponent<LayoutElement>();
            Assert.AreEqual(100f, element.minWidth);
            Assert.AreEqual(1f, element.flexibleWidth);

            Exec("update_ui_element", @"{""path"": ""Canvas/Cell"", ""layoutElement"": false}");
            Assert.IsNull(GameObject.Find("Canvas/Cell").GetComponent<LayoutElement>(), "false removes it");
        }

        [Test]
        public void LayoutElement_UnknownKeyOrNegativeValue_ChangesNothing()
        {
            var unknown = ExecError("create_ui_element", @"{""type"": ""panel"", ""name"": ""Cell"", ""layoutElement"": {""width"": 10}}");
            StringAssert.Contains("Unknown layoutElement key 'width'", unknown);
            Assert.IsNull(GameObject.Find("Canvas/Cell"), "a rejected create leaves nothing behind");

            var negative = ExecError("create_ui_element", @"{""type"": ""panel"", ""name"": ""Cell"", ""layoutElement"": {""minHeight"": -5}}");
            StringAssert.Contains("layoutElement.minHeight must be a number of 0 or more", negative);
        }

        [Test]
        public void LayoutElement_IsRemovedByUndo()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Cell""}");
            Exec("update_ui_element", @"{""path"": ""Canvas/Cell"", ""layoutElement"": {""minWidth"": 10}}");
            Assert.IsNotNull(GameObject.Find("Canvas/Cell").GetComponent<LayoutElement>());

            Undo.PerformUndo();

            Assert.IsNull(GameObject.Find("Canvas/Cell").GetComponent<LayoutElement>(), "undo removes the added component");
        }

        [Test]
        public void AspectRatioFitter_SetsModeAndRatio()
        {
            Exec("create_ui_element", @"{""type"": ""image"", ""name"": ""Photo"", ""aspectRatioFitter"": {""mode"": ""envelope-parent"", ""ratio"": 1.5}}");

            var fitter = GameObject.Find("Canvas/Photo").GetComponent<AspectRatioFitter>();
            Assert.AreEqual(AspectRatioFitter.AspectMode.EnvelopeParent, fitter.aspectMode);
            Assert.AreEqual(1.5f, fitter.aspectRatio, 0.0001f);

            Exec("update_ui_element", @"{""path"": ""Canvas/Photo"", ""aspectRatioFitter"": false}");
            Assert.IsNull(GameObject.Find("Canvas/Photo").GetComponent<AspectRatioFitter>(), "false removes it");
        }

        [Test]
        public void AspectRatioFitter_InvalidModeOrRatio_IsRejected()
        {
            var mode = ExecError("create_ui_element", @"{""type"": ""image"", ""aspectRatioFitter"": {""mode"": ""stretch""}}");
            StringAssert.Contains("Unknown aspectRatioFitter mode 'stretch'", mode);

            var ratio = ExecError("create_ui_element", @"{""type"": ""image"", ""aspectRatioFitter"": {""mode"": ""fit-in-parent"", ""ratio"": 0}}");
            StringAssert.Contains("ratio must be a number above 0", ratio);
        }

        [Test]
        public void RectMask2D_AddsAndRemovesWithUndo()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Window""}");

            Exec("update_ui_element", @"{""path"": ""Canvas/Window"", ""rectMask2D"": true}");
            Assert.IsNotNull(GameObject.Find("Canvas/Window").GetComponent<RectMask2D>());

            Exec("update_ui_element", @"{""path"": ""Canvas/Window"", ""rectMask2D"": false}");
            Assert.IsNull(GameObject.Find("Canvas/Window").GetComponent<RectMask2D>());

            Undo.PerformUndo();
            Assert.IsNotNull(GameObject.Find("Canvas/Window").GetComponent<RectMask2D>(), "undo brings the mask back");
        }

        [Test]
        public void RectMask2D_NotABoolean_IsRejected()
        {
            var error = ExecError("create_ui_element", @"{""type"": ""panel"", ""rectMask2D"": ""yes""}");

            StringAssert.Contains("rectMask2D must be true", error);
        }

        [Test]
        public void LayoutWithOnlySizeFit_KeepsExistingHorizontalGroup()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Row"", ""layout"": {""type"": ""horizontal""}}");

            Exec("update_ui_element", @"{""path"": ""Canvas/Row"", ""layout"": {""sizeFit"": ""both""}}");

            var row = GameObject.Find("Canvas/Row");
            Assert.IsNotNull(row.GetComponent<HorizontalLayoutGroup>(), "the horizontal group stays");
            Assert.IsNull(row.GetComponent<VerticalLayoutGroup>(), "no vertical group replaces it");
            Assert.IsNotNull(row.GetComponent<ContentSizeFitter>(), "sizeFit still applies");
        }

        [Test]
        public void BuildTree_AcceptsLayoutComponentsPerNode()
        {
            Exec("build_ui_tree", @"{""root"": {""type"": ""panel"", ""name"": ""Bar"", ""layout"": {""type"": ""horizontal""}, ""children"": [
                {""type"": ""image"", ""name"": ""Icon"", ""layoutElement"": {""preferredWidth"": 40}, ""aspectRatioFitter"": {""mode"": ""width-controls-height"", ""ratio"": 1}},
                {""type"": ""panel"", ""name"": ""Clip"", ""rectMask2D"": true}]}}");

            Assert.AreEqual(40f, GameObject.Find("Canvas/Bar/Icon").GetComponent<LayoutElement>().preferredWidth);
            Assert.IsNotNull(GameObject.Find("Canvas/Bar/Icon").GetComponent<AspectRatioFitter>());
            Assert.IsNotNull(GameObject.Find("Canvas/Bar/Clip").GetComponent<RectMask2D>());
        }

        [Test]
        public void SizeFitWithoutType_OnObjectWithoutGroup_AddsNoGroup()
        {
            Exec("create_ui_element", @"{""type"": ""text"", ""name"": ""Label"", ""textEngine"": ""legacy"", ""layout"": {""sizeFit"": ""both""}}");

            var label = GameObject.Find("Canvas/Label");
            Assert.IsNull(label.GetComponent<LayoutGroup>(), "no vertical group is added without type");
            Assert.IsNotNull(label.GetComponent<ContentSizeFitter>(), "sizeFit still applies");
        }

        [Test]
        public void KeysWithoutType_OnObjectWithoutGroup_AreRejected()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Plain""}");

            var error = ExecError("update_ui_element", @"{""path"": ""Canvas/Plain"", ""layout"": {""spacing"": 10}}");

            StringAssert.Contains("'spacing' needs a layout group", error);
            Assert.IsNull(GameObject.Find("Canvas/Plain").GetComponent<LayoutGroup>(), "nothing is added");
        }

        [Test]
        public void KeysWithoutType_ApplyChildAlignmentAndChildControlToExistingGroup()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Stack"", ""layout"": {""type"": ""vertical""}}");

            Exec("update_ui_element", @"{""path"": ""Canvas/Stack"", ""layout"": {""childAlignment"": ""middle-center"", ""childControlWidth"": true}}");

            var group = GameObject.Find("Canvas/Stack").GetComponent<VerticalLayoutGroup>();
            Assert.AreEqual(TextAnchor.MiddleCenter, group.childAlignment);
            Assert.IsTrue(group.childControlWidth);
        }

        [Test]
        public void KeysWithoutType_ApplyCellSizeAndColumnsToExistingGrid()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Tiles"", ""layout"": {""type"": ""grid""}}");

            Exec("update_ui_element", @"{""path"": ""Canvas/Tiles"", ""layout"": {""cellSize"": [50, 40], ""columns"": 2}}");

            var grid = GameObject.Find("Canvas/Tiles").GetComponent<GridLayoutGroup>();
            Assert.AreEqual(new Vector2(50, 40), grid.cellSize);
            Assert.AreEqual(2, grid.constraintCount);
        }

        [Test]
        public void CellSizeOnVerticalGroup_IsRejectedAndChangesNothing()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Stack"", ""layout"": {""type"": ""vertical""}}");

            var error = ExecError("update_ui_element", @"{""path"": ""Canvas/Stack"", ""layout"": {""cellSize"": [50, 40], ""spacing"": 9}}");

            StringAssert.Contains("'cellSize' only applies to grid layouts", error);
            Assert.AreEqual(0f, GameObject.Find("Canvas/Stack").GetComponent<VerticalLayoutGroup>().spacing, "spacing is not applied either");
        }

        [Test]
        public void ChildControlOnGrid_IsRejected()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Tiles"", ""layout"": {""type"": ""grid""}}");

            var error = ExecError("update_ui_element", @"{""path"": ""Canvas/Tiles"", ""layout"": {""childControlWidth"": true}}");

            StringAssert.Contains("'childControlWidth' only applies to horizontal or vertical layouts", error);
        }

        [Test]
        public void ColumnsBelowOne_IsRejectedBeforeAnyChange()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Tiles"", ""layout"": {""type"": ""grid"", ""columns"": 3}}");

            var error = ExecError("update_ui_element", @"{""path"": ""Canvas/Tiles"", ""layout"": {""columns"": 0, ""cellSize"": [10, 10]}}");

            StringAssert.Contains("columns must be 1 or more", error);
            var grid = GameObject.Find("Canvas/Tiles").GetComponent<GridLayoutGroup>();
            Assert.AreEqual(3, grid.constraintCount, "the column count is unchanged");
            Assert.AreEqual(new Vector2(100, 100), grid.cellSize, "cellSize is not applied either");
        }

        [Test]
        public void InvalidChildAlignment_OnExistingGroup_LeavesPaddingIntact()
        {
            Exec("create_ui_element", @"{""type"": ""panel"", ""name"": ""Stack"", ""layout"": {""type"": ""vertical"", ""padding"": [1, 2, 3, 4]}}");

            var error = ExecError("update_ui_element", @"{""path"": ""Canvas/Stack"", ""layout"": {""padding"": [9, 9, 9, 9], ""childAlignment"": ""sideways""}}");

            StringAssert.Contains("Unknown childAlignment 'sideways'", error);
            var padding = GameObject.Find("Canvas/Stack").GetComponent<VerticalLayoutGroup>().padding;
            Assert.AreEqual(new[] { 1, 2, 3, 4 }, new[] { padding.left, padding.right, padding.top, padding.bottom }, "padding is not changed");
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
