using UnityEngine;
using UnityEngine.UI;

namespace Graffiti
{
    /// <summary>
    /// WET PAINT &amp; DRIP SETTINGS runtime panel (V0.5). Opened from the main panel's WET PAINT &amp; DRIPS button.
    ///   A · Colour mixing   (GraffitiManager.wetPaint)
    ///   B · Liquid          (the existing BrushSettings liquid parameters, moved here from Advanced Spray Settings)
    ///   C · Advanced drip shape (collapsible)
    /// Follows the participant UI visibility (H, and F8 presentation mode via the existing handler), so it has no key
    /// handler of its own. Its open / closed state survives hiding. Visibility never affects the simulation.
    /// Scrollable when taller than the screen. Every control edits live values; resets never touch the artwork.
    /// </summary>
    public class WetPaintPanel : MonoBehaviour
    {
        public GraffitiManager manager;
        [Tooltip("Top-left position (reference 1920x1080): right of the Advanced panel, left of the calibration panel.")]
        public Vector2 position = new Vector2(714f, -16f);
        public float width = 310f;
        public float maxHeight = 860f;
        public bool startOpen;

        readonly GraffitiUIKit kit = new GraffitiUIKit();
        GameObject root;
        GameObject shapeGroup;
        Text shapeButtonText;
        RectTransform rootRt, contentRt;
        bool open;
        bool shapeOpen;
        Text liveStatus;
        bool livePending;
        float lastLive = -10f;
        int liveCount;

        [Tooltip("Minimum seconds between live re-liquefy passes while a slider is dragged.")]
        public float liveInterval = 0.1f;

        public bool IsOpen => open;
        /// <summary>Number of live re-liquefy passes applied (diagnostics / tests).</summary>
        public int LiveUpdates => liveCount;

        /// <summary>Applies a setting change exactly as a panel control does (tests / external tools).</summary>
        public void EditLive(System.Action change)
        {
            change();
            kit.Refresh();
            Live();
        }

        void Awake()
        {
            if (manager == null) manager = GraffitiManager.Instance;
            open = startOpen;
            Build();
        }

        void OnEnable()
        {
            if (manager != null)
            {
                manager.UIVisibilityChanged += OnUIVisibility;
                manager.SettingsChanged += OnSettingsChanged;
            }
        }

        void OnDisable()
        {
            if (manager != null)
            {
                manager.UIVisibilityChanged -= OnUIVisibility;
                manager.SettingsChanged -= OnSettingsChanged;
            }
        }

        void Start()
        {
            kit.Refresh();
            ApplyVisibility();
        }

        void OnUIVisibility(bool v) => ApplyVisibility();

        void OnSettingsChanged()
        {
            if (!kit.Refreshing && open) kit.Refresh();   // presets change the liquid values
        }

        public void SetOpen(bool on)
        {
            open = on;
            if (on) kit.Refresh();
            ApplyVisibility();
        }

        public void Toggle() => SetOpen(!open);

        void ApplyVisibility()
        {
            bool ui = manager == null || manager.UIVisible;
            if (root != null) root.SetActive(open && ui);
        }

        // -------------------------------------------------------------------------------------------------

