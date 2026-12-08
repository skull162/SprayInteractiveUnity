using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Graffiti.Tracking;

namespace Graffiti.Calibration
{
    /// <summary>
    /// Calibration markers drawn as scene geometry just in front of the canvas (never written into the paint
    /// texture): outer ring, high-contrast crosshair, number label, capture progress arc, stability readout and a
    /// success pulse. Red = pending (default, configurable), pulsing + progress = active, green = captured,
    /// orange = rejected outlier. Hidden whenever the wizard is not running (unless the preview grid is enabled).
    /// Optional 3D diagnostics: captured points / rays, validation error vectors and the solved canvas outline.
    /// </summary>
    [DefaultExecutionOrder(50)]
    public class CalibrationTargetRenderer : MonoBehaviour
    {
        public CalibrationWizard wizard;
        public CalibrationManager calibration;
        public GraffitiManager manager;
        public Material lineMaterial;

        [Header("Look")]
        public Color targetColor = new Color(1f, 0.1f, 0.15f, 1f);
        public Color capturedColor = new Color(0.15f, 1f, 0.35f, 1f);
        public Color rejectedColor = new Color(1f, 0.55f, 0.05f, 1f);
        public Color progressColor = Color.white;
        [Tooltip("Marker radius as a fraction of the smaller canvas side (clamped to 1.2 .. 20 cm).")]
        [Range(0.01f, 0.1f)] public float relativeSize = 0.035f;
        [Tooltip("Markers float this far in front of the surface (m).")]
        public float frontOffset = 0.004f;

        [Header("Visibility")]
        [Tooltip("Operator 'show calibration grid': preview all calibration and validation targets.")]
        public bool showPreviewGrid;
        [Tooltip("Diagnostics scene: captured points, rays, validation errors, solved canvas outline.")]
        public bool show3DDiagnostics;

        class Marker
        {
            public GameObject root;
            public LineRenderer ring, h, v, arc;
            public Text label;
        }

        readonly List<Marker> markers = new List<Marker>();
        readonly List<LineRenderer> diagLines = new List<LineRenderer>();
        int diagUsed;
        Canvas labelCanvas;
        Transform markerRoot;
        Font font;
        static readonly Vector3[] circle = BuildCircle(48);

        static Vector3[] BuildCircle(int n)
        {
            var c = new Vector3[n + 1];
            for (int i = 0; i <= n; i++)
            {
                float a = i * Mathf.PI * 2f / n;
                c[i] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            }
            return c;
        }

        void Awake()
        {
            if (manager == null) manager = GraffitiManager.Instance;
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            markerRoot = new GameObject("Calibration Markers").transform;
            markerRoot.SetParent(transform, false);
            var cgo = new GameObject("Calibration Labels", typeof(RectTransform));
            cgo.transform.SetParent(transform, false);
            labelCanvas = cgo.AddComponent<Canvas>();
            labelCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            labelCanvas.sortingOrder = 400;
        }

        Camera Cam => calibration != null && calibration.display != null && calibration.display.outputCamera != null ? calibration.display.outputCamera : Camera.main;

