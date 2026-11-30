using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// Small helpers to read command parameters and to convert Unity types to JSON.
    /// Vectors are accepted as [x, y] or {"x": .., "y": ..}; colours as "#RRGGBB" or "#RRGGBBAA".
    /// </summary>
    static class JsonParams
    {
        public static bool Has(JObject p, string key)
        {
            return p.TryGetValue(key, out var token) && token.Type != JTokenType.Null;
        }

        public static string String(JObject p, string key, string fallback = null)
        {
            return Has(p, key) ? (string)p[key] : fallback;
        }

        public static int Int(JObject p, string key, int fallback)
        {
            return Has(p, key) ? (int)p[key] : fallback;
        }

        public static float Float(JObject p, string key, float fallback)
        {
            return Has(p, key) ? (float)p[key] : fallback;
        }

        public static bool Bool(JObject p, string key, bool fallback)
        {
            return Has(p, key) ? (bool)p[key] : fallback;
        }

        public static Vector2 Vector2(JToken token)
        {
            if (token is JArray array && array.Count >= 2)
            {
                return new Vector2((float)array[0], (float)array[1]);
            }

            if (token is JObject obj && obj["x"] != null && obj["y"] != null)
            {
                return new Vector2((float)obj["x"], (float)obj["y"]);
            }

            throw new ArgumentException($"Expected a 2D vector as [x, y] or {{\"x\": .., \"y\": ..}}, got: {token}");
        }

        public static Color Color(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                throw new ArgumentException("Colour is empty.");
            }

            var html = value.StartsWith("#") ? value : "#" + value;
            if (!ColorUtility.TryParseHtmlString(html, out var color))
            {
                throw new ArgumentException($"Invalid colour '{value}'. Use #RRGGBB or #RRGGBBAA.");
            }

            return color;
        }

        public static JArray ToJson(Vector2 v)
        {
            return new JArray(Round(v.x), Round(v.y));
        }

        public static string ToHex(Color c)
        {
            return "#" + ColorUtility.ToHtmlStringRGBA(c);
        }

        static double Round(float value)
        {
            return Math.Round(value, 2, MidpointRounding.AwayFromZero);
        }
    }
}
