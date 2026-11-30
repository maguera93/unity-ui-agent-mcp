using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// get_hierarchy: returns the scene (or open prefab) as a tree with the UI data an agent
    /// needs to reason about layout: RectTransform values, colours, texts and components.
    /// </summary>
    static class HierarchyCommands
    {
        const int DefaultMaxDepth = 8;
        const int MaxNodes = 400;

        public static JToken GetHierarchy(JObject p)
        {
            var maxDepth = JsonParams.Int(p, "maxDepth", DefaultMaxDepth);
            var includeInactive = JsonParams.Bool(p, "includeInactive", true);
            var rootPath = JsonParams.String(p, "root");
            var budget = new NodeBudget(MaxNodes);

            JArray nodes;
            if (string.IsNullOrEmpty(rootPath))
            {
                nodes = new JArray(SceneQuery.Roots()
                    .Where(r => includeInactive || r.activeInHierarchy)
                    .Select(r => Describe(r.transform, 0, maxDepth, includeInactive, budget))
                    .Where(n => n != null));
            }
            else
            {
                var root = SceneQuery.FindOrThrow(rootPath);
                nodes = new JArray(Describe(root.transform, 0, maxDepth, includeInactive, budget));
            }

            return new JObject
            {
                ["editingPrefab"] = SceneQuery.IsEditingPrefab,
                ["truncated"] = budget.Exhausted,
                ["nodes"] = nodes,
            };
        }

        static JObject Describe(Transform t, int depth, int maxDepth, bool includeInactive, NodeBudget budget)
        {
            if (!budget.Take())
            {
                return null;
            }

            var go = t.gameObject;
            var node = new JObject
            {
                ["name"] = go.name,
                ["path"] = SceneQuery.GetPath(t),
                ["active"] = go.activeSelf,
                ["components"] = new JArray(go.GetComponents<Component>()
                    .Where(c => c != null && !(c is Transform))
                    .Select(c => c.GetType().Name)),
            };

            if (t is RectTransform rect)
            {
                node["rect"] = new JObject
                {
                    ["anchorMin"] = JsonParams.ToJson(rect.anchorMin),
                    ["anchorMax"] = JsonParams.ToJson(rect.anchorMax),
                    ["pivot"] = JsonParams.ToJson(rect.pivot),
                    ["anchoredPosition"] = JsonParams.ToJson(rect.anchoredPosition),
                    ["sizeDelta"] = JsonParams.ToJson(rect.sizeDelta),
                    ["size"] = JsonParams.ToJson(rect.rect.size),
                };
            }

            var graphic = go.GetComponent<Graphic>();
            if (graphic != null)
            {
                node["color"] = JsonParams.ToHex(graphic.color);
            }

            var text = go.GetComponent<Text>();
            if (text != null)
            {
                node["text"] = text.text;
                node["fontSize"] = text.fontSize;
                node["alignment"] = text.alignment.ToString();
            }

            var image = go.GetComponent<Image>();
            if (image != null && image.sprite != null)
            {
                node["sprite"] = image.sprite.name;
            }

            var canvas = go.GetComponent<Canvas>();
            if (canvas != null && canvas.isRootCanvas)
            {
                node["renderMode"] = canvas.renderMode.ToString();
                var scaler = go.GetComponent<CanvasScaler>();
                if (scaler != null)
                {
                    node["referenceResolution"] = JsonParams.ToJson(scaler.referenceResolution);
                }
            }

            if (depth < maxDepth && t.childCount > 0)
            {
                var children = new JArray();
                foreach (Transform child in t)
                {
                    if (!includeInactive && !child.gameObject.activeSelf)
                    {
                        continue;
                    }

                    var described = Describe(child, depth + 1, maxDepth, includeInactive, budget);
                    if (described != null)
                    {
                        children.Add(described);
                    }
                }

                node["children"] = children;
            }
            else if (t.childCount > 0)
            {
                node["childCount"] = t.childCount;
            }

            return node;
        }

        sealed class NodeBudget
        {
            int remaining;

            public NodeBudget(int max)
            {
                remaining = max;
            }

            public bool Exhausted { get; private set; }

            public bool Take()
            {
                if (remaining <= 0)
                {
                    Exhausted = true;
                    return false;
                }

                remaining--;
                return true;
            }
        }
    }
}