        LineRenderer Line(Transform parent, string name, float width, int count, bool loop)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = loop;
            lr.positionCount = count;
            lr.widthMultiplier = width;
            lr.numCapVertices = 2;
            lr.sharedMaterial = lineMaterial;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        Marker GetMarker(int i)
        {
            while (markers.Count <= i)
            {
                var m = new Marker { root = new GameObject("Target " + (markers.Count + 1)) };
                m.root.transform.SetParent(markerRoot, false);
                m.ring = Line(m.root.transform, "Ring", 0.08f, circle.Length, false);
                m.ring.SetPositions(circle);
                m.h = Line(m.root.transform, "CrossH", 0.05f, 2, false);
                m.h.SetPosition(0, new Vector3(-1.45f, 0, 0));
                m.h.SetPosition(1, new Vector3(1.45f, 0, 0));
                m.v = Line(m.root.transform, "CrossV", 0.05f, 2, false);
                m.v.SetPosition(0, new Vector3(0, -1.45f, 0));
                m.v.SetPosition(1, new Vector3(0, 1.45f, 0));
                m.arc = Line(m.root.transform, "Progress", 0.12f, 2, false);
                var lgo = new GameObject("Label " + (markers.Count + 1), typeof(RectTransform), typeof(Text), typeof(Outline));
                lgo.transform.SetParent(labelCanvas.transform, false);
                m.label = lgo.GetComponent<Text>();
                m.label.font = font;
                m.label.fontSize = 18;
                m.label.fontStyle = FontStyle.Bold;
                m.label.alignment = TextAnchor.UpperCenter;
                m.label.horizontalOverflow = HorizontalWrapMode.Overflow;
                m.label.verticalOverflow = VerticalWrapMode.Overflow;
                m.label.raycastTarget = false;
                lgo.GetComponent<Outline>().effectColor = new Color(0, 0, 0, 0.9f);
                var rt = lgo.GetComponent<RectTransform>();
                rt.anchorMin = rt.anchorMax = Vector2.zero;
                rt.pivot = new Vector2(0.5f, 1f);
                rt.sizeDelta = new Vector2(220, 60);
                markers.Add(m);
            }
            return markers[i];
        }

        void SetColor(LineRenderer lr, Color c)
        {
            lr.startColor = c;
            lr.endColor = c;
        }

        void LateUpdate()
        {
            var canvas = calibration != null ? calibration.canvas : null;
            bool wizardTargets = wizard != null && wizard.Active && wizard.TargetList != null;
            bool uiVisible = manager == null || manager.UIVisible;
            bool preview = showPreviewGrid && uiVisible && !wizardTargets;
            int used = 0;

            if (canvas != null && (wizardTargets || preview))
            {
                float minSide = Mathf.Min(canvas.widthMeters, canvas.heightMeters);
                float R = Mathf.Clamp(relativeSize * minSide, 0.012f, 0.2f);
                var cam = Cam;
                float scale = labelCanvas.scaleFactor > 0 ? 1f / labelCanvas.scaleFactor : 1f;
                if (wizardTargets)
                {
                    var list = wizard.TargetList;
                    for (int i = 0; i < list.Count; i++)
                        DrawTarget(used++, canvas, list[i], R, wizard.StatusOf(i), i, list.Count, cam, scale, wizard.ShowingValidationTargets);
                }
                else
                {
                    for (int i = 0; i < calibration.calibrationTargets.Count; i++)
                        DrawTarget(used++, canvas, calibration.calibrationTargets[i], R, TargetStatus.Pending, i, calibration.calibrationTargets.Count, cam, scale, false);
                    for (int i = 0; i < calibration.validationTargets.Count; i++)
                        DrawTarget(used++, canvas, calibration.validationTargets[i], R * 0.7f, TargetStatus.Pending, i, calibration.validationTargets.Count, cam, scale, true);
                }
            }
            for (int i = used; i < markers.Count; i++)
            {
                if (markers[i].root.activeSelf) markers[i].root.SetActive(false);
                if (markers[i].label.gameObject.activeSelf) markers[i].label.gameObject.SetActive(false);
            }

            diagUsed = 0;
            if (show3DDiagnostics && uiVisible && canvas != null) DrawDiagnostics(canvas);
            for (int i = diagUsed; i < diagLines.Count; i++)
                if (diagLines[i].gameObject.activeSelf) diagLines[i].gameObject.SetActive(false);
        }