        void Build()
        {
            // Scroll container: outer panel (fixed max height) > viewport (mask) > content (auto height).
            root = new GameObject("WetPaintPanel", typeof(RectTransform), typeof(Image), typeof(ScrollRect));
            root.transform.SetParent(transform, false);
            rootRt = root.GetComponent<RectTransform>();
            rootRt.anchorMin = rootRt.anchorMax = rootRt.pivot = new Vector2(0f, 1f);
            rootRt.anchoredPosition = position;
            rootRt.sizeDelta = new Vector2(width, maxHeight);
            root.GetComponent<Image>().color = GraffitiUIKit.PanelColor;

            var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewport.transform.SetParent(root.transform, false);
            var vrt = viewport.GetComponent<RectTransform>();
            GraffitiUIKit.Stretch(vrt);

            var content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            content.transform.SetParent(viewport.transform, false);
            contentRt = content.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.anchoredPosition = Vector2.zero;
            contentRt.sizeDelta = Vector2.zero;
            var layout = content.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(12, 12, 10, 10);
            layout.spacing = 3;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = root.GetComponent<ScrollRect>();
            scroll.viewport = vrt;
            scroll.content = contentRt;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;

            var c = content.transform;
            var top = kit.Row(c, 24);
            var title = kit.Label(top, "WET PAINT & DRIP SETTINGS", 14, FontStyle.Bold, GraffitiUIKit.AccentColor, 24);
            title.GetComponent<LayoutElement>().flexibleWidth = 1;
            var hide = kit.Button(top, "HIDE", () => SetOpen(false), 11, 0f);
            hide.GetComponent<LayoutElement>().preferredWidth = 56;

            if (manager == null) return;
            var w = manager.wetPaint;
            var b = manager.brush;

            kit.Toggle(c, "Live preview on existing paint", () => manager.wetPaint.livePreviewOnExistingPaint, v => manager.wetPaint.livePreviewOnExistingPaint = v);
            liveStatus = kit.Label(c, "", 10, FontStyle.Normal, GraffitiUIKit.DimText, 14);

            // A · Colour mixing
            kit.Label(c, "A · COLOUR MIXING", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 18);
            kit.Toggle(c, "Enable colour mixing", () => manager.wetPaint.enableColorMixing, v => { manager.wetPaint.enableColorMixing = v; Live(); });
            kit.Slider(c, "Mixing strength", 0f, 1f, () => manager.wetPaint.mixingStrength, v => { manager.wetPaint.mixingStrength = v; Live(); }, "F2");
            kit.Slider(c, "Mixing duration", 0.1f, 10f, () => manager.wetPaint.mixingDuration, v => { manager.wetPaint.mixingDuration = v; Live(); }, "F1", " s");
            kit.Slider(c, "Wet paint lifetime", 1f, 60f, () => manager.wetPaint.wetPaintLifetime, v => { manager.wetPaint.wetPaintLifetime = v; Live(); }, "F0", " s");
            kit.Slider(c, "Colour diffusion", 0f, 1f, () => manager.wetPaint.colorDiffusion, v => { manager.wetPaint.colorDiffusion = v; Live(); }, "F2");
            kit.Slider(c, "Drip merge strength", 0f, 1f, () => manager.wetPaint.dripMergeStrength, v => { manager.wetPaint.dripMergeStrength = v; Live(); }, "F2");
            kit.Slider(c, "Dry paint resistance", 0f, 1f, () => manager.wetPaint.dryPaintResistance, v => { manager.wetPaint.dryPaintResistance = v; Live(); }, "F2");

            // B · Existing liquid parameters (moved from Advanced Spray Settings; same ranges and fields)
            kit.Label(c, "B · LIQUID", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 18);
            kit.Toggle(c, "Enable dripping", () => manager.brush.enableDrips, v => { manager.brush.enableDrips = v; Live(); });
            kit.Slider(c, "Paint wetness", 0f, 3f, () => manager.brush.wetness, v => { manager.brush.wetness = v; Live(); }, "F2");
            kit.Slider(c, "Paint viscosity", 0f, 5f, () => manager.brush.viscosity, v => { manager.brush.viscosity = v; Live(); }, "F2");
            kit.Slider(c, "Drip threshold", 0.2f, 10f, () => manager.brush.dripThreshold, v => { manager.brush.dripThreshold = v; Live(); }, "F2");
            kit.Slider(c, "Drip speed", 0.01f, 1f, () => manager.brush.dripSpeed, v => { manager.brush.dripSpeed = v; Live(); }, "F2", " m/s");
            kit.Slider(c, "Drip lifetime", 0.5f, 20f, () => manager.brush.maxDripLifetime, v => { manager.brush.maxDripLifetime = v; Live(); }, "F1", " s");
            kit.Slider(c, "Drip width", 0.003f, 0.06f, () => manager.brush.dripWidth, v => { manager.brush.dripWidth = v; Live(); }, "F3", " m");
            kit.Slider(c, "Drip variation", 0f, 1f, () => manager.brush.dripVariation, v => { manager.brush.dripVariation = v; Live(); }, "F2");
            kit.Slider(c, "Drying speed", 0.01f, 2f, () => manager.brush.dryingSpeed, v => { manager.brush.dryingSpeed = v; Live(); }, "F2");
            kit.Slider(c, "Gravity strength", 0f, 3f, () => manager.brush.gravityStrength, v => { manager.brush.gravityStrength = v; Live(); }, "F2");

            // Drip mode: Classic / Layered (only stacked coats drip)
            kit.Label(c, "DRIP MODE", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 18);
            kit.Toggle(c, "Layered: only stacked paint drips", () => manager.wetPaint.dripMode == DripMode.Layered,
                v => { manager.wetPaint.dripMode = v ? DripMode.Layered : DripMode.Classic; Live(); });
            kit.Slider(c, "Coats needed to drip", 1f, 5f, () => manager.wetPaint.coatsToDrip, v => { manager.wetPaint.coatsToDrip = Mathf.RoundToInt(v); Live(); }, "F0");
            kit.Slider(c, "Coat gap", 0.1f, 5f, () => manager.wetPaint.coatGap, v => { manager.wetPaint.coatGap = v; Live(); }, "F1", " s");
            kit.Slider(c, "Min coat thickness", 0.05f, 3f, () => manager.wetPaint.minCoatThickness, v => { manager.wetPaint.minCoatThickness = v; Live(); }, "F2");
            kit.Slider(c, "Stacked drip resistance", 1f, 4f, () => manager.wetPaint.layeredDripResistance, v => { manager.wetPaint.layeredDripResistance = v; Live(); }, "F2", "×");

            // C · Advanced drip shape (collapsible)
            var shapeBtn = kit.Button(kit.Row(c, 22), "ADVANCED DRIP SHAPE ▸", ToggleShape, 11);
            shapeButtonText = shapeBtn.GetComponentInChildren<Text>();
            shapeGroup = kit.Group(c, "DripShape").gameObject;
            var g = shapeGroup.transform;
            kit.Slider(g, "Drip max length", 0.05f, 2f, () => manager.wetPaint.dripMaxLength, v => { manager.wetPaint.dripMaxLength = v; Live(); }, "F2", " m");
            kit.Slider(g, "Drip head size", 0.5f, 3f, () => manager.wetPaint.dripHeadSize, v => { manager.wetPaint.dripHeadSize = v; Live(); }, "F2", "×");
            kit.Slider(g, "Drip taper", 0f, 1f, () => manager.wetPaint.dripTaper, v => { manager.wetPaint.dripTaper = v; Live(); }, "F2");
            kit.Slider(g, "Drip waviness", 0f, 1f, () => manager.wetPaint.dripWaviness, v => { manager.wetPaint.dripWaviness = v; Live(); }, "F2");
            kit.Slider(g, "Drip cohesion", 0f, 1f, () => manager.wetPaint.dripCohesion, v => { manager.wetPaint.dripCohesion = v; Live(); }, "F2");
            shapeGroup.SetActive(shapeOpen);

            var resets = kit.Row(c, 24);
            kit.Button(resets, "RESET MIXING", ResetMixing, 10);
            kit.Button(resets, "RESET DRIP SETTINGS", ResetDrips, 10);
            var note = kit.Label(c, "Resets change settings only - the artwork stays. F8 hides all operator UI.", 10, FontStyle.Normal, GraffitiUIKit.DimText, 28);
            note.alignment = TextAnchor.UpperLeft;
        }

