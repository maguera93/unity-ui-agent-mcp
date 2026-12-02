using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// Text for uGUI objects. The "textEngine" parameter picks the component:
    /// "auto" (default) uses TextMeshPro when it is installed and has a default font asset,
    /// otherwise legacy UI Text; "tmp" requires TextMeshPro; "legacy" always uses UI Text.
    /// TextMeshPro is reached through <see cref="TmpReflection"/> because the asmdef cannot
    /// reference its assembly conditionally, and the package must compile without TextMeshPro.
    /// </summary>
    static class TextComponents
    {
        public const string Auto = "auto";
        public const string Tmp = "tmp";
        public const string Legacy = "legacy";

        public static string EngineOf(JObject p)
        {
            var engine = JsonParams.String(p, "textEngine", Auto).ToLowerInvariant();
            if (engine != Auto && engine != Tmp && engine != Legacy)
            {
                throw new ArgumentException($"Unknown textEngine '{engine}'. Use auto, tmp or legacy.");
            }

            return engine;
        }

        /// <summary>True when "auto" would create TextMeshPro text in this project.</summary>
        public static bool UsesTmpByDefault()
        {
            return TmpReflection.Installed && TmpReflection.DefaultFont() != null;
        }

        public static Graphic Create(GameObject go, string value, string engine)
        {
            if (engine == Legacy)
            {
                return AddLegacy(go, value);
            }

            if (engine == Tmp)
            {
                return AddTmpOrThrow(go, value);
            }

            return UsesTmpByDefault() ? AddTmpOrThrow(go, value) : AddLegacy(go, value);
        }

        /// <summary>Finds the text on the object, and optionally on its children (buttons keep their label there).</summary>
        public static Graphic Find(GameObject go, bool includeChildren)
        {
            var found = FindOn(go);
            if (found == null && includeChildren)
            {
                found = FindInChildren(go);
            }

            return found;
        }

        public static string GetText(Graphic graphic)
        {
            if (graphic is Text legacy)
            {
                return legacy.text;
            }

            return TmpReflection.IsTmp(graphic) ? (string)TmpReflection.Get(graphic, "text") : string.Empty;
        }

        /// <summary>Applies the text properties present in p: text, fontSize, textColor, alignment, fontStyle.</summary>
        public static void Apply(Graphic graphic, JObject p)
        {
            var isTmp = TmpReflection.IsTmp(graphic);
            var legacy = graphic as Text;

            if (JsonParams.Has(p, "font"))
            {
                SetFont(graphic, JsonParams.String(p, "font"));
            }

            if (JsonParams.Has(p, "text"))
            {
                var value = JsonParams.String(p, "text");
                if (isTmp) TmpReflection.Set(graphic, "text", value);
                else legacy.text = value;
            }

            if (JsonParams.Has(p, "fontSize"))
            {
                var size = JsonParams.Int(p, "fontSize", 0);
                if (isTmp) TmpReflection.Set(graphic, "fontSize", (float)size);
                else legacy.fontSize = size;
            }

            if (JsonParams.Has(p, "textColor"))
            {
                graphic.color = JsonParams.Color(JsonParams.String(p, "textColor"));
            }

            if (JsonParams.Has(p, "alignment"))
            {
                var value = JsonParams.String(p, "alignment").Replace("-", "").Replace("_", "");
                if (string.Equals(value, "center", StringComparison.OrdinalIgnoreCase))
                {
                    value = "MiddleCenter";
                }

                if (!Enum.TryParse(value, true, out TextAnchor anchor))
                {
                    throw new ArgumentException($"Unknown alignment '{value}'. Use values like upper-left, middle-center or lower-right.");
                }

                if (isTmp) TmpReflection.Set(graphic, "alignment", TmpReflection.AlignmentFor(anchor));
                else legacy.alignment = anchor;
            }

            if (JsonParams.Has(p, "fontStyle"))
            {
                var value = JsonParams.String(p, "fontStyle").Replace("-", "").Replace("_", "");
                if (!Enum.TryParse(value, true, out FontStyle style))
                {
                    throw new ArgumentException($"Unknown fontStyle '{value}'. Use normal, bold, italic or bold-and-italic.");
                }

                if (isTmp) TmpReflection.Set(graphic, "fontStyle", TmpReflection.FontStyleFor(style));
                else legacy.fontStyle = style;
            }
        }

        /// <summary>Adds the text, font size and alignment of a text component to a hierarchy node.</summary>
        public static void Describe(Graphic graphic, JObject node)
        {
            if (graphic is Text legacy)
            {
                node["text"] = legacy.text;
                node["fontSize"] = legacy.fontSize;
                node["alignment"] = legacy.alignment.ToString();
                return;
            }

            if (TmpReflection.IsTmp(graphic))
            {
                node["text"] = (string)TmpReflection.Get(graphic, "text");
                node["fontSize"] = (float)TmpReflection.Get(graphic, "fontSize");
                node["alignment"] = TmpReflection.AnchorOf(TmpReflection.Get(graphic, "alignment")).ToString();
            }
        }

        /// <summary>
        /// font: a Unity Font (.ttf/.otf) for legacy UI Text, or a TMP Font Asset (e.g. the "&lt;name&gt; SDF.asset"
        /// that import_font makes) for TextMeshPro. Each engine says which one it needs.
        /// </summary>
        static void SetFont(Graphic graphic, string path)
        {
            if (!path.StartsWith("Assets/", StringComparison.Ordinal))
            {
                throw new ArgumentException($"font '{path}' must be inside the project's Assets folder, e.g. 'Assets/Fonts/Inter.ttf'.");
            }

            var unityFont = AssetDatabase.LoadAssetAtPath<Font>(path);
            var tmpFont = TmpReflection.LoadFontAsset(path);

            if (graphic is Text legacy)
            {
                if (unityFont != null)
                {
                    legacy.font = unityFont;
                    return;
                }

                throw new ArgumentException(tmpFont != null
                    ? $"font '{path}' is a TMP Font Asset, but this text uses legacy UI Text. Use the .ttf or .otf file, or create the text with textEngine 'tmp'."
                    : $"No Unity Font at '{path}'. Use a .ttf or .otf file inside Assets.");
            }

            if (TmpReflection.IsTmp(graphic))
            {
                if (tmpFont != null)
                {
                    TmpReflection.Set(graphic, "font", tmpFont);
                    return;
                }

                throw new ArgumentException(unityFont != null
                    ? $"font '{path}' is a Unity Font, but this text uses TextMeshPro. Use the TMP Font Asset made by import_font ('<name> SDF.asset'), or create the text with textEngine 'legacy'."
                    : $"No TMP Font Asset at '{path}'. Use the '<name> SDF.asset' made by import_font.");
            }

            throw new ArgumentException("font can only be set on a text object.");
        }

        static Graphic FindOn(GameObject go)
        {
            var legacy = go.GetComponent<Text>();
            if (legacy != null)
            {
                return legacy;
            }

            return TmpReflection.FindOn(go);
        }

        static Graphic FindInChildren(GameObject go)
        {
            var legacy = go.GetComponentInChildren<Text>(true);
            if (legacy != null)
            {
                return legacy;
            }

            return TmpReflection.FindInChildren(go);
        }

        static Graphic AddLegacy(GameObject go, string value)
        {
            var text = go.AddComponent<Text>();
            text.font = DefaultFont();
            text.text = value;
            text.fontSize = 36;
            text.color = new Color(0.12f, 0.12f, 0.12f, 1f);
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            return text;
        }

        static Font DefaultFont()
        {
#if UNITY_2022_2_OR_NEWER
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
            return Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
        }

        static Graphic AddTmpOrThrow(GameObject go, string value)
        {
            if (!TmpReflection.Installed)
            {
                throw new ArgumentException("textEngine 'tmp' needs TextMeshPro, which is not installed. Install com.unity.textmeshpro (com.unity.ugui 2.x includes it in Unity 6) or use textEngine 'legacy'.");
            }

            // Check before AddComponent so a failed call leaves no half-built object behind.
            // A project without TMP Essential Resources gets them imported silently here: otherwise
            // TextMeshPro opens its modal importer window, which blocks an agent until someone closes it.
            TmpReflection.RequireEssentials();
            var font = TmpReflection.DefaultFont();
            if (font == null)
            {
                throw new ArgumentException("textEngine 'tmp' needs TextMeshPro's default font, which is missing. Open Window > TextMeshPro > Import TMP Essential Resources, or use textEngine 'legacy'.");
            }

            var text = TmpReflection.AddUgui(go);
            TmpReflection.Set(text, "font", font);
            TmpReflection.Set(text, "text", value);
            TmpReflection.Set(text, "fontSize", 36f);
            text.color = new Color(0.12f, 0.12f, 0.12f, 1f);
            TmpReflection.Set(text, "alignment", TmpReflection.AlignmentFor(TextAnchor.MiddleCenter));
            TmpReflection.Set(text, "enableWordWrapping", true);
            TmpReflection.Set(text, "overflowMode", TmpReflection.OverflowTruncate());
            return text;
        }
    }

    /// <summary>
    /// Reads and writes TextMeshPro components by reflection, so this assembly needs no reference to
    /// TextMeshPro and still compiles without it. <see cref="Installed"/> is true when the TMP assembly
    /// is loaded; UI_AGENT_TMP (asmdef versionDefines) reports the same thing at compile time.
    /// </summary>
    static class TmpReflection
    {
        const string TextTypeName = "TMPro.TMP_Text, Unity.TextMeshPro";
        const string UguiTypeName = "TMPro.TextMeshProUGUI, Unity.TextMeshPro";
        const string SettingsTypeName = "TMPro.TMP_Settings, Unity.TextMeshPro";
        const string AlignmentTypeName = "TMPro.TextAlignmentOptions, Unity.TextMeshPro";
        const string OverflowTypeName = "TMPro.TextOverflowModes, Unity.TextMeshPro";
        const string FontStylesTypeName = "TMPro.FontStyles, Unity.TextMeshPro";
        const string FontAssetTypeName = "TMPro.TMP_FontAsset, Unity.TextMeshPro";
        const string SettingsResourceName = "TMP Settings";

        static readonly string[] ImporterTypeNames =
        {
            "TMPro.TMP_PackageResourceImporter, Unity.TextMeshPro",
            "TMPro.TMP_PackageResourceImporter, Unity.TextMeshPro.Editor",
        };

        // TextAnchor (uGUI alignment) -> TextAlignmentOptions member name.
        static readonly Dictionary<TextAnchor, string> AlignmentNames = new Dictionary<TextAnchor, string>
        {
            [TextAnchor.UpperLeft] = "TopLeft",
            [TextAnchor.UpperCenter] = "Top",
            [TextAnchor.UpperRight] = "TopRight",
            [TextAnchor.MiddleLeft] = "Left",
            [TextAnchor.MiddleCenter] = "Center",
            [TextAnchor.MiddleRight] = "Right",
            [TextAnchor.LowerLeft] = "BottomLeft",
            [TextAnchor.LowerCenter] = "Bottom",
            [TextAnchor.LowerRight] = "BottomRight",
        };

        static bool _resolved;
        static bool _importStarted;
        static Type _text, _ugui, _settings, _alignment, _overflow, _fontStyles, _fontAsset;

        public static bool Installed
        {
            get
            {
                Resolve();
                return _text != null && _ugui != null;
            }
        }

        public static bool IsTmp(object component)
        {
            Resolve();
            return _text != null && _text.IsInstanceOfType(component);
        }

        public static Graphic AddUgui(GameObject go)
        {
            Resolve();
            return (Graphic)go.AddComponent(_ugui);
        }

        public static Graphic FindOn(GameObject go)
        {
            Resolve();
            return _text == null ? null : go.GetComponent(_text) as Graphic;
        }

        public static Graphic FindInChildren(GameObject go)
        {
            Resolve();
            return _text == null ? null : go.GetComponentInChildren(_text, true) as Graphic;
        }

        public static UnityEngine.Object DefaultFont()
        {
            // Reading TMP_Settings without its asset makes TextMeshPro open its importer window,
            // so look for the asset first and never touch TMP_Settings when it is missing.
            if (!EssentialsPresent())
            {
                return null;
            }

            return _settings.GetProperty("defaultFontAsset")?.GetValue(null) as UnityEngine.Object;
        }

        /// <summary>True when TextMeshPro is installed and its "TMP Settings" asset is in a Resources folder.</summary>
        public static bool EssentialsPresent()
        {
            Resolve();
            return _settings != null && Resources.Load(SettingsResourceName, _settings) != null;
        }

        /// <summary>
        /// Returns true when TMP Essential Resources are present. When TextMeshPro is installed but they
        /// are missing, starts importing them without any dialog and returns false: Unity runs the
        /// package import on a later Editor update, so the caller must try again.
        /// </summary>
        public static bool EnsureEssentials()
        {
            if (EssentialsPresent())
            {
                _importStarted = false;
                return true;
            }

            if (!Installed || _importStarted)
            {
                return false;
            }

            var import = ImportResourcesMethod();
            if (import != null)
            {
                import.Invoke(null, new object[] { true, false, false });
                _importStarted = true;
            }

            return false;
        }

        /// <summary>
        /// Like <see cref="EnsureEssentials"/>, but throws an error the agent can act on when the
        /// essentials are not there yet.
        /// </summary>
        public static void RequireEssentials()
        {
            if (EnsureEssentials())
            {
                return;
            }

            throw new ArgumentException(_importStarted
                ? "TextMeshPro's TMP Essential Resources were missing and are being imported now, without any dialog. Retry this call in a few seconds, or use textEngine 'legacy'."
                : "TextMeshPro's TMP Essential Resources are missing and could not be imported automatically. Open Window > TextMeshPro > Import TMP Essential Resources, or use textEngine 'legacy'.");
        }

        /// <summary>
        /// TMP_PackageResourceImporter.ImportResources(importEssentials, importExamples, interactive).
        /// It lives in Unity.TextMeshPro (com.unity.ugui 2.x) or Unity.TextMeshPro.Editor (com.unity.textmeshpro 3.x).
        /// </summary>
        public static MethodInfo ImportResourcesMethod()
        {
            foreach (var typeName in ImporterTypeNames)
            {
                var method = Type.GetType(typeName)?.GetMethod("ImportResources",
                    BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(bool), typeof(bool), typeof(bool) }, null);
                if (method != null)
                {
                    return method;
                }
            }

            return null;
        }

        public static object AlignmentFor(TextAnchor anchor)
        {
            Resolve();
            return Enum.Parse(_alignment, AlignmentNames[anchor]);
        }

        public static TextAnchor AnchorOf(object alignment)
        {
            var name = alignment.ToString();
            foreach (var pair in AlignmentNames)
            {
                if (pair.Value == name)
                {
                    return pair.Key;
                }
            }

            return TextAnchor.MiddleCenter;
        }

        public static object FontStyleFor(FontStyle style)
        {
            Resolve();
            switch (style)
            {
                case FontStyle.Bold:
                    return Enum.Parse(_fontStyles, "Bold");
                case FontStyle.Italic:
                    return Enum.Parse(_fontStyles, "Italic");
                case FontStyle.BoldAndItalic:
                    return Enum.ToObject(_fontStyles,
                        Convert.ToInt32(Enum.Parse(_fontStyles, "Bold")) | Convert.ToInt32(Enum.Parse(_fontStyles, "Italic")));
                default:
                    return Enum.Parse(_fontStyles, "Normal");
            }
        }

        /// <summary>Loads a TMP_FontAsset at an asset path, or null when the path holds another asset.</summary>
        public static UnityEngine.Object LoadFontAsset(string path)
        {
            Resolve();
            return _fontAsset == null ? null : AssetDatabase.LoadAssetAtPath(path, _fontAsset);
        }

        public static object OverflowTruncate()
        {
            Resolve();
            return Enum.Parse(_overflow, "Truncate");
        }

        public static object Get(object target, string property)
        {
            return target.GetType().GetProperty(property).GetValue(target);
        }

        public static void Set(object target, string property, object value)
        {
            target.GetType().GetProperty(property).SetValue(target, value);
        }

        static void Resolve()
        {
            if (_resolved)
            {
                return;
            }

            _text = Type.GetType(TextTypeName);
            _ugui = Type.GetType(UguiTypeName);
            _settings = Type.GetType(SettingsTypeName);
            _alignment = Type.GetType(AlignmentTypeName);
            _overflow = Type.GetType(OverflowTypeName);
            _fontStyles = Type.GetType(FontStylesTypeName);
            _fontAsset = Type.GetType(FontAssetTypeName);
            _resolved = true;
        }
    }
}
