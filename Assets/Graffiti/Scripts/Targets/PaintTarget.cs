using System.Collections.Generic;
using UnityEngine;

namespace Graffiti.Targets
{
    public enum TargetKind
    {
        Wall,
        Train,
        Plane
    }

    /// <summary>
    /// One paint target (wall, train, plane) and everything that belongs to it on stage.
    ///
    /// Inactive targets are HIDDEN, never disabled: their renderers and colliders are switched off, but their
    /// PaintableSurfaces stay enabled, so each target keeps its own GPU paint buffers (its artwork survives switching
    /// and nothing has to be re-allocated). Hidden colliders cannot receive spray rays.
    /// </summary>
    [DisallowMultipleComponent]
    public class PaintTarget : MonoBehaviour
    {
        public TargetKind kind = TargetKind.Wall;
        public string displayName = "WALL";
        [Tooltip("Additional scene roots shown / hidden with this target (e.g. the existing wall environment).")]
        public GameObject[] members = new GameObject[0];
        [Tooltip("Camera pose used while this target is active (ignored when Use Display Canvas Output is on).")]
        public Transform cameraAnchor;
        [Range(10f, 90f)] public float cameraFieldOfView = 36f;
        [Tooltip("Wall: keep the calibrated display output (V0.4 canvas fit / scene camera as configured).")]
        public bool useDisplayCanvasOutput;

        readonly HashSet<PaintableSurface> surfaces = new HashSet<PaintableSurface>();
        readonly List<Renderer> rendererScratch = new List<Renderer>(64);
        readonly List<Collider> colliderScratch = new List<Collider>(64);
        readonly List<Light> lightScratch = new List<Light>(8);

        public bool Shown { get; private set; } = true;
        public IReadOnlyCollection<PaintableSurface> Surfaces => surfaces;

        void Awake()
        {
            RefreshSurfaces();
        }

        public void RefreshSurfaces()
        {
            surfaces.Clear();
            foreach (var root in Roots())
                foreach (var s in root.GetComponentsInChildren<PaintableSurface>(true))
                    surfaces.Add(s);
        }

        public bool Owns(PaintableSurface s) => s != null && surfaces.Contains(s);

        IEnumerable<GameObject> Roots()
        {
            yield return gameObject;
            foreach (var m in members)
                if (m != null) yield return m;
        }

        /// <summary>
        /// Shows or hides the target. Renderers are gathered at call time so the engine's paint overlays (created
        /// lazily as children of each surface) follow too.
        /// </summary>
        public void SetShown(bool on)
        {
            Shown = on;
            foreach (var root in Roots())
            {
                root.GetComponentsInChildren(true, rendererScratch);
                foreach (var r in rendererScratch) r.enabled = on;
                root.GetComponentsInChildren(true, colliderScratch);
                foreach (var c in colliderScratch) c.enabled = on;
                root.GetComponentsInChildren(true, lightScratch);
                foreach (var l in lightScratch) l.enabled = on;
            }
        }

        public static string Label(TargetKind k)
        {
            switch (k)
            {
                case TargetKind.Train: return "TRAIN";
                case TargetKind.Plane: return "PLANE";
                default: return "WALL";
            }
        }
    }
}