        void DrawTarget(int slot, PhysicalCanvasDefinition canvas, Vector2 uv, float R, TargetStatus status, int index, int count, Camera cam, float labelScale, bool validation)
        {
            var m = GetMarker(slot);
            if (!m.root.activeSelf) m.root.SetActive(true);
            bool active = status == TargetStatus.Active;
            float t = Time.unscaledTime;
            float size = R;
            Color c = status == TargetStatus.Captured ? capturedColor : status == TargetStatus.Rejected ? rejectedColor : targetColor;
            if (active) size *= 1.15f + 0.12f * Mathf.Sin(t * 6f);
            else if (status != TargetStatus.Pending) size *= 0.85f;
            else if (wizard != null && wizard.Active) size *= 0.8f;
            // Success pulse
            if (wizard != null && wizard.LastCapturedIndex == index && t - wizard.LastCaptureTime < 0.5f && !validation == !wizard.ShowingValidationTargets)
            {
                float k = (t - wizard.LastCaptureTime) / 0.5f;
                size *= 1f + 0.9f * (1f - k);
                c = Color.Lerp(Color.white, capturedColor, k);
            }
            var tr = m.root.transform;
            tr.SetPositionAndRotation(canvas.UvToWorld(uv, frontOffset), canvas.Orientation);
            tr.localScale = Vector3.one * size;
            // LineRenderer widths are not affected by the transform scale.
            m.ring.widthMultiplier = 0.08f * size;
            m.h.widthMultiplier = 0.05f * size;
            m.v.widthMultiplier = 0.05f * size;
            m.arc.widthMultiplier = 0.13f * size;
            SetColor(m.ring, c);
            SetColor(m.h, active ? Color.white : c);
            SetColor(m.v, active ? Color.white : c);

            // Capture progress arc
            float progress = active && wizard != null && wizard.Capture.State == CaptureState.Collecting ? wizard.Capture.Progress : 0f;
            if (progress > 0.001f)
            {
                int n = Mathf.Max(2, Mathf.CeilToInt(64 * progress) + 1);
                m.arc.positionCount = n;
                for (int k = 0; k < n; k++)
                {
                    float a = Mathf.PI * 0.5f - progress * Mathf.PI * 2f * k / (n - 1);
                    m.arc.SetPosition(k, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * 1.3f);
                }
                SetColor(m.arc, Color.Lerp(new Color(1f, 0.85f, 0.1f), capturedColor, wizard.Capture.Stability));
                m.arc.enabled = true;
            }
            else m.arc.enabled = false;

            // Label
            if (cam != null)
            {
                Vector3 sp = cam.WorldToScreenPoint(canvas.UvToWorld(uv) - canvas.SurfaceNormal * 0f);
                bool show = sp.z > 0f;
                if (m.label.gameObject.activeSelf != show) m.label.gameObject.SetActive(show);
                if (show)
                {
                    Vector3 edge = cam.WorldToScreenPoint(canvas.UvToWorld(uv) + canvas.transform.up * size * 1.5f);
                    float pxR = Mathf.Abs(edge.y - sp.y);
                    m.label.rectTransform.anchoredPosition = new Vector2(sp.x, sp.y - pxR) * labelScale;
                    string id = validation ? "V" + (index + 1) : (index + 1).ToString();
                    if (active && wizard != null)
                    {
                        string name = CalibrationManager.TargetName(wizard.TargetList, index, validation);
                        string line2 = wizard.Capture.State == CaptureState.Collecting
                            ? $"hold still  {wizard.Capture.Progress * 100f:F0}%  stability {wizard.Capture.Stability * 100f:F0}%"
                            : "pull trigger to capture";
                        m.label.text = $"{id}  ·  {index + 1}/{count}  {name}\n<size=13>{line2}</size>";
                    }
                    else m.label.text = id;
                    m.label.color = c;
                    m.label.supportRichText = true;
                }
            }
        }

        LineRenderer DiagLine(Color c, float width)
        {
            if (diagUsed >= diagLines.Count)
            {
                var lr = Line(markerRoot, "Diag", width, 2, false);
                lr.useWorldSpace = true;
                diagLines.Add(lr);
            }
            var l = diagLines[diagUsed++];
            if (!l.gameObject.activeSelf) l.gameObject.SetActive(true);
            l.widthMultiplier = width;
            l.positionCount = 2;
            SetColor(l, c);
            return l;
        }

