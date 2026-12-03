using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// set_component_property: sets one serialized field of a component on an object, through SerializedObject,
    /// inside a single Undo step. The value is checked against the field type before anything changes.
    /// Parameters: path, component (type name such as "Image"), property (Unity serialized name such as "m_Color"),
    /// value (JSON). Supported types: int, bool, float, string, enum (name or index), Color (hex string),
    /// Vector2 ([x, y]), Vector3 ([x, y, z]), Vector4 ([x, y, z, w]), Rect ([x, y, width, height]), Vector2Int,
    /// Vector3Int, and ObjectReference (asset path under Assets/, or null to clear).
    /// </summary>
    static class PropertyCommands
    {
        public static JToken SetComponentProperty(JObject p)
        {
            var go = SceneQuery.FindOrThrow(JsonParams.String(p, "path"));
            var componentName = JsonParams.String(p, "component")
                ?? throw new ArgumentException("component is required, for example \"Image\" or \"Text\".");
            var propertyPath = JsonParams.String(p, "property")
                ?? throw new ArgumentException("property is required: the Unity serialized name, such as \"m_Color\".");
            if (!p.ContainsKey("value"))
            {
                throw new ArgumentException($"value is required for {componentName}.{propertyPath}.");
            }

            var component = FindComponent(go, componentName);
            var serialized = new SerializedObject(component);
            serialized.Update();

            var property = serialized.FindProperty(propertyPath);
            if (property == null)
            {
                throw new ArgumentException($"'{componentName}' on '{go.name}' has no serialized property '{propertyPath}'. " +
                    "Use the Unity field name, such as m_Color, m_Interactable or m_FontData.m_FontSize (nested fields use dots).");
            }

            // Check and convert first: a rejected value must not leave an Undo step behind.
            var assign = ValueSetter(property, componentName, propertyPath, p["value"]);

            Undo.IncrementCurrentGroup();
            Undo.RecordObject(component, $"UI Agent: set {componentName}.{propertyPath}");
            assign();
            serialized.ApplyModifiedProperties();

            return new JObject
            {
                ["path"] = SceneQuery.GetPath(go.transform),
                ["component"] = componentName,
                ["property"] = propertyPath,
            };
        }

        static Component FindComponent(GameObject go, string componentName)
        {
            var components = go.GetComponents<Component>();
            var match = components.FirstOrDefault(c => c != null && string.Equals(c.GetType().Name, componentName, StringComparison.OrdinalIgnoreCase))
                ?? components.FirstOrDefault(c => c != null && string.Equals(c.GetType().FullName, componentName, StringComparison.OrdinalIgnoreCase));

            if (match == null)
            {
                var available = string.Join(", ", components.Where(c => c != null).Select(c => c.GetType().Name));
                throw new ArgumentException($"'{go.name}' has no {componentName} component. Components on it: {available}.");
            }

            return match;
        }

        /// <summary>Checks the JSON value against the field type and returns the assignment, or throws with the expected type.</summary>
        static Action ValueSetter(SerializedProperty property, string componentName, string propertyPath, JToken value)
        {
            var where = $"{componentName}.{propertyPath}";
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                    // Only whole JSON integers inside the int range: 3.7 must not be truncated to 3.
                    if (value.Type != JTokenType.Integer || (long)value < int.MinValue || (long)value > int.MaxValue)
                    {
                        throw TypeError(where, "an integer", value);
                    }

                    var integer = (int)value;
                    return () => property.intValue = integer;

                case SerializedPropertyType.Float:
                    var number = RequireNumber(value, where, "a number");
                    return () => property.floatValue = (float)number;

                case SerializedPropertyType.Boolean:
                    if (value.Type != JTokenType.Boolean)
                    {
                        throw TypeError(where, "a boolean (true or false)", value);
                    }

                    var flag = (bool)value;
                    return () => property.boolValue = flag;

                case SerializedPropertyType.String:
                    if (value.Type != JTokenType.String)
                    {
                        throw TypeError(where, "a string", value);
                    }

                    var text = (string)value;
                    return () => property.stringValue = text;

                case SerializedPropertyType.Enum:
                    var index = EnumIndex(property, where, value);
                    return () => property.enumValueIndex = index;

                case SerializedPropertyType.Color:
                    if (value.Type != JTokenType.String)
                    {
                        throw TypeError(where, "a hex colour such as \"#FF0000\"", value);
                    }

                    var color = JsonParams.Color((string)value);
                    return () => property.colorValue = color;

                case SerializedPropertyType.Vector2:
                    if (!(value is JArray pair) || pair.Count != 2)
                    {
                        throw TypeError(where, "[x, y]", value);
                    }

                    var vector2 = new Vector2((float)RequireNumber(pair[0], where, "a number"), (float)RequireNumber(pair[1], where, "a number"));
                    return () => property.vector2Value = vector2;

                case SerializedPropertyType.Vector3:
                    if (!(value is JArray triple) || triple.Count != 3)
                    {
                        throw TypeError(where, "[x, y, z]", value);
                    }

                    var vector3 = new Vector3((float)RequireNumber(triple[0], where, "a number"),
                        (float)RequireNumber(triple[1], where, "a number"),
                        (float)RequireNumber(triple[2], where, "a number"));
                    return () => property.vector3Value = vector3;

                case SerializedPropertyType.Vector4:
                    if (!(value is JArray quad) || quad.Count != 4)
                    {
                        throw TypeError(where, "[x, y, z, w]", value);
                    }

                    var vector4 = new Vector4((float)RequireNumber(quad[0], where, "a number"), (float)RequireNumber(quad[1], where, "a number"),
                        (float)RequireNumber(quad[2], where, "a number"), (float)RequireNumber(quad[3], where, "a number"));
                    return () => property.vector4Value = vector4;

                case SerializedPropertyType.Rect:
                    if (!(value is JArray box) || box.Count != 4)
                    {
                        throw TypeError(where, "[x, y, width, height]", value);
                    }

                    var rect = new Rect((float)RequireNumber(box[0], where, "a number"), (float)RequireNumber(box[1], where, "a number"),
                        (float)RequireNumber(box[2], where, "a number"), (float)RequireNumber(box[3], where, "a number"));
                    return () => property.rectValue = rect;

                case SerializedPropertyType.Vector2Int:
                    if (!(value is JArray intPair) || intPair.Count != 2)
                    {
                        throw TypeError(where, "[x, y] with whole numbers", value);
                    }

                    var vector2Int = new Vector2Int(RequireInt(intPair[0], where), RequireInt(intPair[1], where));
                    return () => property.vector2IntValue = vector2Int;

                case SerializedPropertyType.Vector3Int:
                    if (!(value is JArray intTriple) || intTriple.Count != 3)
                    {
                        throw TypeError(where, "[x, y, z] with whole numbers", value);
                    }

                    var vector3Int = new Vector3Int(RequireInt(intTriple[0], where), RequireInt(intTriple[1], where), RequireInt(intTriple[2], where));
                    return () => property.vector3IntValue = vector3Int;

                case SerializedPropertyType.ObjectReference:
                    var asset = ResolveAsset(property, where, value);
                    return () => property.objectReferenceValue = asset;

                default:
                    throw new ArgumentException($"{where} is a {property.propertyType} field, which set_component_property does not support. " +
                        "Supported: int, float, bool, string, enum (name or index), Color (hex), Vector2, Vector3, Vector4, Rect, Vector2Int, Vector3Int, " +
                        "and ObjectReference (asset path under Assets/, or null).");
            }
        }

        static int RequireInt(JToken value, string where)
        {
            if (value.Type != JTokenType.Integer || (long)value < int.MinValue || (long)value > int.MaxValue)
            {
                throw TypeError(where, "whole numbers in the int range", value);
            }

            return (int)value;
        }

        /// <summary>
        /// null empties the field. A string is a project path under Assets/; it is loaded and must hold an asset
        /// of the field's type (for example Sprite). Nothing changes until the whole value is accepted.
        /// </summary>
        static Object ResolveAsset(SerializedProperty property, string where, JToken value)
        {
            if (value.Type == JTokenType.Null)
            {
                return null;
            }

            if (value.Type != JTokenType.String)
            {
                throw TypeError(where, "an asset path under Assets/ (or null to clear it)", value);
            }

            var path = (string)value;
            if (!path.StartsWith("Assets/", StringComparison.Ordinal))
            {
                throw new ArgumentException($"{where}: '{path}' must be a project path under Assets/, such as 'Assets/UI/button.png'.");
            }

            var expected = ExpectedAssetType(property);
            var assets = AssetDatabase.LoadAllAssetsAtPath(path);
            if (assets.Length == 0 || assets.All(a => a == null))
            {
                throw new ArgumentException($"No asset at '{path}'. Import it first (import_sprite or import_font) or check the path.");
            }

            var match = assets.FirstOrDefault(a => a != null && IsOfType(a, expected));
            if (match == null)
            {
                var found = string.Join(", ", assets.Where(a => a != null).Select(a => a.GetType().Name).Distinct());
                throw new ArgumentException($"{where} expects a {expected} asset, but '{path}' holds {found}.");
            }

            return match;
        }

        /// <summary>The field type from the serialized type name, for example "PPtr&lt;$Sprite&gt;" gives "Sprite"; "Object" accepts any asset.</summary>
        static string ExpectedAssetType(SerializedProperty property)
        {
            var type = property.type;
            var open = type.IndexOf('<');
            var close = type.LastIndexOf('>');
            if (open < 0 || close <= open)
            {
                return "Object";
            }

            return type.Substring(open + 1, close - open - 1).TrimStart('$');
        }

        static bool IsOfType(Object asset, string typeName)
        {
            if (typeName == "Object")
            {
                return true;
            }

            for (var type = asset.GetType(); type != null; type = type.BaseType)
            {
                if (type.Name == typeName)
                {
                    return true;
                }
            }

            return false;
        }

        static double RequireNumber(JToken value, string where, string expected)
        {
            if (value.Type != JTokenType.Integer && value.Type != JTokenType.Float)
            {
                throw TypeError(where, expected, value);
            }

            return (double)value;
        }

        static int EnumIndex(SerializedProperty property, string where, JToken value)
        {
            var names = property.enumNames;
            if (value.Type == JTokenType.Integer)
            {
                var index = (int)value;
                if (index < 0 || index >= names.Length)
                {
                    throw new ArgumentException($"{where} index {index} is out of range. Valid names: {string.Join(", ", names)}.");
                }

                return index;
            }

            if (value.Type == JTokenType.String)
            {
                var name = (string)value;
                var found = Array.FindIndex(names, n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
                if (found >= 0)
                {
                    return found;
                }

                throw new ArgumentException($"'{name}' is not a value of {where}. Valid names: {string.Join(", ", names)}.");
            }

            throw TypeError(where, "an enum name or index", value);
        }

        static ArgumentException TypeError(string where, string expected, JToken value)
        {
            return new ArgumentException($"{where} expects {expected}, got {value}.");
        }
    }
}
