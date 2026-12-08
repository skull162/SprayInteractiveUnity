using UnityEngine;

namespace Graffiti.Tracking
{
    /// <summary>
    /// Shows the physical spray ray of the 6DoF provider: nozzle -> surface hit, hit marker, surface normal and
    /// the measured distance / incidence. Raycasts on its own (works without the paint engine, e.g. in the
    /// diagnostics scene). Hidden in presentation mode.
    /// </summary>
    public class SprayRayVisualizer : MonoBehaviour
    {
        public PSMove6DoFInputProvider provider;
        public Material lineMaterial;
        public Material markerMaterial;
        public LayerMask raycastLayers = ~(1 << 2 | 1 << 5);
        public float maxDistance = 10f;
        public bool showRay = true;
        [Tooltip("Spray model used for the radius / fade readout (the paint scenes use SprayController's model).")]
        public PhysicalSprayModel sprayModel = new PhysicalSprayModel();
        [Tooltip("Optional: use this controller's model so the readout matches what is painted.")]
        public SprayController sprayController;
        public float referenceBrushSize = 0.09f;

        LineRenderer rayLine, normalLine;
        Transform hitMarker;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        MaterialPropertyBlock block;

        public bool HasHit { get; private set; }
        public RaycastHit Hit { get; private set; }
        public float Distance { get; private set; }
        public float IncidenceDegrees { get; private set; }
        public float Radius { get; private set; }
        public float DepositionScale { get; private set; }
        public float Elongation { get; private set; } = 1f;

        void Awake()
        {
            block = new MaterialPropertyBlock();
            rayLine = MakeLine("SprayRay", new Color(1f, 0.85f, 0.1f, 0.9f), 0.004f);
            normalLine = MakeLine("SurfaceNormal", new Color(0.2f, 0.6f, 1f, 0.9f), 0.004f);
            var m = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            m.name = "SurfaceHit";
            Destroy(m.GetComponent<Collider>());
            m.transform.SetParent(transform, false);
            m.transform.localScale = Vector3.one * 0.025f;
            if (markerMaterial != null) m.GetComponent<Renderer>().sharedMaterial = markerMaterial;
            hitMarker = m.transform;
        }

        LineRenderer MakeLine(string name, Color c, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.useWorldSpace = true;
            lr.startWidth = lr.endWidth = width;
            lr.startColor = lr.endColor = c;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (lineMaterial != null) lr.sharedMaterial = lineMaterial;
            return lr;
        }

        void LateUpdate()
        {
            bool uiVisible = provider == null || provider.manager == null || provider.manager.UIVisible;
            bool valid = provider != null && provider.HasFilteredPose;
            HasHit = false;
            if (valid && Physics.Raycast(provider.NozzlePosition, provider.NozzleDirection, out var hit, maxDistance, raycastLayers, QueryTriggerInteraction.Ignore))
            {
                HasHit = true;
                Hit = hit;
                Distance = hit.distance;
                var model = sprayController != null ? sprayController.physicalSpray : sprayModel;
                float brush = sprayController != null && sprayController.manager != null ? sprayController.manager.brush.brushSize : referenceBrushSize;
                var r = model.Evaluate(hit.distance, provider.NozzleDirection, hit.normal, brush);
                IncidenceDegrees = r.incidenceDegrees;
                Radius = r.radius;
                DepositionScale = r.amountScale;
                Elongation = r.elongation;
            }

            bool show = showRay && uiVisible && valid;
            rayLine.enabled = show;
            normalLine.enabled = show && HasHit;
            hitMarker.gameObject.SetActive(show && HasHit);
            if (!show) return;

            Vector3 end = HasHit ? Hit.point : provider.NozzlePosition + provider.NozzleDirection * maxDistance;
            rayLine.SetPosition(0, provider.NozzlePosition);
            rayLine.SetPosition(1, end);
            Color c = !HasHit ? new Color(1f, 1f, 1f, 0.35f) : DepositionScale > 1e-3f ? new Color(1f, 0.85f, 0.1f, 0.9f) : new Color(1f, 0.3f, 0.2f, 0.9f);
            rayLine.startColor = rayLine.endColor = c;
            if (HasHit)
            {
                normalLine.SetPosition(0, Hit.point);
                normalLine.SetPosition(1, Hit.point + Hit.normal * 0.15f);
                hitMarker.position = Hit.point;
                hitMarker.localScale = Vector3.one * Mathf.Clamp(Radius * 0.5f, 0.01f, 0.1f);
                var rend = hitMarker.GetComponent<Renderer>();
                rend.GetPropertyBlock(block);
                block.SetColor(BaseColorId, c);
                rend.SetPropertyBlock(block);
            }
        }
    }
}
