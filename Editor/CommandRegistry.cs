using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// Maps command names sent by the MCP server to their handlers.
    /// Every handler runs on the Unity main thread and returns a JSON-serialisable result.
    /// </summary>
    static class CommandRegistry
    {
        static readonly Dictionary<string, Func<JObject, JToken>> Commands = new Dictionary<string, Func<JObject, JToken>>
        {
            ["ping"] = Ping,
            ["get_hierarchy"] = HierarchyCommands.GetHierarchy,
            ["create_ui_element"] = UiCommands.CreateElement,
            ["build_ui_tree"] = UiCommands.BuildTree,
            ["update_ui_element"] = UiCommands.UpdateElement,
            ["delete_object"] = UiCommands.DeleteObject,
            ["set_component_property"] = PropertyCommands.SetComponentProperty,
            ["capture_game_view"] = CaptureCommands.CaptureGameView,
            ["read_console"] = ConsoleCommands.Read,
            ["set_target_design"] = TargetCommands.SetTargetDesign,
            ["import_font"] = AssetCommands.ImportFont,
            ["import_sprite"] = AssetCommands.ImportSprite,
            ["save_as_prefab"] = SaveCommands.SaveAsPrefab,
            ["save_scene"] = SaveCommands.SaveScene,
            ["check_layout"] = LayoutCheck.Check,
        };

        public static IEnumerable<string> Names => Commands.Keys;

        public static JToken Execute(string name, JObject parameters)
        {
            if (string.IsNullOrEmpty(name) || !Commands.TryGetValue(name, out var handler))
            {
                throw new ArgumentException($"Unknown command '{name}'. Available: {string.Join(", ", Commands.Keys)}.");
            }

            return handler(parameters ?? new JObject());
        }

        static JToken Ping(JObject parameters)
        {
            var stage = UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage();

            return new JObject
            {
                ["unityVersion"] = Application.unityVersion,
                ["productName"] = Application.productName,
                ["isPlaying"] = EditorApplication.isPlaying,
                ["isCompiling"] = EditorApplication.isCompiling,
                ["editingPrefab"] = stage != null ? stage.assetPath : null,
                ["commands"] = new JArray(Commands.Keys),
            };
        }
    }
}
