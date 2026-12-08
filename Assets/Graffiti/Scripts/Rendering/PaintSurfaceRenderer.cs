using UnityEngine;
using UnityEngine.Rendering;

namespace Graffiti
{
    /// <summary>
    /// Draws a surface's paint buffers on top of its original material using a hidden child renderer
    /// that shares the mesh. Works with any number of sub-meshes and leaves the original materials untouched.
    /// </summary>
    public sealed class PaintSurfaceRenderer : System.IDisposable
    {
        static readonly int PaintTexId = Shader.PropertyToID("_PaintTex");
        static readonly int StateTexId = Shader.PropertyToID("_StateTex");
        static readonly int TexelSizeId = Shader.PropertyToID("_PaintTexelSize");
        static readonly int UVChannelId = Shader.PropertyToID("_UVChannel");

        readonly GameObject go;
        readonly MeshRenderer renderer;
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

        public PaintSurfaceRenderer(PaintableSurface surface, Material overlayMaterial)
        {
            go = new GameObject("~PaintOverlay") { hideFlags = HideFlags.DontSave | HideFlags.NotEditable };
            go.layer = surface.gameObject.layer;
            go.transform.SetParent(surface.transform, false);

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = surface.MeshFilter.sharedMesh;

            renderer = go.AddComponent<MeshRenderer>();
            int subMeshes = Mathf.Max(1, mf.sharedMesh.subMeshCount);
            var mats = new Material[subMeshes];
            for (int i = 0; i < subMeshes; i++) mats[i] = overlayMaterial;
            renderer.sharedMaterials = mats;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            renderer.allowOcclusionWhenDynamic = false;
        }

        public void Update(PaintBufferSet buffers, int uvChannel)
        {
            if (renderer == null || buffers == null) return;
            renderer.GetPropertyBlock(block);
            block.SetTexture(PaintTexId, buffers.Paint);
            block.SetTexture(StateTexId, buffers.State);
            block.SetVector(TexelSizeId, new Vector4(1f / buffers.resolution, buffers.resolution, 0, 0));
            block.SetFloat(UVChannelId, uvChannel);
            renderer.SetPropertyBlock(block);
        }

        public void Dispose()
        {
            if (go != null) Object.Destroy(go);
        }
    }
}
