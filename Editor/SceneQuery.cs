using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// Finds GameObjects by hierarchy path ("Canvas/Panel/PlayButton").
    /// When a prefab is open in Prefab Mode, paths are resolved inside that prefab instead of
    /// the open scenes, so the agent can build UI prefabs as well as scene UI.
    /// </summary>
    static class SceneQuery
    {
        public static bool IsEditingPrefab => PrefabStageUtility.GetCurrentPrefabStage() != null;

        public static IEnumerable<GameObject> Roots()
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null)
            {
                yield return stage.prefabContentsRoot;
                yield break;
            }

            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded)
                {
                    continue;
                }

                foreach (var root in scene.GetRootGameObjects())
                {
                    yield return root;
                }
            }
        }

        public static GameObject Find(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            path = path.Trim().Trim('/');
            var separator = path.IndexOf('/');
            var rootName = separator < 0 ? path : path.Substring(0, separator);
            var rest = separator < 0 ? null : path.Substring(separator + 1);

            foreach (var root in Roots().Where(r => r.name == rootName))
            {
                if (rest == null)
                {
                    return root;
                }

                // Transform.Find accepts "a/b/c" and also returns inactive children.
                var child = root.transform.Find(rest);
                if (child != null)
                {
                    return child.gameObject;
                }
            }

            return null;
        }

        public static GameObject FindOrThrow(string path)
        {
            var go = Find(path);
            if (go == null)
            {
                throw new ArgumentException($"No GameObject found at path '{path}'. Use get_hierarchy to see the available paths.");
            }

            return go;
        }

        public static string GetPath(Transform transform)
        {
            var names = new Stack<string>();
            for (var t = transform; t != null; t = t.parent)
            {
                names.Push(t.name);
            }

            return string.Join("/", names);
        }

        public static Canvas FindRootCanvas()
        {
            foreach (var root in Roots())
            {
                var canvas = root.GetComponentsInChildren<Canvas>(true).FirstOrDefault(c => c.isRootCanvas);
                if (canvas != null)
                {
                    return canvas;
                }
            }

            return null;
        }

        public static List<Canvas> FindRootCanvases()
        {
            return Roots()
                .SelectMany(r => r.GetComponentsInChildren<Canvas>(false))
                .Where(c => c.isRootCanvas)
                .ToList();
        }
    }
}
