using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Graffiti.Calibration
{
    public enum CanvasOutputMode
    {
        /// <summary>The scene's own (perspective) camera: environment visible, canvas not pixel-mapped.</summary>
        SceneCamera,
        /// <summary>Orthographic camera fitted to the canvas: the canvas fills the configured output rectangle 1:1.</summary>
        CanvasFit
    }

    /// <summary>
    /// Flat-screen mapping between canvas UV and output display pixels (Unity screen convention: origin bottom-left).
    /// The canvas rectangle is fitted into the configured viewport with the canvas aspect ratio preserved, so one
    /// physical metre covers the same number of pixels horizontally and vertically (no stretching).
    /// </summary>
    [Serializable]
    public struct DisplayMapping
    {
        public Vector2Int outputPixels;
        /// <summary>Canvas rectangle on the output, in pixels.</summary>
        public Rect canvasPixelRect;
        public float pixelsPerMetreX;
        public float pixelsPerMetreY;

        public static DisplayMapping Compute(Vector2Int output, Rect viewportNormalized, float canvasWidth, float canvasHeight, bool preserveAspect)
        {
            var m = new DisplayMapping { outputPixels = output };
            var avail = new Rect(viewportNormalized.x * output.x, viewportNormalized.y * output.y,
                                 viewportNormalized.width * output.x, viewportNormalized.height * output.y);
            Rect r = avail;
            if (preserveAspect && avail.width > 0 && avail.height > 0)
            {
                float canvasAspect = canvasWidth / Mathf.Max(canvasHeight, 1e-6f);
                float availAspect = avail.width / avail.height;
                if (availAspect > canvasAspect)
                {
                    float w = avail.height * canvasAspect;
                    r = new Rect(avail.x + 0.5f * (avail.width - w), avail.y, w, avail.height);   // pillar-box
                }
                else
                {
                    float h = avail.width / canvasAspect;
                    r = new Rect(avail.x, avail.y + 0.5f * (avail.height - h), avail.width, h);   // letter-box
                }
            }
            m.canvasPixelRect = r;
            m.pixelsPerMetreX = r.width / Mathf.Max(canvasWidth, 1e-6f);
            m.pixelsPerMetreY = r.height / Mathf.Max(canvasHeight, 1e-6f);
            return m;
        }

        public Vector2 UvToPixel(Vector2 uv) => new Vector2(canvasPixelRect.x + uv.x * canvasPixelRect.width, canvasPixelRect.y + uv.y * canvasPixelRect.height);
        public Vector2 PixelToUv(Vector2 px) => new Vector2((px.x - canvasPixelRect.x) / Mathf.Max(canvasPixelRect.width, 1e-6f),
                                                            (px.y - canvasPixelRect.y) / Mathf.Max(canvasPixelRect.height, 1e-6f));
        /// <summary>Same pixel in top-left-origin convention (Windows / image tools).</summary>
        public Vector2 UvToPixelTopLeft(Vector2 uv)
        {
            var p = UvToPixel(uv);
            return new Vector2(p.x, outputPixels.y - p.y);
        }

        public Rect NormalizedRect => new Rect(canvasPixelRect.x / Mathf.Max(1, outputPixels.x), canvasPixelRect.y / Mathf.Max(1, outputPixels.y),
                                               canvasPixelRect.width / Mathf.Max(1, outputPixels.x), canvasPixelRect.height / Mathf.Max(1, outputPixels.y));
    }

    /// <summary>
    /// Output display configuration: window mode, resolution, display index (multi-monitor), the output viewport
    /// rectangle (adjustable with the mouse) and the camera fit. Advanced projector warping / edge blending are out of
    /// V0.4 scope: the mapping is a single axis-aligned rectangle.
    /// </summary>
    [DefaultExecutionOrder(-60)]
    public class DisplayConfigurationManager : MonoBehaviour
    {
        public PhysicalCanvasDefinition canvas;
        public Camera outputCamera;
        public SprayController sprayController;
        public GraffitiManager manager;

        [Header("Output")]
        public CanvasOutputMode outputMode = CanvasOutputMode.CanvasFit;
        [Range(0, 7)] public int displayIndex;
        public FullScreenMode fullScreenMode = FullScreenMode.FullScreenWindow;
        public Vector2Int resolution = new Vector2Int(1920, 1080);
        [Tooltip("Apply window mode / resolution / display when the player starts (ignored in the Editor).")]
        public bool applyWindowSettingsOnStart;
        [Tooltip("Normalized output area that shows the canvas (0..1). Adjust with the mouse in display mapping mode.")]
        public Rect viewportRect = new Rect(0, 0, 1, 1);
        [Tooltip("Keep the canvas aspect ratio (letter / pillar box). Never stretch the physical footprint.")]
        public bool preserveAspect = true;
        [Range(0.5f, 50f)] public float cameraDistance = 6f;
        public Color backgroundColor = Color.black;

        [Header("Mouse mapping")]
        public float handleSizePixels = 26f;

        public DisplayMapping Mapping { get; private set; }
        public bool EditingViewport { get; private set; }
        public bool DraggingCorner => dragCorner >= 0;
        public string LastMessage { get; private set; } = "";
        public event Action MappingChanged;

        // Original camera state (restored in SceneCamera mode)
        bool savedCam;
        bool camOrtho;
        float camFov, camOrthoSize, camNear, camFar;
        Rect camRect;
        Vector3 camPos;
        Quaternion camRot;
        Camera background;
        Behaviour[] disabledCameraScripts = new Behaviour[0];

        Vector2Int lastScreen;
        int lastCanvasRevision = -1;
        Canvas handleCanvas;
        RectTransform[] handles;
        RectTransform[] outline;
        int dragCorner = -1;
        bool suspendedByMe;

        public Vector2Int OutputPixels => outputCamera != null && outputCamera.targetDisplay > 0 && outputCamera.targetDisplay < Display.displays.Length && Display.displays[outputCamera.targetDisplay].active
            ? new Vector2Int(Display.displays[outputCamera.targetDisplay].renderingWidth, Display.displays[outputCamera.targetDisplay].renderingHeight)
            : new Vector2Int(Screen.width, Screen.height);

        void Awake()
        {
            if (outputCamera == null) outputCamera = Camera.main;
            if (manager == null) manager = GraffitiManager.Instance;
            SaveCamera();
        }

        void Start()
        {
            if (applyWindowSettingsOnStart && !Application.isEditor) ApplyWindowSettings();
            Apply();
        }

        void OnDisable()
        {
            SetEditingViewport(false);
        }

        void SaveCamera()
        {
            if (outputCamera == null || savedCam) return;
            savedCam = true;
            camOrtho = outputCamera.orthographic;
            camFov = outputCamera.fieldOfView;
            camOrthoSize = outputCamera.orthographicSize;
            camNear = outputCamera.nearClipPlane;
            camFar = outputCamera.farClipPlane;
            camRect = outputCamera.rect;
            camPos = outputCamera.transform.position;
            camRot = outputCamera.transform.rotation;
            originalOrtho = camOrtho;
        }

        /// <summary>Overrides the pose used in SceneCamera mode (multi-target framing). Applied immediately in that mode.</summary>
        public void SetSceneCameraPose(Vector3 position, Quaternion rotation, float fieldOfView)
        {
            SaveCamera();
            if (!hasOriginalPose)
            {
                originalPos = camPos;
                originalRot = camRot;
                originalFov = camFov;
                hasOriginalPose = true;
            }
            camPos = position;
            camRot = rotation;
            camFov = fieldOfView;
            camOrtho = false;
            if (outputMode == CanvasOutputMode.SceneCamera) Apply();
        }

        /// <summary>Restores the scene camera pose the scene started with.</summary>
        public void RestoreSceneCameraPose()
        {
            if (!hasOriginalPose) return;
            camPos = originalPos;
            camRot = originalRot;
            camFov = originalFov;
            camOrtho = originalOrtho;
            if (outputMode == CanvasOutputMode.SceneCamera) Apply();
        }

        bool hasOriginalPose;
        Vector3 originalPos;
        Quaternion originalRot;
        float originalFov;
        bool originalOrtho;

        public void SetOutputMode(CanvasOutputMode mode)
        {
            outputMode = mode;
            Apply();
        }

        public void SetViewport(Rect r)
        {
            r.xMin = Mathf.Clamp01(r.xMin);
            r.yMin = Mathf.Clamp01(r.yMin);
            r.xMax = Mathf.Clamp(r.xMax, r.xMin + 0.05f, 1f);
            r.yMax = Mathf.Clamp(r.yMax, r.yMin + 0.05f, 1f);
            viewportRect = r;
            Apply();
        }

        /// <summary>Applies camera fit and recomputes the UV -> pixel mapping. Cheap; called on changes only.</summary>
        public void Apply()
        {
            if (canvas == null) return;
            var px = OutputPixels;
            Mapping = DisplayMapping.Compute(px, viewportRect, canvas.widthMeters, canvas.heightMeters, preserveAspect);
            lastScreen = px;
            lastCanvasRevision = canvas.Revision;
            if (outputCamera != null)
            {
                SaveCamera();
                if (outputMode == CanvasOutputMode.CanvasFit)
                {
                    SetCameraScripts(false);
                    outputCamera.orthographic = true;
                    outputCamera.orthographicSize = 0.5f * canvas.heightMeters;
                    outputCamera.transform.SetPositionAndRotation(canvas.Center + canvas.SurfaceNormal * cameraDistance, canvas.Orientation);
                    outputCamera.nearClipPlane = 0.05f;
                    outputCamera.farClipPlane = cameraDistance + 20f;
                    outputCamera.rect = Mapping.NormalizedRect;
                    outputCamera.targetDisplay = displayIndex;
                    EnsureBackground(true);
                }
                else
                {
                    SetCameraScripts(true);
                    outputCamera.orthographic = camOrtho;
                    outputCamera.fieldOfView = camFov;
                    outputCamera.orthographicSize = camOrthoSize;
                    outputCamera.nearClipPlane = camNear;
                    outputCamera.farClipPlane = camFar;
                    outputCamera.rect = camRect;
                    outputCamera.transform.SetPositionAndRotation(camPos, camRot);
                    EnsureBackground(false);
                }
            }
            MappingChanged?.Invoke();
        }

        /// <summary>Camera controllers (orbit etc.) would fight the fitted camera; they are paused in CanvasFit mode.</summary>
        void SetCameraScripts(bool enable)
        {
            if (outputCamera == null) return;
            if (!enable)
            {
                var list = new System.Collections.Generic.List<Behaviour>();
                foreach (var b in outputCamera.GetComponents<MonoBehaviour>())
                {
                    if (b is OrbitCameraController && b.enabled)
                    {
                        b.enabled = false;
                        list.Add(b);
                    }
                }
                if (list.Count > 0) disabledCameraScripts = list.ToArray();
            }
            else
            {
                foreach (var b in disabledCameraScripts) if (b != null) b.enabled = true;
                disabledCameraScripts = new Behaviour[0];
            }
        }

        void EnsureBackground(bool on)
        {
            if (on && background == null)
            {
                var go = new GameObject("Display Background Camera");
                go.transform.SetParent(transform, false);
                background = go.AddComponent<Camera>();
                background.cullingMask = 0;
                background.clearFlags = CameraClearFlags.SolidColor;
                background.depth = (outputCamera != null ? outputCamera.depth : 0f) - 10f;
            }
            if (background != null)
            {
                background.enabled = on;
                background.backgroundColor = backgroundColor;
                background.targetDisplay = displayIndex;
            }
        }

        /// <summary>Window mode, resolution and display index. Takes effect in player builds; the Editor Game view ignores it.</summary>
        public string ApplyWindowSettings()
        {
            if (Application.isEditor)
            {
                LastMessage = $"Editor: {fullScreenMode} {resolution.x}x{resolution.y} on display {displayIndex} is applied in player builds only (Game view size is set in the Editor).";
                return LastMessage;
            }
            if (displayIndex > 0)
            {
                if (displayIndex < Display.displays.Length)
                {
                    if (!Display.displays[displayIndex].active) Display.displays[displayIndex].Activate();
                }
                else
                {
                    LastMessage = $"Display {displayIndex} not connected ({Display.displays.Length} display(s)); using display 0.";
                    displayIndex = 0;
                }
            }
            foreach (var c in FindObjectsByType<Canvas>(FindObjectsInactive.Include))
                if (c.renderMode == RenderMode.ScreenSpaceOverlay) c.targetDisplay = displayIndex;
            if (displayIndex == 0) Screen.SetResolution(resolution.x, resolution.y, fullScreenMode);
            LastMessage = $"Applied {fullScreenMode} {resolution.x}x{resolution.y} on display {displayIndex} ({Display.displays.Length} connected)";
            Apply();
            return LastMessage;
        }

        public static string DescribeDisplays()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < Display.displays.Length; i++)
            {
                var d = Display.displays[i];
                sb.Append($"#{i} {d.systemWidth}x{d.systemHeight}{(d.active ? " (active)" : "")}  ");
            }
            return sb.ToString();
        }

        void Update()
        {
            if (canvas != null && (OutputPixels != lastScreen || canvas.Revision != lastCanvasRevision)) Apply();
            if (EditingViewport) UpdateViewportEditing();
        }

        // -------------------------------------------------------------------------------------------------
        // Mode A: mouse-assisted output rectangle
        // -------------------------------------------------------------------------------------------------

        public void SetEditingViewport(bool on)
        {
            if (EditingViewport == on) return;
            EditingViewport = on;
            if (on)
            {
                BuildHandles();
                if (sprayController != null && !sprayController.paintingSuspended)
                {
                    sprayController.paintingSuspended = true;
                    suspendedByMe = true;
                }
            }
            else
            {
                dragCorner = -1;
                if (suspendedByMe && sprayController != null) sprayController.paintingSuspended = false;
                suspendedByMe = false;
            }
            if (handleCanvas != null) handleCanvas.gameObject.SetActive(on);
        }

        void BuildHandles()
        {
            if (handleCanvas != null) return;
            var go = new GameObject("Viewport Handles", typeof(RectTransform));
            go.transform.SetParent(transform, false);
            handleCanvas = go.AddComponent<Canvas>();
            handleCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            handleCanvas.sortingOrder = 500;
            handles = new RectTransform[4];
            outline = new RectTransform[4];
            for (int i = 0; i < 4; i++)
            {
                outline[i] = MakeImage(go.transform, "Edge" + i, new Color(1f, 0.85f, 0.1f, 0.9f));
                handles[i] = MakeImage(go.transform, "Corner" + i, new Color(1f, 0.1f, 0.2f, 0.95f));
                handles[i].sizeDelta = Vector2.one * handleSizePixels;
            }
        }

        static RectTransform MakeImage(Transform parent, string name, Color c)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = c;
            img.raycastTarget = false;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
            return rt;
        }

        void UpdateViewportEditing()
        {
            var mouse = Mouse.current;
            var px = OutputPixels;
            Rect r = new Rect(viewportRect.x * px.x, viewportRect.y * px.y, viewportRect.width * px.x, viewportRect.height * px.y);
            Vector2[] corners = { new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax) };
            if (mouse != null)
            {
                Vector2 m = mouse.position.ReadValue();
                if (mouse.leftButton.wasPressedThisFrame)
                {
                    dragCorner = -1;
                    float best = handleSizePixels * 1.5f;
                    for (int i = 0; i < 4; i++)
                    {
                        float d = Vector2.Distance(m, corners[i]);
                        if (d < best)
                        {
                            best = d;
                            dragCorner = i;
                        }
                    }
                }
                if (!mouse.leftButton.isPressed) dragCorner = -1;
                if (dragCorner >= 0)
                {
                    Vector2 n = new Vector2(Mathf.Clamp01(m.x / Mathf.Max(1, px.x)), Mathf.Clamp01(m.y / Mathf.Max(1, px.y)));
                    Rect v = viewportRect;
                    if (dragCorner == 0 || dragCorner == 3) v.xMin = Mathf.Min(n.x, v.xMax - 0.05f); else v.xMax = Mathf.Max(n.x, v.xMin + 0.05f);
                    if (dragCorner == 0 || dragCorner == 1) v.yMin = Mathf.Min(n.y, v.yMax - 0.05f); else v.yMax = Mathf.Max(n.y, v.yMin + 0.05f);
                    SetViewport(v);
                }
            }
            if (handles == null) return;
            float scale = handleCanvas.scaleFactor > 0 ? 1f / handleCanvas.scaleFactor : 1f;
            for (int i = 0; i < 4; i++)
            {
                handles[i].anchoredPosition = corners[i] * scale;
                Vector2 a = corners[i], b = corners[(i + 1) % 4];
                outline[i].anchoredPosition = 0.5f * (a + b) * scale;
                Vector2 size = b - a;
                outline[i].sizeDelta = new Vector2(Mathf.Max(Mathf.Abs(size.x), 3f), Mathf.Max(Mathf.Abs(size.y), 3f)) * scale;
            }
        }

        public void ResetViewport() => SetViewport(new Rect(0, 0, 1, 1));
    }
}
