using System;
using UnityEngine;

namespace Graffiti.Calibration
{
    public enum CanvasPreset
    {
        Custom,
        /// <summary>24" 16:9 desktop monitor (0.531 x 0.299 m visible area).</summary>
        DesktopMonitor24,
        Screen2m,
        LedWall4m,
        ProjectionWall8m
    }

    /// <summary>Result of intersecting a spray ray with the physical canvas plane.</summary>
    public struct CanvasHit
    {
        public bool valid;
        public bool inside;
        public Vector3 world;
        /// <summary>Physical canvas space (metres, origin centre, +Z into the screen).</summary>
        public Vector3 canvasSpace;
        /// <summary>Canvas coordinates (metres from the bottom-left corner).</summary>
        public Vector2 canvasMetres;
        public Vector2 uv;
        public float distance;
        public float incidenceDegrees;
        public string reason;
    }

    /// <summary>
    /// The physical painting surface (LED wall, projection screen, wall, monitor) and its virtual counterpart.
    ///
    /// Coordinate systems (all metres):
    ///   raw tracking space        PSMoveService centimetres, right-handed (+Z towards the user)
    ///   normalized tracking space TrackingSpace local: Unity axes, metres (TrackingSpace.SourceToLocal*)
    ///   Unity world space         TrackingSpace.transform maps normalized tracking -> world
    ///   physical canvas space     THIS transform: origin = canvas centre, +X right, +Y up, +Z into the screen
    ///   canvas coordinates        2D metres from the bottom-left corner: (x + W/2, y + H/2)
    ///   paint UV                  canvas coordinates / (W, H)   (the wall mesh UVs follow the same layout)
    ///   display pixels            DisplayConfigurationManager.Mapping (UV -> output pixels)
    ///
    /// The transform must be rigid (scale 1): size comes from widthMeters / heightMeters, never from scaling, so the
    /// physical spray footprint is never stretched when the aspect ratio changes.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-400)]
    public class PhysicalCanvasDefinition : MonoBehaviour
    {
        [Header("Physical size")]
        public CanvasPreset preset = CanvasPreset.ProjectionWall8m;
        [Range(0.05f, 50f)] public float widthMeters = 8f;
        [Range(0.05f, 50f)] public float heightMeters = 4.5f;
        [Tooltip("Pixels covering the canvas on the output display (used for pixel error and display mapping).")]
        public Vector2Int displayResolution = new Vector2Int(1920, 1080);
        [Tooltip("No paint beyond this nozzle distance (m). Also bounds the physical spray model's max distance.")]
        [Range(0.2f, 10f)] public float maxEffectiveSprayDistance = 1.5f;

        [Header("Virtual surface")]
        [Tooltip("Paintable surface that represents the canvas (child). Its mesh is resized to the physical size.")]
        public PaintableSurface surface;
        [Tooltip("Optional decorative frame resized with the canvas.")]
        public Transform frame;
        public float frameBorder = 0.12f;
        public float frameDepth = 0.16f;
        [Tooltip("Reject spray hits outside the calibrated canvas rectangle.")]
        public bool enforceBounds = true;

        Mesh runtimeMesh;
        Vector2[] meshUv;
        public event Action Changed;
        public int Revision { get; private set; }

        public float AspectRatio => widthMeters / Mathf.Max(heightMeters, 1e-6f);
        public Vector3 Center => transform.position;
        public Quaternion Orientation => transform.rotation;
        /// <summary>Normal of the visible face (towards the viewer, -Z of the canvas).</summary>
        public Vector3 SurfaceNormal => -transform.forward;
        public CanvasPose WorldPose => new CanvasPose(transform.position, transform.rotation);

        public Vector3 BottomLeft => UvToWorld(new Vector2(0, 0));
        public Vector3 BottomRight => UvToWorld(new Vector2(1, 0));
        public Vector3 TopLeft => UvToWorld(new Vector2(0, 1));
        public Vector3 TopRight => UvToWorld(new Vector2(1, 1));

