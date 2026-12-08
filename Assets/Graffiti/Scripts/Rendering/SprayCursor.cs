using UnityEngine;

namespace Graffiti
{
    /// <summary>World-space ring at the aim point showing the current spray radius and colour.</summary>
    public class SprayCursor : MonoBehaviour
    {
        public Material cursorMaterial;
        public float surfaceOffset = 0.004f;

        static readonly int ColorId = Shader.PropertyToID("_Color");
        MeshRenderer meshRenderer;
        MaterialPropertyBlock block;

        void Awake()
        {
            var mf = GetComponent<MeshFilter>();
            if (mf == null) mf = gameObject.AddComponent<MeshFilter>();
            if (mf.sharedMesh == null) mf.sharedMesh = BuildQuad();
            meshRenderer = GetComponent<MeshRenderer>();
            if (meshRenderer == null) meshRenderer = gameObject.AddComponent<MeshRenderer>();
            if (cursorMaterial != null) meshRenderer.sharedMaterial = cursorMaterial;
            meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            block = new MaterialPropertyBlock();
            meshRenderer.enabled = false;
        }

        static Mesh BuildQuad()
        {
            var m = new Mesh { name = "SprayCursorQuad", hideFlags = HideFlags.DontSave };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(-0.5f, 0.5f, 0), new Vector3(0.5f, 0.5f, 0) };
            m.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            m.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            m.RecalculateBounds();
            return m;
        }

        public void Show(bool visible, Vector3 point, Vector3 normal, float radius, Color color)
        {
            if (meshRenderer == null) return;
            meshRenderer.enabled = visible;
            if (!visible) return;
            transform.SetPositionAndRotation(point + normal * surfaceOffset, Quaternion.LookRotation(-normal));
            transform.localScale = Vector3.one * radius * 2f;
            color.a = 0.9f;
            block.SetColor(ColorId, color);
            meshRenderer.SetPropertyBlock(block);
        }
    }
}
