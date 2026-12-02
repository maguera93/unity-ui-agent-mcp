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

        static readonly string[] ElementTypes = { "empty", "panel", "image", "text", "button", "toggle", "slider", "inputfield", "dropdown", "scrollrect" };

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
                    BuildNode(child, ChildContainer(go), created, $"{trail}/{JsonParams.String(child, "name", $"children[{i}]")}");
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
                parent = ChildContainer(SceneQuery.FindOrThrow(parentPath));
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

                case "inputfield":
                    BuildInputField(go, p, rect);
                    break;

                case "dropdown":
                    BuildDropdown(go, p, rect);
                    break;

                case "scrollrect":
                    BuildScrollRect(go, rect);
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
            // A new undo step: without it the update merges into the previous step (for example the create).
            Undo.IncrementCurrentGroup();
            Undo.RegisterFullObjectHierarchyUndo(go, $"UI Agent: update {go.name}");

            if (JsonParams.Has(p, "parent"))
            {
                var newParent = SceneQuery.FindOrThrow(JsonParams.String(p, "parent")).transform;
                Undo.SetTransformParent(go.transform, ChildContainer(newParent.gameObject), $"UI Agent: move {go.name}");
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

        static GameObject NewRegisteredChild(string name, Transform parent, string undoName)
        {
            var go = NewUiObject(name, parent);
            Undo.RegisterCreatedObjectUndo(go, undoName);
            return go;
        }

        static void StretchWithOffsets(GameObject go, Vector2 offsetMin, Vector2 offsetMax)
        {
            Stretch((RectTransform)go.transform);
            ((RectTransform)go.transform).offsetMin = offsetMin;
            ((RectTransform)go.transform).offsetMax = offsetMax;
        }

        /// <summary>InputField and Dropdown take a legacy UI Text, so textEngine "tmp" cannot be honoured.</summary>
        static void RequireLegacyText(JObject p, string type)
        {
            if (TextComponents.EngineOf(p) == TextComponents.Tmp)
            {
                throw new ArgumentException($"{type} uses legacy UI Text in this version. Use textEngine \"legacy\" or \"auto\".");
            }
        }

        static Text AddLegacyText(GameObject go, string value)
        {
            return (Text)TextComponents.Create(go, value, TextComponents.Legacy);
        }

        /// <summary>
        /// inputfield: a legacy InputField. The root is the background Image; the "Text Area" (clipped by a RectMask2D)
        /// holds the entered Text and the Placeholder.
        /// </summary>
        static void BuildInputField(GameObject go, JObject p, RectTransform rect)
        {
            RequireLegacyText(p, "inputfield");
            var background = go.AddComponent<Image>();
            var input = go.AddComponent<InputField>();
            input.targetGraphic = background;
            rect.sizeDelta = new Vector2(400f, 60f);

            var area = NewRegisteredChild("Text Area", go.transform, "UI Agent: create Text Area");
            StretchWithOffsets(area, new Vector2(10f, 6f), new Vector2(-10f, -7f));
            area.AddComponent<RectMask2D>();

            var entered = NewRegisteredChild("Text", area.transform, "UI Agent: create Text");
            StretchWithOffsets(entered, Vector2.zero, Vector2.zero);
            input.textComponent = AddLegacyText(entered, "");

            var placeholder = NewRegisteredChild("Placeholder", area.transform, "UI Agent: create Placeholder");
            StretchWithOffsets(placeholder, Vector2.zero, Vector2.zero);
            var hint = AddLegacyText(placeholder, "Enter text...");
            hint.color = new Color(0.2f, 0.2f, 0.2f, 0.5f);
            hint.fontStyle = FontStyle.Italic;
            input.placeholder = hint;
        }

        /// <summary>
        /// dropdown: a legacy Dropdown. The root is the background Image with a Label (caption) and an Arrow.
        /// The Template is the list shown when it opens: a ScrollRect with a Viewport, Content and one Item (Toggle).
        /// The Template stays inactive in the scene, as Unity expects.
        /// </summary>
        static void BuildDropdown(GameObject go, JObject p, RectTransform rect)
        {
            RequireLegacyText(p, "dropdown");
            go.AddComponent<Image>();
            var dropdown = go.AddComponent<Dropdown>();
            rect.sizeDelta = new Vector2(400f, 60f);

            var label = NewRegisteredChild("Label", go.transform, "UI Agent: create Label");
            StretchWithOffsets(label, new Vector2(10f, 3f), new Vector2(-30f, -3f));
            dropdown.captionText = AddLegacyText(label, "");

            var arrow = NewRegisteredChild("Arrow", go.transform, "UI Agent: create Arrow");
            var arrowRect = (RectTransform)arrow.transform;
            arrowRect.anchorMin = arrowRect.anchorMax = new Vector2(1f, 0.5f);
            arrowRect.sizeDelta = new Vector2(20f, 20f);
            arrowRect.anchoredPosition = new Vector2(-15f, 0f);
            arrow.AddComponent<Image>();

            var template = NewRegisteredChild("Template", go.transform, "UI Agent: create Template");
            var templateRect = (RectTransform)template.transform;
            templateRect.anchorMin = new Vector2(0f, 0f);
            templateRect.anchorMax = new Vector2(1f, 0f);
            templateRect.pivot = new Vector2(0.5f, 1f);
            templateRect.anchoredPosition = new Vector2(0f, 2f);
            templateRect.sizeDelta = new Vector2(0f, 150f);
            template.AddComponent<Image>();
            var scroll = template.AddComponent<ScrollRect>();

            var viewport = NewRegisteredChild("Viewport", template.transform, "UI Agent: create Viewport");
            StretchWithOffsets(viewport, Vector2.zero, Vector2.zero);
            viewport.AddComponent<RectMask2D>();

            var content = NewRegisteredChild("Content", viewport.transform, "UI Agent: create Content");
            var contentRect = (RectTransform)content.transform;
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.sizeDelta = new Vector2(0f, 28f);

            var item = NewRegisteredChild("Item", content.transform, "UI Agent: create Item");
            var itemRect = (RectTransform)item.transform;
            itemRect.anchorMin = new Vector2(0f, 0.5f);
            itemRect.anchorMax = new Vector2(1f, 0.5f);
            itemRect.sizeDelta = new Vector2(0f, 20f);
            var itemToggle = item.AddComponent<Toggle>();

            var itemBackground = NewRegisteredChild("Item Background", item.transform, "UI Agent: create Item Background");
            StretchWithOffsets(itemBackground, Vector2.zero, Vector2.zero);
            itemToggle.targetGraphic = itemBackground.AddComponent<Image>();

            var itemCheck = NewRegisteredChild("Item Checkmark", item.transform, "UI Agent: create Item Checkmark");
            var checkRect = (RectTransform)itemCheck.transform;
            checkRect.anchorMin = checkRect.anchorMax = new Vector2(0f, 0.5f);
            checkRect.sizeDelta = new Vector2(20f, 20f);
            checkRect.anchoredPosition = new Vector2(10f, 0f);
            itemToggle.graphic = itemCheck.AddComponent<Image>();

            var itemLabel = NewRegisteredChild("Item Label", item.transform, "UI Agent: create Item Label");
            StretchWithOffsets(itemLabel, new Vector2(20f, 1f), new Vector2(-10f, 2f));
            var itemText = AddLegacyText(itemLabel, "");

            scroll.content = contentRect;
            scroll.viewport = (RectTransform)viewport.transform;
            scroll.horizontal = false;
            scroll.vertical = true;

            dropdown.template = templateRect;
            dropdown.itemText = itemText;
            template.SetActive(false);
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
            // A ScrollRect's text is its own only: the Content holds rows, and text is not searched inside it.
            var text = TextComponents.Find(go, includeChildren: go.GetComponent<ScrollRect>() == null);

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
            ApplyLayoutComponents(go, p);

            if (JsonParams.Has(p, "layout"))
            {
                ApplyLayout(ChildContainer(go).gameObject, p["layout"] as JObject ?? throw new ArgumentException("layout must be an object."));
            }
        }

        /// <summary>
        /// Toggle: "isOn". Slider: "minValue", "maxValue", "wholeNumbers", "value".
        /// InputField: "placeholder", "characterLimit". Dropdown: "options" (array of strings), "selectedIndex".
        /// </summary>
        static void ApplyControl(GameObject go, JObject p)
        {
            ApplyToggle(go, p);
            ApplySlider(go, p);
            ApplyInputField(go, p);
            ApplyDropdown(go, p);
            ApplyScrollRect(go, p);
        }

        /// <summary>
        /// Where children go: the Content of a ScrollRect, otherwise the object itself. Layout also goes to the Content.
        /// </summary>
        static Transform ChildContainer(GameObject go)
        {
            var scroll = go.GetComponent<ScrollRect>();
            return scroll != null && scroll.content != null ? scroll.content.transform : go.transform;
        }

        /// <summary>
        /// scrollrect: a ScrollRect with a Viewport (RectMask2D) and a Content that children are added to.
        /// Vertical scrolling by default. horizontal and vertical can be changed later with update_ui_element.
        /// </summary>
        static void BuildScrollRect(GameObject go, RectTransform rect)
        {
            go.AddComponent<Image>();
            var scroll = go.AddComponent<ScrollRect>();
            rect.sizeDelta = new Vector2(400f, 300f);

            var viewport = NewRegisteredChild("Viewport", go.transform, "UI Agent: create Viewport");
            StretchWithOffsets(viewport, Vector2.zero, Vector2.zero);
            viewport.AddComponent<RectMask2D>();

            var content = NewRegisteredChild("Content", viewport.transform, "UI Agent: create Content");
            var contentRect = (RectTransform)content.transform;
            contentRect.pivot = new Vector2(0f, 1f);
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.sizeDelta = Vector2.zero;
            content.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = (RectTransform)viewport.transform;
            scroll.content = contentRect;
            scroll.horizontal = false;
            scroll.vertical = true;
        }

        /// <summary>
        /// horizontal / vertical: the scrolling axis hugs the start (left/top) and grows with its children
        /// (ContentSizeFitter); the other axis stretches to the viewport.
        /// </summary>
        static void ApplyScrollRect(GameObject go, JObject p)
        {
            if (!JsonParams.Has(p, "horizontal") && !JsonParams.Has(p, "vertical"))
            {
                return;
            }

            var scroll = go.GetComponent<ScrollRect>();
            if (scroll == null || scroll.content == null)
            {
                throw new ArgumentException($"'{go.name}' has no ScrollRect with a Content for horizontal or vertical. Use type scrollrect.");
            }

            var horizontal = JsonParams.Bool(p, "horizontal", scroll.horizontal);
            var vertical = JsonParams.Bool(p, "vertical", scroll.vertical);
            scroll.horizontal = horizontal;
            scroll.vertical = vertical;

            var content = scroll.content;
            content.anchorMin = new Vector2(0f, vertical ? 1f : 0f);
            content.anchorMax = new Vector2(horizontal ? 0f : 1f, 1f);
            content.pivot = new Vector2(0f, 1f);

            var fitter = content.GetComponent<ContentSizeFitter>();
            if (fitter == null)
            {
                fitter = Undo.AddComponent<ContentSizeFitter>(content.gameObject);
            }

            fitter.horizontalFit = horizontal ? ContentSizeFitter.FitMode.PreferredSize : ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = vertical ? ContentSizeFitter.FitMode.PreferredSize : ContentSizeFitter.FitMode.Unconstrained;
        }

        static void ApplyInputField(GameObject go, JObject p)
        {
            var input = go.GetComponent<InputField>();
            if (input == null)
            {
                if (JsonParams.Has(p, "placeholder") || JsonParams.Has(p, "characterLimit"))
                {
                    throw new ArgumentException($"'{go.name}' has no InputField for placeholder or characterLimit. Use type inputfield.");
                }

                return;
            }

            // InputField keeps the entered text itself: setting the Text component alone would show "" to the code.
            if (JsonParams.Has(p, "text"))
            {
                input.text = JsonParams.String(p, "text", "");
            }

            if (JsonParams.Has(p, "placeholder"))
            {
                if (input.placeholder == null)
                {
                    throw new ArgumentException($"'{go.name}' has no placeholder text.");
                }

                TextComponents.Apply(input.placeholder, new JObject { ["text"] = JsonParams.String(p, "placeholder", "") });
            }

            if (JsonParams.Has(p, "characterLimit"))
            {
                var limit = JsonParams.Int(p, "characterLimit", 0);
                if (limit < 0)
                {
                    throw new ArgumentException($"characterLimit must be 0 (no limit) or a positive number, got {limit}.");
                }

                input.characterLimit = limit;
            }
        }

        static void ApplyDropdown(GameObject go, JObject p)
        {
            if (!JsonParams.Has(p, "options") && !JsonParams.Has(p, "selectedIndex"))
            {
                return;
            }

            var dropdown = go.GetComponent<Dropdown>();
            if (dropdown == null)
            {
                throw new ArgumentException($"'{go.name}' has no Dropdown for options or selectedIndex. Use type dropdown.");
            }

            if (JsonParams.Has(p, "options"))
            {
                if (!(p["options"] is JArray list))
                {
                    throw new ArgumentException("options must be an array of strings, such as [\"Easy\", \"Hard\"].");
                }

                var entries = new List<Dropdown.OptionData>();
                foreach (var entry in list)
                {
                    if (entry.Type != JTokenType.String)
                    {
                        throw new ArgumentException($"options must be strings; '{entry}' is not.");
                    }

                    entries.Add(new Dropdown.OptionData((string)entry));
                }

                dropdown.ClearOptions();
                dropdown.AddOptions(entries);
            }

            if (JsonParams.Has(p, "selectedIndex"))
            {
                var index = JsonParams.Int(p, "selectedIndex", 0);
                if (index < 0 || index >= dropdown.options.Count)
                {
                    throw new ArgumentException($"selectedIndex {index} is out of range; the dropdown has {dropdown.options.Count} options.");
                }

                dropdown.value = index;
            }
        }

        static void ApplyToggle(GameObject go, JObject p)
        {
            if (JsonParams.Has(p, "isOn"))
            {
                var toggle = go.GetComponent<Toggle>();
                if (toggle == null)
                {
                    throw new ArgumentException($"'{go.name}' has no Toggle for isOn. Use type toggle.");
                }
                // The Toggle shows or hides its checkmark itself at runtime; disabling the Image here would hide it for good.
                toggle.isOn = JsonParams.Bool(p, "isOn", false);
            }

        }

        static void ApplySlider(GameObject go, JObject p)
        {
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
        /// Layout on a GameObject. "type": "vertical", "horizontal", "grid" or "none" adds or replaces the group.
        /// Without "type" no group is added: the keys apply to the group the object already has, and
        /// "sizeFit" applies on its own. Keys: "spacing" (0 or more), "padding" ([left, right, top, bottom]),
        /// "childAlignment"; horizontal/vertical also "childForceExpandWidth/Height" and "childControlWidth/Height";
        /// grid also "cellSize" ([width, height], positive) and "columns" (1 or more). A key that does not fit
        /// the group type is an error. "sizeFit": "none" | "horizontal" | "vertical" | "both" (only changed when given,
        /// and ignored on a ScrollRect's Content, whose fitter follows the scroll axes).
        /// Every check runs before anything changes.
        /// </summary>
        static void ApplyLayout(GameObject go, JObject layout)
        {
            var hasType = JsonParams.Has(layout, "type");
            var type = JsonParams.String(layout, "type", "vertical").ToLowerInvariant();
            if (hasType && type != "vertical" && type != "horizontal" && type != "grid" && type != "none")
            {
                throw new ArgumentException($"Unknown layout type '{type}'. Use vertical, horizontal, grid or none.");
            }

            var spacing = JsonParams.Float(layout, "spacing", 0f);
            if (spacing < 0f)
            {
                throw new ArgumentException($"spacing must be 0 or more, got {spacing}.");
            }

            RectOffset padding = null;
            if (JsonParams.Has(layout, "padding"))
            {
                if (!(layout["padding"] is JArray values) || values.Count != 4
                    || !values.All(v => v.Type == JTokenType.Integer || v.Type == JTokenType.Float))
                {
                    throw new ArgumentException("padding must be [left, right, top, bottom]: four numbers in pixels.");
                }

                padding = new RectOffset((int)values[0], (int)values[1], (int)values[2], (int)values[3]);
            }

            if (JsonParams.Has(layout, "cellSize"))
            {
                var cell = JsonParams.Vector2(layout["cellSize"]);
                if (cell.x <= 0f || cell.y <= 0f)
                {
                    throw new ArgumentException($"cellSize must be two positive numbers in pixels, got [{cell.x}, {cell.y}].");
                }
            }

            if (JsonParams.Has(layout, "columns") && JsonParams.Int(layout, "columns", 1) < 1)
            {
                throw new ArgumentException($"columns must be 1 or more, got {JsonParams.Int(layout, "columns", 1)}.");
            }

            if (JsonParams.Has(layout, "childAlignment"))
            {
                ParseChildAlignment(layout);
            }

            var sizeFit = ParseSizeFit(layout);
            var existingGroups = go.GetComponents<LayoutGroup>();

            if (!hasType)
            {
                if (existingGroups.Length == 0)
                {
                    var groupKey = GroupKeys.FirstOrDefault(k => JsonParams.Has(layout, k));
                    if (groupKey != null)
                    {
                        throw new ArgumentException($"'{groupKey}' needs a layout group, and '{go.name}' has none. " +
                            "Add \"type\": \"vertical\", \"horizontal\" or \"grid\" to create one.");
                    }

                    ApplySizeFit(go, layout, sizeFit);
                    return;
                }

                foreach (var existing in existingGroups)
                {
                    ValidateKeysFit(existing, layout);
                }

                foreach (var existing in existingGroups)
                {
                    Undo.RecordObject(existing, "UI Agent: update layout");
                    UpdateGroup(existing, layout, spacing, padding);
                }

                ApplySizeFit(go, layout, sizeFit);
                return;
            }

            if (type == "none")
            {
                foreach (var existing in existingGroups)
                {
                    Undo.DestroyObjectImmediate(existing);
                }

                ApplySizeFit(go, layout, sizeFit);
                return;
            }

            foreach (var existing in existingGroups)
            {
                Undo.DestroyObjectImmediate(existing);
            }

            ApplySizeFit(go, layout, sizeFit);

            LayoutGroup group;
            if (type == "grid")
            {
                group = ConfigureGrid(Undo.AddComponent<GridLayoutGroup>(go), layout, spacing);
            }
            else
            {
                var linear = type == "vertical"
                    ? (HorizontalOrVerticalLayoutGroup)Undo.AddComponent<VerticalLayoutGroup>(go)
                    : Undo.AddComponent<HorizontalLayoutGroup>(go);
                ConfigureLinear(linear, layout, spacing);
                group = linear;
            }

            if (padding != null)
            {
                group.padding = padding;
            }
        }

        static readonly string[] GroupKeys =
        {
            "spacing", "padding", "childAlignment", "childForceExpandWidth", "childForceExpandHeight",
            "childControlWidth", "childControlHeight", "cellSize", "columns",
        };

        static readonly string[] LinearOnlyKeys = { "childForceExpandWidth", "childForceExpandHeight", "childControlWidth", "childControlHeight" };
        static readonly string[] GridOnlyKeys = { "cellSize", "columns" };

        /// <summary>A key only fits the group types that have it: child* on horizontal/vertical, cellSize and columns on grid.</summary>
        static void ValidateKeysFit(LayoutGroup group, JObject layout)
        {
            if (group is GridLayoutGroup)
            {
                var linearKey = LinearOnlyKeys.FirstOrDefault(k => JsonParams.Has(layout, k));
                if (linearKey != null)
                {
                    throw new ArgumentException($"'{linearKey}' only applies to horizontal or vertical layouts, and this object has a grid layout.");
                }
            }
            else
            {
                var gridKey = GridOnlyKeys.FirstOrDefault(k => JsonParams.Has(layout, k));
                if (gridKey != null)
                {
                    throw new ArgumentException($"'{gridKey}' only applies to grid layouts, and this object has a {(group is VerticalLayoutGroup ? "vertical" : "horizontal")} layout.");
                }
            }
        }

        /// <summary>Applies only the keys present, to a group that already exists.</summary>
        static void UpdateGroup(LayoutGroup group, JObject layout, float spacing, RectOffset padding)
        {
            if (padding != null)
            {
                group.padding = padding;
            }

            if (JsonParams.Has(layout, "spacing"))
            {
                if (group is HorizontalOrVerticalLayoutGroup linear)
                {
                    linear.spacing = spacing;
                }
                else if (group is GridLayoutGroup grid)
                {
                    grid.spacing = new Vector2(spacing, spacing);
                }
            }

            ApplyChildAlignment(group, layout);

            if (group is HorizontalOrVerticalLayoutGroup linearGroup)
            {
                linearGroup.childForceExpandWidth = JsonParams.Bool(layout, "childForceExpandWidth", linearGroup.childForceExpandWidth);
                linearGroup.childForceExpandHeight = JsonParams.Bool(layout, "childForceExpandHeight", linearGroup.childForceExpandHeight);
                linearGroup.childControlWidth = JsonParams.Bool(layout, "childControlWidth", linearGroup.childControlWidth);
                linearGroup.childControlHeight = JsonParams.Bool(layout, "childControlHeight", linearGroup.childControlHeight);
            }

            if (group is GridLayoutGroup gridGroup)
            {
                if (JsonParams.Has(layout, "cellSize"))
                {
                    gridGroup.cellSize = JsonParams.Vector2(layout["cellSize"]);
                }

                if (JsonParams.Has(layout, "columns"))
                {
                    gridGroup.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                    gridGroup.constraintCount = JsonParams.Int(layout, "columns", 1);
                }
            }
        }

        /// <summary>
        /// Per-element layout components, each validated before anything changes and removed with false:
        /// "layoutElement": {minWidth, minHeight, preferredWidth, preferredHeight, flexibleWidth, flexibleHeight, ignoreLayout};
        /// "aspectRatioFitter": {mode: none | width-controls-height | height-controls-width | fit-in-parent | envelope-parent, ratio > 0};
        /// "rectMask2D": true | false.
        /// </summary>
        static void ApplyLayoutComponents(GameObject go, JObject p)
        {
            ApplyLayoutElement(go, p);
            ApplyAspectRatioFitter(go, p);
            ApplyRectMask2D(go, p);
        }

        static readonly string[] LayoutElementSizeKeys = { "minWidth", "minHeight", "preferredWidth", "preferredHeight", "flexibleWidth", "flexibleHeight" };

        static void ApplyLayoutElement(GameObject go, JObject p)
        {
            if (!JsonParams.Has(p, "layoutElement"))
            {
                return;
            }

            if (p["layoutElement"].Type == JTokenType.Boolean && !(bool)p["layoutElement"])
            {
                foreach (var existing in go.GetComponents<LayoutElement>())
                {
                    Undo.DestroyObjectImmediate(existing);
                }

                return;
            }

            if (!(p["layoutElement"] is JObject options))
            {
                throw new ArgumentException("layoutElement must be an object such as {\"minWidth\": 100, \"flexibleWidth\": 1}, or false to remove it.");
            }

            // Validate every key first, so a bad value changes nothing.
            var allowed = LayoutElementSizeKeys.Concat(new[] { "ignoreLayout" }).ToArray();
            foreach (var property in options.Properties())
            {
                if (!allowed.Contains(property.Name))
                {
                    throw new ArgumentException($"Unknown layoutElement key '{property.Name}'. Use one of: {string.Join(", ", allowed)}.");
                }

                if (property.Name == "ignoreLayout")
                {
                    if (property.Value.Type != JTokenType.Boolean)
                    {
                        throw new ArgumentException("layoutElement.ignoreLayout must be true or false.");
                    }
                }
                else if (!(property.Value.Type == JTokenType.Integer || property.Value.Type == JTokenType.Float) || (float)property.Value < 0f)
                {
                    throw new ArgumentException($"layoutElement.{property.Name} must be a number of 0 or more, got {property.Value}.");
                }
            }

            var element = go.GetComponent<LayoutElement>();
            if (element == null)
            {
                element = Undo.AddComponent<LayoutElement>(go);
            }
            else
            {
                Undo.RecordObject(element, $"UI Agent: layoutElement {go.name}");
            }

            foreach (var property in options.Properties())
            {
                switch (property.Name)
                {
                    case "minWidth": element.minWidth = (float)property.Value; break;
                    case "minHeight": element.minHeight = (float)property.Value; break;
                    case "preferredWidth": element.preferredWidth = (float)property.Value; break;
                    case "preferredHeight": element.preferredHeight = (float)property.Value; break;
                    case "flexibleWidth": element.flexibleWidth = (float)property.Value; break;
                    case "flexibleHeight": element.flexibleHeight = (float)property.Value; break;
                    case "ignoreLayout": element.ignoreLayout = (bool)property.Value; break;
                }
            }
        }

        static void ApplyAspectRatioFitter(GameObject go, JObject p)
        {
            if (!JsonParams.Has(p, "aspectRatioFitter"))
            {
                return;
            }

            if (p["aspectRatioFitter"].Type == JTokenType.Boolean && !(bool)p["aspectRatioFitter"])
            {
                foreach (var existing in go.GetComponents<AspectRatioFitter>())
                {
                    Undo.DestroyObjectImmediate(existing);
                }

                return;
            }

            if (!(p["aspectRatioFitter"] is JObject options))
            {
                throw new ArgumentException("aspectRatioFitter must be an object such as {\"mode\": \"envelope-parent\", \"ratio\": 1.5}, or false to remove it.");
            }

            var modes = new Dictionary<string, AspectRatioFitter.AspectMode>(StringComparer.OrdinalIgnoreCase)
            {
                ["none"] = AspectRatioFitter.AspectMode.None,
                ["width-controls-height"] = AspectRatioFitter.AspectMode.WidthControlsHeight,
                ["height-controls-width"] = AspectRatioFitter.AspectMode.HeightControlsWidth,
                ["fit-in-parent"] = AspectRatioFitter.AspectMode.FitInParent,
                ["envelope-parent"] = AspectRatioFitter.AspectMode.EnvelopeParent,
            };

            // Validate before changing anything.
            var modeName = JsonParams.String(options, "mode", "none");
            if (!modes.TryGetValue(modeName, out var mode))
            {
                throw new ArgumentException($"Unknown aspectRatioFitter mode '{modeName}'. Use one of: {string.Join(", ", modes.Keys)}.");
            }

            if (JsonParams.Has(options, "ratio"))
            {
                var ratio = options["ratio"];
                if ((ratio.Type != JTokenType.Integer && ratio.Type != JTokenType.Float) || (float)ratio <= 0f)
                {
                    throw new ArgumentException($"aspectRatioFitter.ratio must be a number above 0, got {ratio}.");
                }
            }

            var fitter = go.GetComponent<AspectRatioFitter>();
            if (fitter == null)
            {
                fitter = Undo.AddComponent<AspectRatioFitter>(go);
            }
            else
            {
                Undo.RecordObject(fitter, $"UI Agent: aspectRatioFitter {go.name}");
            }

            fitter.aspectMode = mode;
            if (JsonParams.Has(options, "ratio"))
            {
                fitter.aspectRatio = JsonParams.Float(options, "ratio", 1f);
            }
        }

        static void ApplyRectMask2D(GameObject go, JObject p)
        {
            if (!JsonParams.Has(p, "rectMask2D"))
            {
                return;
            }

            if (p["rectMask2D"].Type != JTokenType.Boolean)
            {
                throw new ArgumentException("rectMask2D must be true (add the mask) or false (remove it).");
            }

            var masks = go.GetComponents<RectMask2D>();
            if ((bool)p["rectMask2D"])
            {
                if (masks.Length == 0)
                {
                    Undo.AddComponent<RectMask2D>(go);
                }
            }
            else
            {
                foreach (var mask in masks)
                {
                    Undo.DestroyObjectImmediate(mask);
                }
            }
        }

        /// <summary>
        /// Replaces the ContentSizeFitter when "sizeFit" is given. A ScrollRect's Content keeps the fitter that its
        /// scroll axes need (set by ApplyScrollRect), so sizeFit never removes or replaces it there.
        /// </summary>
        static void ApplySizeFit(GameObject go, JObject layout, (bool horizontal, bool vertical) sizeFit)
        {
            if (!JsonParams.Has(layout, "sizeFit") || IsScrollContent(go))
            {
                return;
            }

            foreach (var fitter in go.GetComponents<ContentSizeFitter>())
            {
                Undo.DestroyObjectImmediate(fitter);
            }

            if (sizeFit.horizontal || sizeFit.vertical)
            {
                var added = Undo.AddComponent<ContentSizeFitter>(go);
                added.horizontalFit = sizeFit.horizontal ? ContentSizeFitter.FitMode.PreferredSize : ContentSizeFitter.FitMode.Unconstrained;
                added.verticalFit = sizeFit.vertical ? ContentSizeFitter.FitMode.PreferredSize : ContentSizeFitter.FitMode.Unconstrained;
            }
        }

        static bool IsScrollContent(GameObject go)
        {
            var scrollObject = go.transform.parent != null && go.transform.parent.parent != null
                ? go.transform.parent.parent.gameObject
                : null;
            var scroll = scrollObject != null ? scrollObject.GetComponent<ScrollRect>() : null;
            return scroll != null && scroll.content == go.transform;
        }

        static (bool horizontal, bool vertical) ParseSizeFit(JObject layout)
        {
            var value = JsonParams.String(layout, "sizeFit", "none").ToLowerInvariant();
            switch (value)
            {
                case "none": return (false, false);
                case "horizontal": return (true, false);
                case "vertical": return (false, true);
                case "both": return (true, true);
                default:
                    throw new ArgumentException($"Unknown sizeFit '{value}'. Use none, horizontal, vertical or both.");
            }
        }

        static void ConfigureLinear(HorizontalOrVerticalLayoutGroup group, JObject layout, float spacing)
        {
            group.spacing = spacing;
            group.childForceExpandWidth = JsonParams.Bool(layout, "childForceExpandWidth", false);
            group.childForceExpandHeight = JsonParams.Bool(layout, "childForceExpandHeight", false);
            group.childControlWidth = JsonParams.Bool(layout, "childControlWidth", false);
            group.childControlHeight = JsonParams.Bool(layout, "childControlHeight", false);
            ApplyChildAlignment(group, layout);
        }

        static GridLayoutGroup ConfigureGrid(GridLayoutGroup grid, JObject layout, float spacing)
        {
            var cell = new Vector2(100f, 100f);
            if (JsonParams.Has(layout, "cellSize"))
            {
                cell = JsonParams.Vector2(layout["cellSize"]);
                if (cell.x <= 0f || cell.y <= 0f)
                {
                    throw new ArgumentException($"cellSize must be two positive numbers in pixels, got [{cell.x}, {cell.y}].");
                }
            }

            grid.cellSize = cell;
            grid.spacing = new Vector2(spacing, spacing);

            if (JsonParams.Has(layout, "columns"))
            {
                var columns = JsonParams.Int(layout, "columns", 1);
                if (columns < 1)
                {
                    throw new ArgumentException($"columns must be 1 or more, got {columns}.");
                }

                grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                grid.constraintCount = columns;
            }

            ApplyChildAlignment(grid, layout);
            return grid;
        }

        static void ApplyChildAlignment(LayoutGroup group, JObject layout)
        {
            if (JsonParams.Has(layout, "childAlignment"))
            {
                group.childAlignment = ParseChildAlignment(layout);
            }
        }

        /// <summary>"upper-center", "middle_left", "LowerRight"... to a TextAnchor. Throws on an unknown name.</summary>
        static TextAnchor ParseChildAlignment(JObject layout)
        {
            var value = JsonParams.String(layout, "childAlignment").Replace("-", "").Replace("_", "");
            if (!Enum.TryParse(value, true, out TextAnchor anchor))
            {
                throw new ArgumentException($"Unknown childAlignment '{value}'.");
            }

            return anchor;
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