        public static void PresetSize(CanvasPreset p, out float w, out float h, out Vector2Int px)
        {
            switch (p)
            {
                case CanvasPreset.DesktopMonitor24: w = 0.5313f; h = 0.2989f; px = new Vector2Int(1920, 1080); break;
                case CanvasPreset.Screen2m: w = 2f; h = 1.125f; px = new Vector2Int(1920, 1080); break;
                case CanvasPreset.LedWall4m: w = 4f; h = 2.25f; px = new Vector2Int(3840, 2160); break;
                case CanvasPreset.ProjectionWall8m: w = 8f; h = 4.5f; px = new Vector2Int(1920, 1080); break;
                default: w = 2f; h = 1.5f; px = new Vector2Int(1600, 1200); break;
            }
        }

        public static string PresetLabel(CanvasPreset p)
        {
            switch (p)
            {
                case CanvasPreset.DesktopMonitor24: return "Desktop 24\"";
                case CanvasPreset.Screen2m: return "2 × 1.125 m";
                case CanvasPreset.LedWall4m: return "4 × 2.25 m LED";
                case CanvasPreset.ProjectionWall8m: return "8 × 4.5 m wall";
                default: return "Custom";
            }
        }

        // -------------------------------------------------------------------------------------------------
        // Conversions
        // -------------------------------------------------------------------------------------------------

        public Vector3 UvToCanvasSpace(Vector2 uv, float z = 0f) => new Vector3((uv.x - 0.5f) * widthMeters, (uv.y - 0.5f) * heightMeters, z);
        public Vector2 CanvasSpaceToUv(Vector3 c) => new Vector2(c.x / widthMeters + 0.5f, c.y / heightMeters + 0.5f);
        public Vector2 UvToMetres(Vector2 uv) => new Vector2(uv.x * widthMeters, uv.y * heightMeters);
        public Vector2 MetresToUv(Vector2 m) => new Vector2(m.x / widthMeters, m.y / heightMeters);
        public Vector3 CanvasSpaceToWorld(Vector3 c) => transform.position + transform.rotation * c;
        public Vector3 WorldToCanvasSpace(Vector3 w) => Quaternion.Inverse(transform.rotation) * (w - transform.position);
        public Vector3 UvToWorld(Vector2 uv, float frontOffset = 0f) => CanvasSpaceToWorld(UvToCanvasSpace(uv, -frontOffset));
        public static bool UvInside(Vector2 uv) => uv.x >= 0f && uv.x <= 1f && uv.y >= 0f && uv.y <= 1f;

        /// <summary>
        /// Mathematical ray / canvas-plane intersection in world space. Invalid when the ray starts behind the visible
        /// face, points away from it (nothing is painted behind the controller), or is parallel to it.
        /// </summary>
        public bool IntersectRay(Vector3 origin, Vector3 direction, out CanvasHit hit)
        {
            hit = default;
            if (!CalibrationMath.IsFinite(origin) || !CalibrationMath.IsFinite(direction) || direction.sqrMagnitude < 1e-12f)
            {
                hit.reason = "invalid ray";
                return false;
            }
            Vector3 o = WorldToCanvasSpace(origin);
            Vector3 d = Quaternion.Inverse(transform.rotation) * direction.normalized;
            if (o.z >= 0f)
            {
                hit.reason = "nozzle behind the canvas surface";
                return false;
            }
            if (d.z <= 1e-6f)
            {
                hit.reason = "pointing away from the canvas";
                return false;
            }
            float s = -o.z / d.z;
            Vector3 c = o + d * s;
            c.z = 0f;
            hit.valid = true;
            hit.canvasSpace = c;
            hit.world = CanvasSpaceToWorld(c);
            hit.uv = CanvasSpaceToUv(c);
            hit.canvasMetres = UvToMetres(hit.uv);
            hit.distance = s;
            hit.incidenceDegrees = Mathf.Acos(Mathf.Clamp(d.z, -1f, 1f)) * Mathf.Rad2Deg;
            hit.inside = UvInside(hit.uv);
            hit.reason = hit.inside ? "" : "outside the calibrated canvas";
            return true;
        }

