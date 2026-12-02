using System;
using UnityEditor;
using UnityEngine;

namespace MarcAguera.UnityUiAgent
{
    /// <summary>
    /// The rounded-rectangle sprite used by corner_radius. It is one committed PNG in the package
    /// (Editor/Assets/RoundedRect.png), imported as a 9-slice sprite with a 64 px border. A panel
    /// with cornerRadius r uses it with pixelsPerUnitMultiplier = 64 / r, which makes the corners
    /// r pixels at any size. Nothing is generated or written to the user's Assets at command time.
    /// </summary>
    static class RoundedSprite
    {
        public const int BaseRadius = 64;
        public const string AssetPath = "Packages/com.marcaguera.unity-ui-agent/Editor/Assets/RoundedRect.png";

        public static Sprite Load()
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(AssetPath);
            if (sprite == null)
            {
                throw new ArgumentException($"The package's rounded sprite is missing at '{AssetPath}'. Reinstall com.marcaguera.unity-ui-agent so that file is present, or use cornerRadius 0.");
            }

            return sprite;
        }
    }
}
