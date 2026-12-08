using System.Collections.Generic;
using UnityEngine;

namespace Graffiti
{
    /// <summary>
    /// Marks a mesh as paintable. Each surface owns independent GPU paint buffers (allocated lazily by
    /// <see cref="GraffitiPaintEngine"/>) and a paint overlay renderer that draws on top of the original
    /// material, so unpainted areas keep their original look.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class PaintableSurface : MonoBehaviour
    {
        static readonly List<PaintableSurface> active = new List<PaintableSurface>();
        static readonly Dictionary<Collider, PaintableSurface> byCollider = new Dictionary<Collider, PaintableSurface>();

        public static IReadOnlyList<PaintableSurface> Active => active;

        [Tooltip("Collider used for spray raycasts (MeshCollider recommended for curved meshes).")]
        public Collider paintCollider;
        [Tooltip("Overlay material using the Graffiti/PaintOverlay shader.")]
        public Material overlayMaterial;
        [Tooltip("UV channel used for painting. Use a non-overlapping layout (UV1 = lightmap UVs on imported models).")]
        [Range(0, 1)] public int uvChannel;
        [Tooltip("0 = use the quality preset resolution.")]
        public int resolutionOverride;
        [Tooltip("Re-bake gravity flow when the object is rotated at runtime.")]
        public bool trackRotation = true;

        public MeshFilter MeshFilter { get; private set; }
        public MeshRenderer MeshRenderer { get; private set; }

        // Engine-owned runtime state.
        internal PaintBufferSet buffers;
        internal PaintSurfaceRenderer overlay;
        internal PaintStamp[] queue = new PaintStamp[256];
        internal int queueCount;
        internal float lastPaintTime = float.NegativeInfinity;
        internal Quaternion bakedRotation;

        public bool HasBuffers => buffers != null;
        public PaintBufferSet Buffers => buffers;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            active.Clear();
            byCollider.Clear();
        }

        public static PaintableSurface FromCollider(Collider c)
        {
            if (c == null) return null;
            if (byCollider.TryGetValue(c, out var s) && s != null) return s;
            return c.GetComponentInParent<PaintableSurface>();
        }

        public float WorldScale
        {
            get
            {
                Vector3 s = transform.lossyScale;
                return (Mathf.Abs(s.x) + Mathf.Abs(s.y) + Mathf.Abs(s.z)) / 3f;
            }
        }

        void Awake()
        {
            MeshFilter = GetComponent<MeshFilter>();
            MeshRenderer = GetComponent<MeshRenderer>();
            if (paintCollider == null) paintCollider = GetComponent<Collider>();
        }

        void OnEnable()
        {
            if (!active.Contains(this)) active.Add(this);
            if (paintCollider != null) byCollider[paintCollider] = this;
        }

        void OnDisable()
        {
            active.Remove(this);
            if (paintCollider != null && byCollider.TryGetValue(paintCollider, out var s) && s == this)
                byCollider.Remove(paintCollider);
            ReleaseRuntime();
        }

        internal void ReleaseRuntime()
        {
            overlay?.Dispose();
            overlay = null;
            buffers?.Dispose();
            buffers = null;
            queueCount = 0;
        }

        internal void Enqueue(in PaintStamp stamp)
        {
            if (queueCount == queue.Length)
                System.Array.Resize(ref queue, queue.Length * 2);
            queue[queueCount++] = stamp;
        }
    }
}
