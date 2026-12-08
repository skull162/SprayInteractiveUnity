using UnityEngine;

namespace Graffiti.Tracking
{
    /// <summary>
    /// Diagnostic representation of the tracked PS Move:
    ///   TrackedController (filtered pose)
    ///     ControllerVisual, ControllerAxes, NozzleTransform (calibrated nozzle) / NozzleDirection, TrackingStatusIndicator
    ///   RawPoseGhost (raw, unfiltered pose; optional)
    /// Hidden in presentation mode (UI hidden) or when "show tracking geometry" is off. Never used as spray origin:
    /// the provider computes the nozzle ray; this object only mirrors it.
    /// </summary>
    public class TrackedController : MonoBehaviour
    {
        public Material lineMaterial;
        public Material bodyMaterial;
        public Material indicatorMaterial;
        public bool showGeometry = true;
        public bool showRawPose = true;
        [Tooltip("Length of the nozzle direction line (metres).")]
        public float directionLength = 0.35f;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        Transform visualRoot;
        Transform nozzleTransform;
        Transform rawGhost;
        Renderer indicator;
        Renderer ghostBody;
        MaterialPropertyBlock block;
        bool built;

        public Transform NozzleTransform => nozzleTransform;

        void Awake()
        {
            Build();
        }

        void Build()
        {
            if (built) return;
            built = true;
            block = new MaterialPropertyBlock();
            visualRoot = new GameObject("ControllerVisual").transform;
            visualRoot.SetParent(transform, false);

            // PS Move proportions: ~20 cm body behind a 4.5 cm bulb; the tracked point is the bulb centre.
            var body = Prim(PrimitiveType.Cylinder, "Body", visualRoot, new Vector3(0f, 0f, -0.11f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.042f, 0.09f, 0.042f), bodyMaterial);
            Prim(PrimitiveType.Sphere, "Bulb", visualRoot, Vector3.zero, Quaternion.identity, Vector3.one * 0.045f, indicatorMaterial);
            Prim(PrimitiveType.Cube, "ButtonFace", visualRoot, new Vector3(0f, 0.022f, -0.08f), Quaternion.identity, new Vector3(0.016f, 0.006f, 0.06f), bodyMaterial);
            indicator = Prim(PrimitiveType.Sphere, "TrackingStatusIndicator", transform, new Vector3(0f, 0.06f, -0.16f), Quaternion.identity, Vector3.one * 0.02f, indicatorMaterial).GetComponent<Renderer>();
            body.name = "Body";

            var axes = new GameObject("ControllerAxes").transform;
            axes.SetParent(transform, false);
            Line(axes, Vector3.zero, Vector3.right * 0.12f, Color.red, 0.004f);
            Line(axes, Vector3.zero, Vector3.up * 0.12f, Color.green, 0.004f);
            Line(axes, Vector3.zero, Vector3.forward * 0.12f, new Color(0.25f, 0.5f, 1f), 0.004f);

            nozzleTransform = new GameObject("NozzleTransform").transform;
            nozzleTransform.SetParent(transform, false);
            Prim(PrimitiveType.Sphere, "NozzleMarker", nozzleTransform, Vector3.zero, Quaternion.identity, Vector3.one * 0.012f, indicatorMaterial);
            var dir = new GameObject("NozzleDirection").transform;
            dir.SetParent(nozzleTransform, false);
            Line(dir, Vector3.zero, Vector3.forward * directionLength, new Color(1f, 0.85f, 0.1f), 0.003f);

            rawGhost = new GameObject("RawPoseGhost").transform;
            rawGhost.SetParent(transform.parent, false);
            ghostBody = Prim(PrimitiveType.Sphere, "RawBulb", rawGhost, Vector3.zero, Quaternion.identity, Vector3.one * 0.03f, indicatorMaterial).GetComponent<Renderer>();
            Line(rawGhost, Vector3.zero, Vector3.forward * 0.15f, new Color(1f, 1f, 1f, 0.5f), 0.002f);
        }

        GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 pos, Quaternion rot, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            if (mat != null) r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        void Line(Transform parent, Vector3 a, Vector3 b, Color c, float width)
        {
            var go = new GameObject("Line");
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.positionCount = 2;
            lr.SetPosition(0, a);
            lr.SetPosition(1, b);
            lr.startWidth = lr.endWidth = width;
            lr.startColor = lr.endColor = c;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (lineMaterial != null) lr.sharedMaterial = lineMaterial;
        }

        public void Apply(PSMove6DoFInputProvider p, bool paintable)
        {
            Build();
            bool uiVisible = p.manager == null || p.manager.UIVisible;
            bool visible = showGeometry && uiVisible;
            bool hasPose = p.HasFilteredPose;

            visualRoot.gameObject.SetActive(visible && hasPose);
            for (int i = 0; i < transform.childCount; i++)
            {
                var c = transform.GetChild(i);
                if (c != visualRoot && c != indicator.transform) c.gameObject.SetActive(visible && hasPose);
            }
            indicator.gameObject.SetActive(visible);
            rawGhost.gameObject.SetActive(visible && showRawPose && p.HasRawPose);

            if (hasPose)
            {
                transform.SetPositionAndRotation(p.FilteredPosition, p.FilteredRotation);
                nozzleTransform.localPosition = p.nozzle.localOffset;
                nozzleTransform.localRotation = p.nozzle.LocalRotation * Quaternion.FromToRotation(Vector3.forward, NozzleCalibration.AxisVector(p.nozzle.forwardAxis));
            }
            if (p.HasRawPose) rawGhost.SetPositionAndRotation(p.RawPosition, p.RawRotation);

            Color c2;
            switch (p.State)
            {
                case SixDoFTrackingState.FullyTracked: c2 = paintable ? new Color(0.2f, 0.95f, 0.45f) : new Color(0.6f, 0.95f, 0.2f); break;
                case SixDoFTrackingState.TrackingLost:
                case SixDoFTrackingState.DataStale: c2 = new Color(1f, 0.2f, 0.2f); break;
                case SixDoFTrackingState.SearchingForTracking:
                case SixDoFTrackingState.PositionTracked:
                case SixDoFTrackingState.OrientationTracked: c2 = new Color(1f, 0.8f, 0.1f); break;
                default: c2 = new Color(0.45f, 0.45f, 0.5f); break;
            }
            indicator.GetPropertyBlock(block);
            block.SetColor(BaseColorId, c2);
            indicator.SetPropertyBlock(block);
            ghostBody.GetPropertyBlock(block);
            block.SetColor(BaseColorId, new Color(1f, 1f, 1f, 0.6f));
            ghostBody.SetPropertyBlock(block);
        }
    }
}
