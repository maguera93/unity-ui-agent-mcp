using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// set_component_property: sets one serialized field of a component on an object, through SerializedObject,
    /// inside a single Undo step. The value is checked against the field type before anything changes.
    /// Parameters: path, component (type name such as "Image"), property (Unity serialized name such as "m_Color"),
    /// value (JSON). Supported types: int, bool, float, string, enum (name or index), Color (hex string),
    /// Vector2 ([x, y]) and Vector3 ([x, y, z]).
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

                default:
                    throw new ArgumentException($"{where} is a {property.propertyType} field, which set_component_property does not support yet. Use update_ui_element for the properties it covers.");
            }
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