        // -------------------------------------------------------------------------------------------------
        // Size changes
        // -------------------------------------------------------------------------------------------------

        public void ApplyPreset(CanvasPreset p)
        {
            preset = p;
            if (p == CanvasPreset.Custom) return;
            PresetSize(p, out float w, out float h, out var px);
            SetDimensions(w, h, px);
        }

        /// <summary>
        /// Changes the physical size. The surface mesh is rebuilt in place (same vertices / UVs / topology), so the
        /// existing artwork is preserved in canvas UV space; the paint engine re-bakes its position maps so the spray
        /// footprint stays physically correct.
        /// </summary>
        public bool SetDimensions(float width, float height, Vector2Int pixels)
        {
            if (!CanvasCalibrationSolver.DimensionsValid(width, height, out string why))
            {
                Debug.LogWarning("[Calibration] " + why);
                return false;
            }
            widthMeters = width;
            heightMeters = height;
            displayResolution = new Vector2Int(Mathf.Clamp(pixels.x, 16, 16384), Mathf.Clamp(pixels.y, 16, 16384));
            ApplyGeometry();
            return true;
        }

        void Awake()
        {
            ApplyGeometry();
        }

        void OnValidate()
        {
            widthMeters = Mathf.Clamp(widthMeters, 0.05f, 50f);
            heightMeters = Mathf.Clamp(heightMeters, 0.05f, 50f);
            displayResolution = new Vector2Int(Mathf.Clamp(displayResolution.x, 16, 16384), Mathf.Clamp(displayResolution.y, 16, 16384));
        }

        public void ApplyGeometry()
        {
            transform.localScale = Vector3.one; // rigid: size lives in the mesh, never in the transform
            if (surface != null)
            {
                var mf = surface.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    if (Application.isPlaying)
                    {
                        if (runtimeMesh == null || mf.sharedMesh != runtimeMesh)
                        {
                            runtimeMesh = Instantiate(mf.sharedMesh);
                            runtimeMesh.name = mf.sharedMesh.name + " (canvas)";
                            mf.sharedMesh = runtimeMesh;
                            meshUv = runtimeMesh.uv;
                        }
                        var v = runtimeMesh.vertices;
                        for (int i = 0; i < v.Length && i < meshUv.Length; i++)
                            v[i] = new Vector3((meshUv[i].x - 0.5f) * widthMeters, meshUv[i].y * heightMeters, 0f);
                        runtimeMesh.vertices = v;
                        runtimeMesh.RecalculateBounds();
                        runtimeMesh.RecalculateNormals();
                        var mc = surface.GetComponent<MeshCollider>();
                        if (mc != null)
                        {
                            mc.sharedMesh = null;
                            mc.sharedMesh = runtimeMesh;
                        }
                    }
                    surface.transform.localPosition = new Vector3(0f, -0.5f * heightMeters, 0f);
                    surface.transform.localRotation = Quaternion.identity;
                    surface.transform.localScale = Vector3.one;
                }
                var mgr = GraffitiManager.Instance;
                if (Application.isPlaying && mgr != null && mgr.IsReady) mgr.Engine.RebakeGeometry(surface, mgr.brush);
            }
            if (frame != null)
            {
                frame.position = CanvasSpaceToWorld(new Vector3(0f, 0f, 0.5f * frameDepth + 0.01f));
                frame.rotation = transform.rotation;
                frame.localScale = new Vector3(widthMeters + 2f * frameBorder, heightMeters + 2f * frameBorder, frameDepth);
            }
            Revision++;
            Changed?.Invoke();
        }

        void OnDestroy()
        {
            if (runtimeMesh != null) Destroy(runtimeMesh);
        }

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.85f, 0.1f);
            Gizmos.DrawLine(BottomLeft, BottomRight);
            Gizmos.DrawLine(BottomRight, TopRight);
            Gizmos.DrawLine(TopRight, TopLeft);
            Gizmos.DrawLine(TopLeft, BottomLeft);
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(Center, Center + SurfaceNormal * 0.3f);
        }
    }
}
