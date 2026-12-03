using System;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// save_as_prefab and save_scene.
    /// save_as_prefab writes a copy of a scene object to a .prefab asset with PrefabUtility.SaveAsPrefabAsset. The scene
    /// object is not changed or linked to the new prefab. Writing an asset is outside Undo, so the command says so in its result.
    /// save_scene saves the active scene, or to a new path ("path") when given. Both refuse while a Prefab is open in Prefab Mode.
    /// </summary>
    static class SaveCommands
    {
        public static JToken SaveAsPrefab(JObject p)
        {
            var prefabPath = JsonParams.String(p, "prefabPath")
                ?? throw new ArgumentException("prefabPath is required, such as 'Assets/UI/Card.prefab'.");
            if (!prefabPath.StartsWith("Assets/", StringComparison.Ordinal) || !prefabPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"prefabPath '{prefabPath}' must be a project path under Assets/ that ends in .prefab.");
            }

            if (SceneQuery.IsEditingPrefab)
            {
                throw new ArgumentException("A Prefab is open in Prefab Mode. Leave Prefab Mode before save_as_prefab.");
            }

            var folder = prefabPath.Substring(0, prefabPath.LastIndexOf('/'));
            if (!AssetDatabase.IsValidFolder(folder))
            {
                throw new ArgumentException($"The folder '{folder}' does not exist. Create it first (for example in the Project window).");
            }

            var overwrite = JsonParams.Bool(p, "overwrite", false);
            if (!overwrite && AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) != null)
            {
                throw new ArgumentException($"A prefab already exists at '{prefabPath}'. Pass \"overwrite\": true to replace it.");
            }

            var go = SceneQuery.FindOrThrow(JsonParams.String(p, "path"));
            var source = SceneQuery.GetPath(go.transform);

            var asset = PrefabUtility.SaveAsPrefabAsset(go, prefabPath, out bool success);
            if (!success || asset == null)
            {
                throw new ArgumentException($"Unity could not save '{prefabPath}'. Check the path and that '{source}' is a UI hierarchy.");
            }

            return new JObject
            {
                ["prefabPath"] = prefabPath,
                ["source"] = source,
                ["childCount"] = go.transform.childCount,
                ["sceneObjectLinked"] = false,
                ["undoable"] = false,
            };
        }

        public static JToken SaveScene(JObject p)
        {
            if (SceneQuery.IsEditingPrefab)
            {
                throw new ArgumentException("A Prefab is open in Prefab Mode. save_scene saves scenes: leave Prefab Mode, or use save_as_prefab for the prefab.");
            }

            var scene = SceneQuery.CurrentScene();
            var path = JsonParams.String(p, "path");
            bool saved;

            if (!string.IsNullOrEmpty(path))
            {
                if (!path.StartsWith("Assets/", StringComparison.Ordinal) || !path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException($"path '{path}' must be a project path under Assets/ that ends in .unity.");
                }

                var folder = path.Substring(0, path.LastIndexOf('/'));
                if (!AssetDatabase.IsValidFolder(folder))
                {
                    throw new ArgumentException($"The folder '{folder}' does not exist. Create it first (for example in the Project window), or choose another path.");
                }

                if (!JsonParams.Bool(p, "overwrite", false) && AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null)
                {
                    throw new ArgumentException($"A scene already exists at '{path}'. Pass \"overwrite\": true to replace it.");
                }

                saved = EditorSceneManager.SaveScene(scene, path, false);
            }
            else
            {
                if (string.IsNullOrEmpty(scene.path))
                {
                    throw new ArgumentException("The scene has never been saved, so it has no path. Pass \"path\": \"Assets/Scenes/Main.unity\".");
                }

                saved = EditorSceneManager.SaveScene(scene);
            }

            if (!saved)
            {
                throw new ArgumentException("Unity could not save the scene. Check the path and its folder.");
            }

            return new JObject
            {
                ["scene"] = scene.path,
                ["dirty"] = scene.isDirty,
            };
        }
    }
}
