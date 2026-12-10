using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Graffiti
{
    /// <summary>
    /// Scene-level owner of the graffiti system: GPU engine lifetime, active brush settings, colour palette,
    /// presets, quality, global look parameters and keyboard shortcuts.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class GraffitiManager : MonoBehaviour
    {
        public static GraffitiManager Instance { get; private set; }

        [Header("GPU resources")]
        public ComputeShader paintCompute;
        public Shader surfaceBakeShader;
        public Material overlayMaterial;

        [Header("Brush")]
        public SprayBrushPreset[] presets = Array.Empty<SprayBrushPreset>();
        public int activePreset;
        [Tooltip("Live brush settings (edited by UI). Reset (R) restores the active preset.")]
        public BrushSettings brush = new BrushSettings();
        public SprayNozzleSettings nozzle = new SprayNozzleSettings();

        [Header("Colour")]
        public Color[] palette = DefaultPalette();
        public Color CurrentColor = new Color(1f, 0f, 0.549f);

        [Header("Look")]
        [Tooltip("1 = projection-mapping style: paint colours ignore scene lighting.")]
        [Range(0f, 1f)] public float projectionMode = 0.85f;
        [Range(0.5f, 2f)] public float paintBrightness = 1f;
        public bool showCursor = true;

        [Header("Wet Paint & Drip Settings (V0.5)")]
        [Tooltip("Time-dependent wet pigment mixing, drip merging and drip shape. The existing liquid parameters " +
                 "(wetness, viscosity, drips, drying, gravity) stay in the brush settings.")]
        public WetPaintSettings wetPaint = new WetPaintSettings();

        [Header("Melt Transition Settings")]
        [Tooltip("Clear Canvas (button, C / Delete, PS Move PS-hold, operator reset) melts the artwork away before clearing. " +
                 "Shift+C / Shift+Delete = instant clear.")]
        public MeltTransitionSettings meltTransition = new MeltTransitionSettings();

        [Header("Quality")]
        public GraffitiQualityLevel quality = GraffitiQualityLevel.Medium;
        [Tooltip("Wet paint / drip simulation updates per second. 0 = use the quality preset (Low 20, Medium 30, High 60).")]
        [Range(0f, 120f)] public float simulationRateOverride;

        [Header("Scenes (F1 / F2)")]
        public string wallSceneName = "Graffiti_V01";
        public string objectSceneName = "Graffiti_3D_V01";

        public GraffitiPaintEngine Engine { get; private set; }
        public bool IsReady => Engine != null;
        public string InitError { get; private set; }
        public QualityProfile Quality => EffectiveQuality(quality);

        QualityProfile EffectiveQuality(GraffitiQualityLevel level)
        {
            var q = QualityProfile.For(level);
            return simulationRateOverride > 0f
                ? new QualityProfile(q.resolution, simulationRateOverride, q.maxDropletsPerStamp, q.particleScale)
                : q;
        }
        public bool UIVisible { get; private set; } = true;

        public event Action SettingsChanged;
        public event Action<bool> UIVisibilityChanged;
        /// <summary>Raised when the canvas is actually clean (after the melt transition, or immediately for instant clears).</summary>
        public event Action Cleared;
        /// <summary>Raised when an animated (melt) clear starts.</summary>
        public event Action ClearStarted;

        /// <summary>True while the melt clear transition runs (painting is suspended).</summary>
        public bool IsClearing => Engine != null && Engine.Melting;
        public float ClearProgress => Engine != null ? Engine.MeltProgress : 0f;

        static readonly int ProjectionId = Shader.PropertyToID("_GraffitiProjection");
        static readonly int EmissionId = Shader.PropertyToID("_GraffitiEmission");
        static readonly int GlossId = Shader.PropertyToID("_GraffitiGloss");
        static readonly int BrightnessId = Shader.PropertyToID("_GraffitiBrightness");

        GraffitiQualityLevel appliedQuality;

        public static Color[] DefaultPalette()
        {
            return new[]
            {
                Hex("#FF008C"), Hex("#1855FF"), Hex("#00EFFF"), Hex("#B6FF00"), Hex("#FFE600"),
                Hex("#FF6500"), Hex("#9D00FF"), Hex("#FF1744"), Hex("#FFFFFF"), Hex("#111111")
            };
        }

        static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out var c);
            return c;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Instance = null;
        }

        void Awake()
        {
            Instance = this;
            if (presets != null && presets.Length > 0)
            {
                activePreset = Mathf.Clamp(activePreset, 0, presets.Length - 1);
                if (presets[activePreset] != null) brush.CopyFrom(presets[activePreset].settings);
            }

            if (!GraffitiPaintEngine.IsSupported(out string reason))
            {
                InitError = reason;
                Debug.LogError("[Graffiti] " + reason, this);
                return;
            }
            if (paintCompute == null || surfaceBakeShader == null)
            {
                InitError = "GraffitiManager is missing its compute shader or bake shader reference. Run Tools > Graffiti > Build V0.1 Wall Scene.";
                Debug.LogError("[Graffiti] " + InitError, this);
                return;
            }

            appliedQuality = quality;
            Engine = new GraffitiPaintEngine(paintCompute, surfaceBakeShader, EffectiveQuality(quality));
            ApplyGlobals();
        }

        void Start()
        {
            if (Engine == null) return;
            // Allocate and bake every surface up front so the first stroke does not hitch.
            foreach (var s in PaintableSurface.Active)
                Engine.EnsureSurface(s, brush, overlayMaterial);
        }

        void OnDestroy()
        {
            Engine?.Dispose();
            Engine = null;
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            HandleHotkeys();
        }

        void LateUpdate()
        {
            if (Engine == null) return;
            if (appliedQuality != quality) SetQuality(quality);
            else if (!Mathf.Approximately(Engine.Quality.simulationRate, Quality.simulationRate)) Engine.SetQuality(Quality);
            ApplyGlobals();
            Engine.WetPaint = wetPaint;
            Engine.Tick(Time.deltaTime, Time.time, brush, overlayMaterial);
        }

        void ApplyGlobals()
        {
            Shader.SetGlobalFloat(ProjectionId, projectionMode);
            Shader.SetGlobalFloat(EmissionId, brush.emission);
            Shader.SetGlobalFloat(GlossId, brush.surfaceGloss);
            Shader.SetGlobalFloat(BrightnessId, paintBrightness);
        }

        void HandleHotkeys()
        {
            var kb = Keyboard.current;
            if (kb == null || GraffitiUIKit.TextInputFocused) return; // typing a profile name must not clear the canvas

            for (int i = 0; i < 10; i++)
            {
                var key = i == 9 ? Key.Digit0 : Key.Digit1 + i;
                var numpad = i == 9 ? Key.Numpad0 : Key.Numpad1 + i;
                if (kb[key].wasPressedThisFrame || kb[numpad].wasPressedThisFrame)
                    SelectPaletteColor(i);
            }

            bool shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            if (kb.cKey.wasPressedThisFrame || kb.deleteKey.wasPressedThisFrame)
            {
                if (shift) ClearCanvasInstant();   // emergency / developer clear
                else ClearCanvas();
            }
            if (kb.hKey.wasPressedThisFrame) SetUIVisible(!UIVisible);
            if (kb.rKey.wasPressedThisFrame) ResetBrush();
            if (kb.f1Key.wasPressedThisFrame) LoadScene(wallSceneName);
            if (kb.f2Key.wasPressedThisFrame) LoadScene(objectSceneName);
            if (kb.pKey.wasPressedThisFrame)
            {
                projectionMode = projectionMode > 0.5f ? 0f : 0.85f;
                NotifySettingsChanged();
            }
        }

        static void LoadScene(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName) || SceneManager.GetActiveScene().name == sceneName) return;
            if (Application.CanStreamedLevelBeLoaded(sceneName)) SceneManager.LoadScene(sceneName);
            else Debug.LogWarning($"[Graffiti] Scene '{sceneName}' is not in the build settings.");
        }

        public void SelectPaletteColor(int index)
        {
            if (palette == null || index < 0 || index >= palette.Length) return;
            CurrentColor = palette[index];
            NotifySettingsChanged();
        }

        public void SetColor(Color c)
        {
            c.a = 1f;
            CurrentColor = c;
            NotifySettingsChanged();
        }

        public void ApplyPreset(int index)
        {
            if (presets == null || index < 0 || index >= presets.Length || presets[index] == null) return;
            activePreset = index;
            brush.CopyFrom(presets[index].settings);
            var controller = GetComponent<SprayController>();
            if (controller != null) controller.VirtualDistance = presets[index].sprayDistance;
            NotifySettingsChanged();
        }

        public SprayBrushPreset ActivePresetAsset =>
            presets != null && activePreset >= 0 && activePreset < presets.Length ? presets[activePreset] : null;

        /// <summary>R: restore the active preset's settings.</summary>
        public void ResetBrush()
        {
            if (ActivePresetAsset != null) ApplyPreset(activePreset);
            else
            {
                brush.CopyFrom(new BrushSettings());
                NotifySettingsChanged();
            }
        }

        /// <summary>
        /// Default clear used by every UI / controller / operator command: the liquid melt transition when enabled
        /// (and there is paint), otherwise an instant clear. Repeated calls during a running transition are ignored.
        /// </summary>
        public void ClearCanvas()
        {
            if (meltTransition != null && meltTransition.enableMeltTransition) ClearCanvasAnimated();
            else ClearCanvasInstant();
        }

        /// <summary>Plays the melt transition, then clears every paint buffer. Returns false if one is already running.</summary>
        public bool ClearCanvasAnimated()
        {
            if (Engine == null) return false;
            if (Engine.Melting) return false;                 // no overlapping transitions
            if (!Engine.HasPaint)
            {
                ClearCanvasInstant();                         // nothing to melt
                return true;
            }
            Engine.BeginMelt(meltTransition, () => Cleared?.Invoke());
            ClearStarted?.Invoke();
            return true;
        }

        /// <summary>Operator reset: instantly clears EVERY paint target (all surfaces), ignoring the current-target scope.</summary>
        public void ClearAllTargets()
        {
            Engine?.ClearEverySurface();
            Cleared?.Invoke();
        }

        /// <summary>Immediately resets all paint buffers (emergency / developer / tests). Also aborts a running melt.</summary>
        public void ClearCanvasInstant()
        {
            if (Engine != null)
            {
                if (Engine.Melting) Engine.AbortMelt();
                else Engine.ClearAll();
            }
            Cleared?.Invoke();
        }

        public void SetUIVisible(bool visible)
        {
            UIVisible = visible;
            UIVisibilityChanged?.Invoke(visible);
        }

        public void SetQuality(GraffitiQualityLevel level)
        {
            quality = level;
            appliedQuality = level;
            if (Engine == null) return;
            Engine.SetQuality(EffectiveQuality(level));
            foreach (var s in PaintableSurface.Active)
                Engine.EnsureSurface(s, brush, overlayMaterial);
            NotifySettingsChanged();
        }

        public void NotifySettingsChanged()
        {
            SettingsChanged?.Invoke();
        }
    }
}