        void Seg(Vector3 a, Vector3 b, Color c, float w)
        {
            var l = DiagLine(c, w);
            l.SetPosition(0, a);
            l.SetPosition(1, b);
        }

        void Cross(Vector3 p, float s, Color c)
        {
            Seg(p - Vector3.right * s, p + Vector3.right * s, c, s * 0.25f);
            Seg(p - Vector3.up * s, p + Vector3.up * s, c, s * 0.25f);
            Seg(p - Vector3.forward * s, p + Vector3.forward * s, c, s * 0.25f);
        }

        void DrawDiagnostics(PhysicalCanvasDefinition canvas)
        {
            var ts = calibration.trackingSpace;
            if (ts == null) return;
            var obs = wizard != null && wizard.Active ? wizard.observations : calibration.LastObservations;
            var val = wizard != null && wizard.Active ? wizard.validationObservations : calibration.LastValidationObservations;

            // Captured calibration points / rays
            foreach (var o in obs)
            {
                Vector3 p = ts.LocalToWorldPoint(o.position);
                Color c = o.rejectedAsOutlier ? rejectedColor : new Color(0.3f, 0.8f, 1f);
                if (o.Kind == ObservationKind.Ray)
                {
                    Vector3 d = ts.transform.rotation * o.direction;
                    float len = canvas.IntersectRay(p, d, out var h) ? h.distance : 2f;
                    Seg(p, p + d * len, c, 0.004f);
                }
                else
                {
                    Cross(p, 0.025f, c);
                    // residual: measured point -> expected target point
                    Seg(p, canvas.UvToWorld(o.targetUv, calibration.SolverSettings.probeStandoff), new Color(1f, 0f, 1f), 0.003f);
                }
            }
            // Validation: expected target -> actual spray intersection (error vector) and the ray itself
            foreach (var o in val)
            {
                Vector3 p = ts.LocalToWorldPoint(o.position);
                Vector3 d = ts.transform.rotation * o.direction;
                if (canvas.IntersectRay(p, d, out var h))
                {
                    Seg(p, h.world, new Color(1f, 1f, 1f, 0.35f), 0.002f);
                    Vector3 exp = canvas.UvToWorld(o.targetUv, frontOffset * 2f);
                    Vector3 act = h.world + canvas.SurfaceNormal * frontOffset * 2f;
                    Seg(exp, act, new Color(1f, 0f, 1f), 0.006f);
                    Cross(act, 0.015f, new Color(1f, 0f, 1f));
                }
            }
            // Solved canvas (pending or applied) outline in world, via the current tracking origin.
            var res = wizard != null && wizard.Active ? wizard.Result : calibration.LastResult;
            if (res != null && res.success)
            {
                var pose = res.canvasInTracking;
                Vector3 C(float u, float v) => ts.LocalToWorldPoint(pose.CanvasToFrame(CanvasCalibrationSolver.ModelPoint(new Vector2(u, v), canvas.widthMeters, canvas.heightMeters)));
                Color oc = new Color(0.3f, 1f, 0.9f);
                Seg(C(0, 0), C(1, 0), oc, 0.008f);
                Seg(C(1, 0), C(1, 1), oc, 0.008f);
                Seg(C(1, 1), C(0, 1), oc, 0.008f);
                Seg(C(0, 1), C(0, 0), oc, 0.008f);
                Vector3 c0 = C(0.5f, 0.5f);
                Seg(c0, c0 + ts.transform.rotation * (pose.rotation * Vector3.right) * 0.4f, Color.red, 0.01f);
                Seg(c0, c0 + ts.transform.rotation * (pose.rotation * Vector3.up) * 0.4f, Color.green, 0.01f);
                Seg(c0, c0 + ts.transform.rotation * (pose.FrontNormal) * 0.4f, new Color(0.25f, 0.5f, 1f), 0.01f);
            }
        }
    }
}
