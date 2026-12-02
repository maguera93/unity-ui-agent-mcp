using UnityEngine;

namespace MarcAguera.UnityUiAgent.Tests
{
    /// <summary>A component with one serialized field per type set_component_property supports, for its tests.</summary>
    public class PropertyTestHolder : MonoBehaviour
    {
        public int count;
        public float amount;
        public bool flag;
        public string label;
        public Color tint;
        public Vector2 pair;
        public Vector3 triple;
        public Vector4 quad;
        public Rect box;
        public Vector2Int intPair;
        public Vector3Int intTriple;
        public Sprite sprite;
        public AnimationCurve curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
    }
}
