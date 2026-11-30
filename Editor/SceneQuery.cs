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
            // In Prefab Mode, stop at the prefab root: anything above it (such as the
            // "Canvas (Environment)" Unity adds for UI prefabs) is not part of the prefab.
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            var stopAt = stage != null ? stage.prefabContentsRoot.transform : null;

            var names = new Stack<string>();
            for (var t = transform; t != null; t = t.parent)
            {
                names.Push(t.name);
                if (t == stopAt)
                {
                    break;
                }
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
            var canvases = Roots()
                .SelectMany(r => r.GetComponentsInChildren<Canvas>(false))
                .Where(c => c.isRootCanvas)
                .ToList();

            // In Prefab Mode, a UI prefab whose root is not a Canvas is wrapped by Unity in a
            // "Canvas (Environment)" that sits above prefabContentsRoot, so it is not found
            // among the children. Include it so the prefab can be rendered.
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && canvases.Count == 0)
            {
                var environment = stage.prefabContentsRoot.GetComponentsInParent<Canvas>(true)
                    .Select(c => c.rootCanvas)
                    .FirstOrDefault();
                if (environment != null)
                {
                    canvases.Add(environment);
                }
            }

            return canvases;
        }

        /// <summary>The scene that holds the objects being edited: the prefab stage's preview scene or the active scene.</summary>
        public static Scene CurrentScene()
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            return stage != null ? stage.scene : SceneManager.GetActiveScene();
        }
    }
}
