using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// create_ui_element, update_ui_element and delete_object.
    /// Every change is registered with Undo, so anything the agent does can be reverted with Ctrl+Z.
    /// </summary>
    static class UiCommands
    {
        static readonly Dictionary<string, (Vector2 min, Vector2 max, Vector2 pivot)> AnchorPresets =
            new Dictionary<string, (Vector2, Vector2, Vector2)>(StringComparer.OrdinalIgnoreCase)
            {
                ["center"] = (new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f)),
                ["top"] = (new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f)),
                ["bottom"] = (new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f)),
                ["left"] = (new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f)),
                ["right"] = (new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f)),
                ["top-left"] = (new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f)),
                ["top-right"] = (new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f)),
                ["bottom-left"] = (new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f)),
                ["bottom-right"] = (new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f)),
                ["stretch"] = (new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f)),
                ["stretch-top"] = (new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f)),
                ["stretch-bottom"] = (new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f)),
                ["stretch-left"] = (new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f)),
                ["stretch-right"] = (new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f)),
                ["stretch-horizontal"] = (new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f)),
                ["stretch-vertical"] = (new Vector2(0.5f, 0f), new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f)),
            };

        static readonly string[] ElementTypes = { "empty", "panel", "image", "text", "button", "toggle", "slider" };

        const int MaxTreeNodes = 500;

        public static JToken CreateElement(JObject p)
        {
            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();

            try
            {
                var go = Build(p, ResolveParent(p));
                Undo.CollapseUndoOperations(group);
                Selection.activeGameObject = go;
                return Summary(go);
            }
            catch
            {
                // Do not leave a half-configured element (or a new Canvas) behind.
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        /// <summary>
        /// build_ui_tree: creates a whole hierarchy in one call. Each node takes the same
        /// properties as create_ui_element plus "children": [...]. The tree is a single Undo
        /// step, and if any node fails nothing is left behind.
        /// </summary>
        public static JToken BuildTree(JObject p)
        {
            var spec = p["root"] as JObject
                ?? throw new ArgumentException("root must be an object such as {\"type\": \"panel\", \"name\": \"Menu\", \"children\": [...]}.");

            var count = CountNodes(spec);
            if (count > MaxTreeNodes)
            {
                throw new ArgumentException($"The tree has {count} nodes; the limit is {MaxTreeNodes}. Split it into several build_ui_tree calls.");
            }

            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName($"UI Agent: build {JsonParams.String(spec, "name", "UI tree")}");

            var created = new JArray();
            try
            {
                var parent = ResolveParent(p);
                var root = BuildNode(spec, parent, created, JsonParams.String(spec, "name", "root"));
                Undo.CollapseUndoOperations(group);
                Selection.activeGameObject = root;

                return new JObject
                {
                    ["root"] = SceneQuery.GetPath(root.transform),
                    ["createdCount"] = created.Count,
                    ["created"] = created,
                };
            }
            catch (Exception e)
            {
                Undo.RevertAllDownToGroup(group);
                throw new ArgumentException($"build_ui_tree failed, nothing was created. {e.Message}", e);
            }
        }

        static GameObject BuildNode(JObject spec, Transform parent, JArray created, string trail)
        {
            GameObject go;
            try
            {
                go = Build(spec, parent);
            }
            catch (Exception e)
            {
                throw new ArgumentException($"At node '{trail}': {e.Message}", e);
            }

            created.Add(SceneQuery.GetPath(go.transform));

            if (spec["children"] is JArray children)
            {
                for (var i = 0; i < children.Count; i++)
                {
                    var child = children[i] as JObject
                        ?? throw new ArgumentException($"At node '{trail}': children[{i}] must be an object.");
                    BuildNode(child, go.transform, created, $"{trail}/{JsonParams.String(child, "name", $"children[{i}]")}");
                }
            }
            else if (JsonParams.Has(spec, "children"))
            {
                throw new ArgumentException($"At node '{trail}': children must be an array.");
            }

            return go;
        }

        static int CountNodes(JObject spec)
        {
            var count = 1;
            if (spec["children"] is JArray children)
            {
                foreach (var child in children.OfType<JObject>())
                {
                    count += CountNodes(child);
                }
            }

            return count;
        }

        /// <summary>
        /// The explicit "parent" path, or by default the root Canvas. In Prefab Mode the default
        /// is the prefab root (or a Canvas inside it), so new elements are saved with the prefab.
        /// </summary>
        static Transform ResolveParent(JObject p)
        {
            var parentPath = JsonParams.String(p, "parent");
            Transform parent;

            if (!string.IsNullOrEmpty(parentPath))
            {
                parent = SceneQuery.FindOrThrow(parentPath).transform;
            }
            else if (SceneQuery.IsEditingPrefab)
            {
                var canvas = SceneQuery.FindRootCanvas();
                parent = canvas != null
                    ? canvas.transform
                    : PrefabStageUtility.GetCurrentPrefabStage().prefabContentsRoot.transform;
            }
            else
            {
                parent = EnsureCanvas(p).transform;
            }

            if (!(parent is RectTransform))
            {
                throw new ArgumentException($"'{SceneQuery.GetPath(parent)}' is not a UI object (it has no RectTransform). Choose a parent under a Canvas.");
            }

            return parent;
        }

        static GameObject Build(JObject p, Transform parent)
        {
            var type = JsonParams.String(p, "type", "empty").ToLowerInvariant();
            if (!ElementTypes.Contains(type))
            {
                throw new ArgumentException($"Unknown type '{type}'. Use one of: {string.Join(", ", ElementTypes)}.");
            }

            var name = JsonParams.String(p, "name", char.ToUpperInvariant(type[0]) + type.Substring(1));
            var go = NewUiObject(name, parent);
            // Register right away: if anything below throws, the revert must remove this object too.
            Undo.RegisterCreatedObjectUndo(go, $"UI Agent: create {name}");
            var rect = (RectTransform)go.transform;

            switch (type)
            {
                case "panel":
                    go.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.4f);
                    rect.sizeDelta = new Vector2(600f, 400f);
                    break;

                case "image":
                    go.AddComponent<Image>();
                    rect.sizeDelta = new Vector2(200f, 200f);
                    break;

                case "text":
                    TextComponents.Create(go, "New Text", TextComponents.EngineOf(p));
                    rect.sizeDelta = new Vector2(400f, 80f);
                    break;

                case "button":
                    var background = go.AddComponent<Image>();
                    go.AddComponent<Button>().targetGraphic = background;
                    rect.sizeDelta = new Vector2(400f, 120f);

                    var label = NewUiObject("Label", go.transform);
                    Undo.RegisterCreatedObjectUndo(label, "UI Agent: create Label");
                    TextComponents.Create(label, "Button", TextComponents.EngineOf(p));
                    Stretch((RectTransform)label.transform);
                    break;

                case "toggle":
                    // Root = background Image with the Toggle; a Checkmark on the left and a Label on the rest.
                    var toggleBackground = go.AddComponent<Image>();
                    var toggle = go.AddComponent<Toggle>();
                    toggle.targetGraphic = toggleBackground;
                    rect.sizeDelta = new Vector2(400f, 60f);

                    var checkmark = NewUiObject("Checkmark", go.transform);
                    Undo.RegisterCreatedObjectUndo(checkmark, "UI Agent: create Checkmark");
                    var checkRect = (RectTransform)checkmark.transform;
                    checkRect.anchorMin = checkRect.anchorMax = new Vector2(0f, 0.5f);
                    checkRect.pivot = new Vector2(0.5f, 0.5f);
                    checkRect.sizeDelta = new Vector2(40f, 40f);
                    checkRect.anchoredPosition = new Vector2(30f, 0f);
                    toggle.graphic = checkmark.AddComponent<Image>();

                    var toggleLabel = NewUiObject("Label", go.transform);
                    Undo.RegisterCreatedObjectUndo(toggleLabel, "UI Agent: create Label");
                    TextComponents.Create(toggleLabel, "Toggle", TextComponents.EngineOf(p));
                    Stretch((RectTransform)toggleLabel.transform);
                    ((RectTransform)toggleLabel.transform).offsetMin = new Vector2(60f, 0f);
                    break;

                case "slider":
                    // Root = background Image with the Slider; Fill Area/Fill shows the value, Handle Slide Area/Handle is the knob.
                    go.AddComponent<Image>();
                    var slider = go.AddComponent<Slider>();
                    rect.sizeDelta = new Vector2(400f, 40f);

                    var fillArea = NewUiObject("Fill Area", go.transform);
                    Undo.RegisterCreatedObjectUndo(fillArea, "UI Agent: create Fill Area");
                    Stretch((RectTransform)fillArea.transform);
                    ((RectTransform)fillArea.transform).offsetMin = new Vector2(5f, 0f);
                    ((RectTransform)fillArea.transform).offsetMax = new Vector2(-15f, 0f);

                    var fill = NewUiObject("Fill", fillArea.transform);
                    Undo.RegisterCreatedObjectUndo(fill, "UI Agent: create Fill");
                    fill.AddComponent<Image>();
                    Stretch((RectTransform)fill.transform);
                    ((RectTransform)fill.transform).offsetMax = Vector2.zero;
                    ((RectTransform)fill.transform).anchorMax = new Vector2(0f, 1f);

                    var handleArea = NewUiObject("Handle Slide Area", go.transform);
                    Undo.RegisterCreatedObjectUndo(handleArea, "UI Agent: create Handle Slide Area");
                    Stretch((RectTransform)handleArea.transform);
                    ((RectTransform)handleArea.transform).offsetMin = new Vector2(10f, 0f);
                    ((RectTransform)handleArea.transform).offsetMax = new Vector2(-10f, 0f);

                    var handle = NewUiObject("Handle", handleArea.transform);
                    Undo.RegisterCreatedObjectUndo(handle, "UI Agent: create Handle");
                    var handleRect = (RectTransform)handle.transform;
                    handleRect.anchorMin = handleRect.anchorMax = new Vector2(0f, 0.5f);
                    handleRect.pivot = new Vector2(0.5f, 0.5f);
                    handleRect.sizeDelta = new Vector2(20f, 40f);
                    var handleImage = handle.AddComponent<Image>();

                    slider.fillRect = (RectTransform)fill.transform;
                    slider.handleRect = handleRect;
                    slider.targetGraphic = handleImage;
                    break;

                default:
                    rect.sizeDelta = new Vector2(200f, 200f);
                    break;
            }


            ApplyRect(rect, p);
            ApplyContent(go, p);

            return go;
        }

        public static JToken UpdateElement(JObject p)
        {
            var go = SceneQuery.FindOrThrow(JsonParams.String(p, "path"));
            Undo.RegisterFullObjectHierarchyUndo(go, $"UI Agent: update {go.name}");

            if (JsonParams.Has(p, "parent"))
            {
                var newParent = SceneQuery.FindOrThrow(JsonParams.String(p, "parent")).transform;
                Undo.SetTransformParent(go.transform, newParent, $"UI Agent: move {go.name}");
            }

            if (JsonParams.Has(p, "name"))
            {
                go.name = JsonParams.String(p, "name");
            }

            if (JsonParams.Has(p, "active"))
            {
                go.SetActive(JsonParams.Bool(p, "active", true));
            }

            if (JsonParams.Has(p, "siblingIndex"))
            {
                go.transform.SetSiblingIndex(JsonParams.Int(p, "siblingIndex", 0));
            }

            if (go.transform is RectTransform rect)
            {
                ApplyRect(rect, p);
            }

            ApplyContent(go, p);
            EditorUtility.SetDirty(go);

            return Summary(go);
        }

        public static JToken DeleteObject(JObject p)
        {
            var go = SceneQuery.FindOrThrow(JsonParams.String(p, "path"));
            var path = SceneQuery.GetPath(go.transform);
            Undo.DestroyObjectImmediate(go);
            return new JObject { ["deleted"] = path };
        }

        static Canvas EnsureCanvas(JObject p)
        {
            var existing = SceneQuery.FindRootCanvas();
            if (existing != null)
            {
                return existing;
            }

            var go = new GameObject("Canvas", typeof(RectTransform));
            StageUtility.PlaceGameObjectInCurrentStage(go);
            SetUiLayer(go);

            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = JsonParams.Has(p, "referenceResolution")
                ? JsonParams.Vector2(p["referenceResolution"])
                : new Vector2(1080f, 1920f);
            scaler.matchWidthOrHeight = 0.5f;

            go.AddComponent<GraphicRaycaster>();
            Undo.RegisterCreatedObjectUndo(go, "UI Agent: create Canvas");

            if (!SceneQuery.IsEditingPrefab)
            {
                EnsureEventSystem();
            }

            return canvas;
        }

        static void EnsureEventSystem()
        {
#if UNITY_2023_1_OR_NEWER
            var existing = Object.FindFirstObjectByType<EventSystem>();
#else
            var existing = Object.FindObjectOfType<EventSystem>();
#endif
            if (existing != null)
            {
                return;
            }

            var go = new GameObject("EventSystem", typeof(EventSystem));

            // Use the Input System module when the new Input System package is installed.
            var inputSystemModule = Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
            if (inputSystemModule != null)
            {
                go.AddComponent(inputSystemModule);
            }
            else
            {
                go.AddComponent<StandaloneInputModule>();
            }

            Undo.RegisterCreatedObjectUndo(go, "UI Agent: create EventSystem");
        }

        static GameObject NewUiObject(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            StageUtility.PlaceGameObjectInCurrentStage(go);
            SetUiLayer(go);
            go.transform.SetParent(parent, false);
            return go;
        }

        static void SetUiLayer(GameObject go)
        {
            var uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer >= 0)
            {
                go.layer = uiLayer;
            }
        }

        static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        static void ApplyRect(RectTransform rect, JObject p)
        {
            if (JsonParams.Has(p, "anchorPreset"))
            {
                var preset = JsonParams.String(p, "anchorPreset");
                if (!AnchorPresets.TryGetValue(preset, out var values))
                {
                    throw new ArgumentException($"Unknown anchorPreset '{preset}'. Use one of: {string.Join(", ", AnchorPresets.Keys)}.");
                }

                rect.anchorMin = values.min;
                rect.anchorMax = values.max;
                rect.pivot = values.pivot;
            }

            if (JsonParams.Has(p, "anchorMin")) rect.anchorMin = JsonParams.Vector2(p["anchorMin"]);
            if (JsonParams.Has(p, "anchorMax")) rect.anchorMax = JsonParams.Vector2(p["anchorMax"]);
            if (JsonParams.Has(p, "pivot")) rect.pivot = JsonParams.Vector2(p["pivot"]);
            if (JsonParams.Has(p, "sizeDelta")) rect.sizeDelta = JsonParams.Vector2(p["sizeDelta"]);
            if (JsonParams.Has(p, "anchoredPosition")) rect.anchoredPosition = JsonParams.Vector2(p["anchoredPosition"]);
            if (JsonParams.Has(p, "offsetMin")) rect.offsetMin = JsonParams.Vector2(p["offsetMin"]);
            if (JsonParams.Has(p, "offsetMax")) rect.offsetMax = JsonParams.Vector2(p["offsetMax"]);
        }

        static void ApplyContent(GameObject go, JObject p)
        {
            ApplyEffects(go, p);
            if (JsonParams.Has(p, "color"))
            {
                var graphic = go.GetComponent<Graphic>();
                if (graphic == null)
                {
                    throw new ArgumentException($"'{go.name}' has no Image or Text to colour.");
                }

                graphic.color = JsonParams.Color(JsonParams.String(p, "color"));
            }

            if (JsonParams.Has(p, "preserveAspect"))
            {
                // Keeps the sprite's shape when the rect is not the sprite's proportion. Only meaningful on an Image.
                var aspect = go.GetComponent<Image>();
                if (aspect == null)
                {
                    throw new ArgumentException($"'{go.name}' has no Image for preserveAspect. Use type image or panel (text has no sprite to keep the proportion of).");
                }

                aspect.preserveAspect = JsonParams.Bool(p, "preserveAspect", false);
            }
            if (JsonParams.Has(p, "cornerRadius"))
            {
                if (JsonParams.Has(p, "sprite"))
                {
                    throw new ArgumentException($"'{go.name}': pass either sprite or cornerRadius, not both.");
                }

                var rounded = go.GetComponent<Image>();
                if (rounded == null)
                {
                    throw new ArgumentException($"'{go.name}' has no Image for cornerRadius. Use type panel, image or button.");
                }

                var radius = JsonParams.Int(p, "cornerRadius", 0);
                if (radius < 0)
                {
                    throw new ArgumentException($"cornerRadius must be 0 or a positive number of pixels, got {radius}.");
                }

                if (radius == 0)
                {
                    rounded.sprite = null;
                    rounded.type = Image.Type.Simple;
                    rounded.pixelsPerUnitMultiplier = 1f;
                }
                else
                {
                    // The package sprite has a 64 px corner; a multiplier of 64 / r makes the visible corner r pixels.
                    rounded.sprite = RoundedSprite.Load();
                    rounded.type = Image.Type.Sliced;
                    rounded.pixelsPerUnitMultiplier = RoundedSprite.BaseRadius / (float)radius;
                }
            }

            if (JsonParams.Has(p, "sprite"))
            {
                // Explicit == null checks: Unity overloads == for destroyed or "fake null" objects,
                // which the ?? operator would not detect.
                var image = go.GetComponent<Image>();
                if (image == null)
                {
                    throw new ArgumentException($"'{go.name}' has no Image for a sprite.");
                }

                var spritePath = JsonParams.String(p, "sprite");
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
                if (sprite == null)
                {
                    throw new ArgumentException($"No Sprite found at '{spritePath}'. Use a project path such as 'Assets/UI/button.png' imported as Sprite.");
                }

                image.sprite = sprite;
                image.type = sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            }

            // Text properties apply to the object's own text or, for buttons, to the label inside.
            var text = TextComponents.Find(go, includeChildren: true);

            var wantsText = new[] { "text", "fontSize", "textColor", "alignment", "fontStyle", "font" }.Any(k => JsonParams.Has(p, k));
            if (wantsText && text == null)
            {
                throw new ArgumentException($"'{go.name}' has no Text component.");
            }

            if (text != null)
            {
                TextComponents.Apply(text, p);
            }

            ApplyControl(go, p);

            if (JsonParams.Has(p, "layout"))
            {
                ApplyLayout(go, p["layout"] as JObject ?? throw new ArgumentException("layout must be an object."));
            }
        }

        /// <summary>
        /// Toggle: "isOn" (bool). Slider: "minValue", "maxValue", "wholeNumbers", "value".
        /// The range is applied before the value, so a value outside the old range is accepted.
        /// </summary>
        static void ApplyControl(GameObject go, JObject p)
        {
            if (JsonParams.Has(p, "isOn"))
            {
                var toggle = go.GetComponent<Toggle>();
                if (toggle == null)
                {
                    throw new ArgumentException($"'{go.name}' has no Toggle for isOn. Use type toggle.");
                }

                toggle.isOn = JsonParams.Bool(p, "isOn", false);
                if (toggle.graphic != null)
                {
                    toggle.graphic.enabled = toggle.isOn;
                }
            }

            var sliderKeys = new[] { "minValue", "maxValue", "wholeNumbers", "value" };
            if (!sliderKeys.Any(k => JsonParams.Has(p, k)))
            {
                return;
            }

            var slider = go.GetComponent<Slider>();
            if (slider == null)
            {
                throw new ArgumentException($"'{go.name}' has no Slider for minValue, maxValue, wholeNumbers or value. Use type slider.");
            }

            var min = JsonParams.Float(p, "minValue", slider.minValue);
            var max = JsonParams.Float(p, "maxValue", slider.maxValue);
            if (min >= max)
            {
                throw new ArgumentException($"minValue ({min}) must be less than maxValue ({max}).");
            }

            slider.minValue = min;
            slider.maxValue = max;
            if (JsonParams.Has(p, "wholeNumbers"))
            {
                slider.wholeNumbers = JsonParams.Bool(p, "wholeNumbers", false);
            }

            if (JsonParams.Has(p, "value"))
            {
                slider.value = JsonParams.Float(p, "value", slider.value);
            }
        }

        /// <summary>
        /// outline and shadow: {"color": "#000000", "distance": [2, -2]} adds or updates the component on a
        /// graphic (Image or Text); false removes it. Only the exact type is matched, because Outline derives from Shadow.
        /// </summary>
        static void ApplyEffects(GameObject go, JObject p)
        {
            if (JsonParams.Has(p, "outline"))
            {
                ApplyEffect<Outline>(go, p["outline"], "outline");
            }

            if (JsonParams.Has(p, "shadow"))
            {
                ApplyEffect<Shadow>(go, p["shadow"], "shadow");
            }
        }

        static void ApplyEffect<T>(GameObject go, JToken value, string name) where T : Shadow
        {
            var existing = ExactComponent<T>(go);

            if (value.Type == JTokenType.Boolean)
            {
                if (!(bool)value && existing != null)
                {
                    Undo.DestroyObjectImmediate(existing);
                }

                return;
            }

            if (go.GetComponent<Graphic>() == null)
            {
                throw new ArgumentException($"'{go.name}' has no Graphic for {name}. Use type panel, image, text or button.");
            }

            if (!(value is JObject options))
            {
                throw new ArgumentException($"{name} must be an object like {{\"color\": \"#000000\", \"distance\": [2, -2]}}, or false to remove it.");
            }

            var effect = existing;
            if (effect == null)
            {
                effect = Undo.AddComponent<T>(go);
            }

            if (JsonParams.Has(options, "color"))
            {
                effect.effectColor = JsonParams.Color(JsonParams.String(options, "color"));
            }

            if (JsonParams.Has(options, "distance"))
            {
                effect.effectDistance = JsonParams.Vector2(options["distance"]);
            }

            effect.useGraphicAlpha = JsonParams.Bool(options, "useGraphicAlpha", true);
        }

        static T ExactComponent<T>(GameObject go) where T : Shadow
        {
            foreach (var component in go.GetComponents<T>())
            {
                if (component.GetType() == typeof(T))
                {
                    return component;
                }
            }

            return null;
        }
        /// <summary>
        /// Adds or replaces a layout group: {"type": "vertical" | "horizontal" | "none",
        /// "spacing": 20, "padding": [left, right, top, bottom], "childAlignment": "upper-center"}.
        /// </summary>
        static void ApplyLayout(GameObject go, JObject layout)
        {
            var type = JsonParams.String(layout, "type", "vertical").ToLowerInvariant();

            foreach (var existing in go.GetComponents<HorizontalOrVerticalLayoutGroup>())
            {
                Undo.DestroyObjectImmediate(existing);
            }

            if (type == "none")
            {
                return;
            }

            HorizontalOrVerticalLayoutGroup group;
            switch (type)
            {
                case "vertical":
                    group = Undo.AddComponent<VerticalLayoutGroup>(go);
                    break;
                case "horizontal":
                    group = Undo.AddComponent<HorizontalLayoutGroup>(go);
                    break;
                default:
                    throw new ArgumentException($"Unknown layout type '{type}'. Use vertical, horizontal or none.");
            }

            group.spacing = JsonParams.Float(layout, "spacing", 0f);
            group.childForceExpandWidth = JsonParams.Bool(layout, "childForceExpandWidth", false);
            group.childForceExpandHeight = JsonParams.Bool(layout, "childForceExpandHeight", false);
            group.childControlWidth = JsonParams.Bool(layout, "childControlWidth", false);
            group.childControlHeight = JsonParams.Bool(layout, "childControlHeight", false);

            if (layout["padding"] is JArray padding && padding.Count == 4)
            {
                group.padding = new RectOffset((int)padding[0], (int)padding[1], (int)padding[2], (int)padding[3]);
            }

            if (JsonParams.Has(layout, "childAlignment"))
            {
                var value = JsonParams.String(layout, "childAlignment").Replace("-", "").Replace("_", "");
                if (!Enum.TryParse(value, true, out TextAnchor anchor))
                {
                    throw new ArgumentException($"Unknown childAlignment '{value}'.");
                }

                group.childAlignment = anchor;
            }
        }

        static JObject Summary(GameObject go)
        {
            var summary = new JObject
            {
                ["path"] = SceneQuery.GetPath(go.transform),
                ["active"] = go.activeSelf,
            };

            if (go.transform is RectTransform rect)
            {
                summary["anchoredPosition"] = JsonParams.ToJson(rect.anchoredPosition);
                summary["sizeDelta"] = JsonParams.ToJson(rect.sizeDelta);
                summary["anchorMin"] = JsonParams.ToJson(rect.anchorMin);
                summary["anchorMax"] = JsonParams.ToJson(rect.anchorMax);
            }

            return summary;
        }
    }
}