        /// <summary>A setting was edited: schedule the live update of the existing paint (throttled).</summary>
        void Live()
        {
            if (kit.Refreshing || manager == null || !manager.wetPaint.livePreviewOnExistingPaint) return;
            livePending = true;
        }

        void ApplyLive()
        {
            livePending = false;
            lastLive = Time.unscaledTime;
            if (manager == null || manager.Engine == null) return;
            // Paint Wetness 1 = fully liquid (wetness saturates at 0.4 in the simulation); 0 leaves the paint dry.
            float level = Mathf.Clamp(0.4f * manager.brush.wetness, 0f, 1.2f);
            int n = manager.Engine.RewetExisting(level, Time.time);
            liveCount++;
            if (liveStatus != null)
                liveStatus.text = n > 0 ? $"live: existing paint updated ({n} surface{(n == 1 ? "" : "s")})"
                                        : manager.IsClearing ? "live: paused while clearing" : "live: no paint on the active target";
        }

        void Update()
        {
            if (livePending && Time.unscaledTime - lastLive >= liveInterval) ApplyLive();
        }

        void LateUpdate()
        {
            // Shrink the panel to its content; scroll only when the content is taller than the max height.
            if (root == null || !root.activeInHierarchy || contentRt == null) return;
            float h = Mathf.Min(contentRt.rect.height, maxHeight);
            if (h > 10f && Mathf.Abs(rootRt.sizeDelta.y - h) > 0.5f) rootRt.sizeDelta = new Vector2(width, h);
        }

        void ToggleShape()
        {
            shapeOpen = !shapeOpen;
            shapeGroup.SetActive(shapeOpen);
            if (shapeButtonText != null) shapeButtonText.text = shapeOpen ? "ADVANCED DRIP SHAPE ▾" : "ADVANCED DRIP SHAPE ▸";
            kit.Refresh();
        }

        /// <summary>Colour mixing back to defaults. Settings only: existing paint is untouched.</summary>
        public void ResetMixing()
        {
            manager.wetPaint.ResetMixing();
            kit.Refresh();
            Live();
        }

        /// <summary>
        /// Liquid parameters back to the active preset's values and drip shape back to defaults. Settings only.
        /// </summary>
        public void ResetDrips()
        {
            var preset = manager.ActivePresetAsset;
            var src = preset != null ? preset.settings : new BrushSettings();
            var b = manager.brush;
            b.enableDrips = src.enableDrips;
            b.wetness = src.wetness;
            b.viscosity = src.viscosity;
            b.dripThreshold = src.dripThreshold;
            b.dripSpeed = src.dripSpeed;
            b.maxDripLifetime = src.maxDripLifetime;
            b.dripWidth = src.dripWidth;
            b.dripVariation = src.dripVariation;
            b.dryingSpeed = src.dryingSpeed;
            b.gravityStrength = src.gravityStrength;
            manager.wetPaint.ResetDripShape();
            manager.NotifySettingsChanged();
            kit.Refresh();
            Live();
        }
    }
}
