using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Graffiti
{
    /// <summary>
    /// Minimal installation UI (uGUI, built from code so every control is bound to live settings):
    /// title, presets, palette, HSV colour picker, main brush sliders, clear/reset, quality, FPS and input
    /// status, plus a collapsible Advanced Spray Settings panel. H toggles a clean presentation mode.
    /// </summary>
    [RequireComponent(typeof(Canvas))]
    public class GraffitiUIController : MonoBehaviour
    {
        public GraffitiManager manager;
        public SprayController controller;
        public PerformanceMonitor performance;
        public bool advancedOpen;

        static readonly Color PanelColor = new Color(0.06f, 0.06f, 0.07f, 0.86f);
        static readonly Color ControlColor = new Color(0.18f, 0.18f, 0.2f, 1f);
        static readonly Color AccentColor = new Color(1f, 0f, 0.55f, 1f);
        static readonly Color TextColor = new Color(0.92f, 0.92f, 0.92f, 1f);
        static readonly Color DimText = new Color(0.62f, 0.62f, 0.66f, 1f);

        readonly List<Action> refreshers = new List<Action>();
        readonly List<Outline> swatchOutlines = new List<Outline>();
        readonly List<Image> presetButtons = new List<Image>();
        readonly List<Image> qualityButtons = new List<Image>();
        Font font;
        GameObject root;
        GameObject advancedPanel;
        Text advancedButtonText;
        Text statusText;
        Image colorPreview;
        float hue, sat, val;
        bool refreshing;
        float statusTimer;

        void Awake()
        {
            if (manager == null) manager = FindAnyObjectByType<GraffitiManager>();
            if (controller == null && manager != null) controller = manager.GetComponent<SprayController>();
            if (performance == null && manager != null) performance = manager.GetComponent<PerformanceMonitor>();
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Build();
        }

        void OnEnable()
        {
            if (manager == null) return;
            manager.SettingsChanged += Refresh;
            manager.UIVisibilityChanged += OnVisibility;
        }

        void OnDisable()
        {
            if (manager == null) return;
            manager.SettingsChanged -= Refresh;
            manager.UIVisibilityChanged -= OnVisibility;
        }

        void Start()
        {
            Refresh();
            OnVisibility(manager == null || manager.UIVisible);
        }

        void OnVisibility(bool visible)
        {
            if (root != null) root.SetActive(visible);
        }

        void Update()
        {
            statusTimer -= Time.unscaledDeltaTime;
            if (statusTimer > 0f || statusText == null || !root.activeSelf) return;
            statusTimer = 0.25f;

            string fps = performance != null
                ? $"{performance.SmoothedFps:F0} FPS  ({performance.SmoothedMs:F1} ms{(performance.GpuMs > 0 ? $", GPU {performance.GpuMs:F1} ms" : "")})"
                : "";
            string input = controller != null ? controller.Status : "No controller";
            string engine = "";
            if (manager != null && manager.Engine != null)
            {
                var e = manager.Engine;
                engine = $"Sim {manager.Quality.resolution}²  ·  stamps {e.StampsLastFrame}  ·  tiles {e.TilesLastFrame}  ·  sim steps {e.SimStepsLastFrame} ({e.SimulatingSurfaces} wet)";
            }
            string dist = controller != null && manager != null ? $"Distance {controller.VirtualDistance * 100f:F0} cm" : "";
            statusText.text = $"{fps}\n{input}\n{dist}\n{engine}";
        }

        // ---------------------------------------------------------------------------------------------
        // Construction
        // ---------------------------------------------------------------------------------------------

        void Build()
        {
            var existing = transform.Find("Root");
            if (existing != null) Destroy(existing.gameObject);

            root = new GameObject("Root", typeof(RectTransform));
            root.transform.SetParent(transform, false);
            Stretch(root.GetComponent<RectTransform>());

            // Main panel (left)
            var main = Panel(root.transform, "MainPanel", new Vector2(0, 1), new Vector2(16, -16), 340);
            Label(main, "GRAFFITI V0.1", 30, FontStyle.Bold, TextColor, 38);
            Label(main, "Real-time GPU aerosol paint", 13, FontStyle.Normal, DimText, 18);
            Spacer(main, 6);

            Section(main, "PRESET");
            var presetGrid = Grid(main, new Vector2(62, 26), 5, 30);
            if (manager != null && manager.presets != null)
            {
                for (int i = 0; i < manager.presets.Length; i++)
                {
                    int index = i;
                    var p = manager.presets[i];
                    string label = p != null ? Abbreviate(p.displayName) : "—";
                    var b = Button(presetGrid, label, () => manager.ApplyPreset(index), 11);
                    presetButtons.Add(b.GetComponent<Image>());
                }
            }

            Section(main, "COLOUR");
            var palette = Grid(main, new Vector2(29, 29), 10, 33);
            if (manager != null)
            {
                for (int i = 0; i < manager.palette.Length; i++)
                {
                    int index = i;
                    var sw = Button(palette, "", () => manager.SelectPaletteColor(index), 10);
                    sw.GetComponent<Image>().color = manager.palette[i];
                    var outline = sw.gameObject.AddComponent<Outline>();
                    outline.effectDistance = new Vector2(2, -2);
                    outline.effectColor = Color.white;
                    outline.enabled = false;
                    swatchOutlines.Add(outline);
                }
            }

            var pickerRow = Row(main, 34);
            colorPreview = new GameObject("Preview", typeof(RectTransform), typeof(Image), typeof(LayoutElement)).GetComponent<Image>();
            colorPreview.transform.SetParent(pickerRow, false);
            var pl = colorPreview.GetComponent<LayoutElement>();
            pl.preferredWidth = 34;
            pl.preferredHeight = 34;
            var pickerLabel = Label(pickerRow, "Custom colour (HSV)", 13, FontStyle.Normal, DimText, 34);
            pickerLabel.GetComponent<LayoutElement>().flexibleWidth = 1;
            Slider(main, "Hue", 0, 1, () => hue, v => { hue = v; PushHsv(); }, "F2");
            Slider(main, "Saturation", 0, 1, () => sat, v => { sat = v; PushHsv(); }, "F2");
            Slider(main, "Value", 0, 1, () => val, v => { val = v; PushHsv(); }, "F2");

            Section(main, "BRUSH");
            Slider(main, "Brush size", 0.01f, 0.4f, () => manager.brush.brushSize, v => manager.brush.brushSize = v, "F3", " m");
            Slider(main, "Paint opacity", 0.05f, 1f, () => manager.brush.opacity, v => manager.brush.opacity = v, "F2");
            Slider(main, "Spray intensity", 0.1f, 4f, () => manager.brush.flowRate, v => manager.brush.flowRate = v, "F2");
            Slider(main, "Spray distance", manager != null ? manager.nozzle.minDistance : 0.05f, manager != null ? manager.nozzle.maxDistance : 0.55f,
                () => controller != null ? controller.VirtualDistance : 0.3f, v => { if (controller != null) controller.VirtualDistance = v; }, "F2", " m");
            Slider(main, "Pigment intensity", 0.2f, 3f, () => manager.brush.intensity, v => manager.brush.intensity = v, "F2");

            Spacer(main, 4);
            var buttons = Row(main, 30);
            Button(buttons, "CLEAR  (C)", () => manager.ClearCanvas(), 12).GetComponent<LayoutElement>().flexibleWidth = 1;
            Button(buttons, "RESET  (R)", () => manager.ResetBrush(), 12).GetComponent<LayoutElement>().flexibleWidth = 1;
            var adv = Button(buttons, "ADVANCED ▸", ToggleAdvanced, 12);
            adv.GetComponent<LayoutElement>().flexibleWidth = 1.3f;
            advancedButtonText = adv.GetComponentInChildren<Text>();

            var qualityRow = Row(main, 26);
            var ql = Label(qualityRow, "Quality", 13, FontStyle.Normal, DimText, 26);
            ql.GetComponent<LayoutElement>().preferredWidth = 70;
            foreach (GraffitiQualityLevel level in Enum.GetValues(typeof(GraffitiQualityLevel)))
            {
                var lvl = level;
                var qb = Button(qualityRow, level.ToString(), () => manager.SetQuality(lvl), 12);
                qb.GetComponent<LayoutElement>().flexibleWidth = 1;
                qualityButtons.Add(qb.GetComponent<Image>());
            }
            Toggle(main, "Projection look (P)", () => manager.projectionMode > 0.5f, v => manager.projectionMode = v ? 0.85f : 0f);
            Toggle(main, "Hue cycle (rainbow strokes)", () => manager.brush.hueCycle, v => manager.brush.hueCycle = v);

            Spacer(main, 4);
            Label(main, "LMB spray · Wheel size · Shift+Wheel distance\n1–0 colours · C clear · R reset · H hide UI\nF1 wall · F2 3D object · F5 diagnostics", 11, FontStyle.Normal, DimText, 44);

            // Advanced panel (right of main)
            advancedPanel = Panel(root.transform, "AdvancedPanel", new Vector2(0, 1), new Vector2(370, -16), 330).gameObject;
            var ap = advancedPanel.transform;
            Label(ap, "ADVANCED SPRAY SETTINGS", 15, FontStyle.Bold, AccentColor, 24);
            Slider(ap, "Brush hardness", 0, 0.98f, () => manager.brush.hardness, v => manager.brush.hardness = v, "F2");
            Slider(ap, "Core density", 0, 3, () => manager.brush.coreDensity, v => manager.brush.coreDensity = v, "F2");
            Slider(ap, "Aerosol spread", 0.3f, 2.5f, () => manager.brush.aerosolSpread, v => manager.brush.aerosolSpread = v, "F2");
            Slider(ap, "Noise strength", 0, 1, () => manager.brush.noiseStrength, v => manager.brush.noiseStrength = v, "F2");
            Slider(ap, "Droplet density", 0, 3, () => manager.brush.dropletDensity, v => manager.brush.dropletDensity = v, "F2");
            Slider(ap, "Droplet size", 0.1f, 4, () => manager.brush.dropletSize, v => manager.brush.dropletSize = v, "F2");
            Slider(ap, "Overspray", 0, 3, () => manager.brush.oversprayIntensity, v => manager.brush.oversprayIntensity = v, "F2");
            Slider(ap, "Overspray radius", 1, 5, () => manager.brush.oversprayRadius, v => manager.brush.oversprayRadius = v, "F2");
            Slider(ap, "Paint wetness", 0, 3, () => manager.brush.wetness, v => manager.brush.wetness = v, "F2");
            Slider(ap, "Paint viscosity", 0, 5, () => manager.brush.viscosity, v => manager.brush.viscosity = v, "F2");
            Slider(ap, "Drip threshold", 0.2f, 10, () => manager.brush.dripThreshold, v => manager.brush.dripThreshold = v, "F2");
            Slider(ap, "Drip speed", 0.01f, 1, () => manager.brush.dripSpeed, v => manager.brush.dripSpeed = v, "F2", " m/s");
            Slider(ap, "Drip lifetime", 0.5f, 20, () => manager.brush.maxDripLifetime, v => manager.brush.maxDripLifetime = v, "F1", " s");
            Slider(ap, "Drip width", 0.003f, 0.06f, () => manager.brush.dripWidth, v => manager.brush.dripWidth = v, "F3", " m");
            Slider(ap, "Drip variation", 0, 1, () => manager.brush.dripVariation, v => manager.brush.dripVariation = v, "F2");
            Slider(ap, "Drying speed", 0.01f, 2, () => manager.brush.dryingSpeed, v => manager.brush.dryingSpeed = v, "F2");
            Slider(ap, "Gravity strength", 0, 3, () => manager.brush.gravityStrength, v => manager.brush.gravityStrength = v, "F2");
            Slider(ap, "Surface gloss", 0, 1, () => manager.brush.surfaceGloss, v => manager.brush.surfaceGloss = v, "F2");
            Slider(ap, "Emission", 0, 1, () => manager.brush.emission, v => manager.brush.emission = v, "F2");
            Toggle(ap, "Aerosol particles", () => manager.brush.particles, v => manager.brush.particles = v);
            Toggle(ap, "Dripping", () => manager.brush.enableDrips, v => manager.brush.enableDrips = v);
            Toggle(ap, "Spray cursor", () => manager.showCursor, v => manager.showCursor = v);
            advancedPanel.SetActive(advancedOpen);

            // Status (bottom-left)
            var status = Panel(root.transform, "StatusPanel", new Vector2(0, 0), new Vector2(16, 16), 560, new Vector2(0, 0));
            statusText = Label(status, "", 12, FontStyle.Normal, TextColor, 70);
            statusText.GetComponent<LayoutElement>().preferredHeight = 70;
        }

        static string Abbreviate(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            return name.Length <= 8 ? name : name.Replace("Taguar ", "").Replace(" ", "\n");
        }

        void ToggleAdvanced()
        {
            advancedOpen = !advancedOpen;
            advancedPanel.SetActive(advancedOpen);
            if (advancedButtonText != null) advancedButtonText.text = advancedOpen ? "ADVANCED ◂" : "ADVANCED ▸";
        }

        void PushHsv()
        {
            if (manager == null) return;
            manager.SetColor(Color.HSVToRGB(hue, sat, val));
        }

        void Refresh()
        {
            if (manager == null || refreshing) return;
            refreshing = true;
            try
            {
                Color.RGBToHSV(manager.CurrentColor, out float h, out float s, out float v);
                if (s > 0.001f && v > 0.001f) hue = h;
                if (v > 0.001f) sat = s;
                val = v;
                if (colorPreview != null) colorPreview.color = manager.CurrentColor;
                foreach (var r in refreshers) r();
                for (int i = 0; i < swatchOutlines.Count && i < manager.palette.Length; i++)
                    swatchOutlines[i].enabled = ApproximatelyEqual(manager.palette[i], manager.CurrentColor);
                for (int i = 0; i < presetButtons.Count; i++)
                    presetButtons[i].color = i == manager.activePreset ? AccentColor : ControlColor;
                for (int i = 0; i < qualityButtons.Count; i++)
                    qualityButtons[i].color = i == (int)manager.quality ? AccentColor : ControlColor;
            }
            finally
            {
                refreshing = false;
            }
        }

        static bool ApproximatelyEqual(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 0.01f;
        }

        // ---------------------------------------------------------------------------------------------
        // Widget helpers
        // ---------------------------------------------------------------------------------------------

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        Transform Panel(Transform parent, string name, Vector2 anchor, Vector2 position, float width, Vector2? pivot = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot ?? new Vector2(0, 1);
            rt.anchoredPosition = position;
            rt.sizeDelta = new Vector2(width, 100);
            go.GetComponent<Image>().color = PanelColor;
            var layout = go.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(14, 14, 12, 12);
            layout.spacing = 4;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = go.GetComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return go.transform;
        }

        Text Label(Transform parent, string text, int size, FontStyle style, Color color, float height)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = font;
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = TextAnchor.MiddleLeft;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            go.GetComponent<LayoutElement>().preferredHeight = height;
            return t;
        }

        void Section(Transform parent, string title)
        {
            Spacer(parent, 4);
            Label(parent, title, 11, FontStyle.Bold, AccentColor, 16);
        }

        static void Spacer(Transform parent, float height)
        {
            var go = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<LayoutElement>().preferredHeight = height;
        }

        static Transform Row(Transform parent, float height)
        {
            var go = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var h = go.GetComponent<HorizontalLayoutGroup>();
            h.spacing = 6;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = true;
            h.childAlignment = TextAnchor.MiddleLeft;
            go.GetComponent<LayoutElement>().preferredHeight = height;
            return go.transform;
        }

        static Transform Grid(Transform parent, Vector2 cell, int columns, float height)
        {
            var go = new GameObject("Grid", typeof(RectTransform), typeof(GridLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var g = go.GetComponent<GridLayoutGroup>();
            g.cellSize = cell;
            g.spacing = new Vector2(3, 3);
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            g.constraintCount = columns;
            go.GetComponent<LayoutElement>().preferredHeight = height;
            return go.transform;
        }

        Button Button(Transform parent, string label, Action onClick, int fontSize)
        {
            var go = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = ControlColor;
            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
            colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
            btn.colors = colors;
            btn.onClick.AddListener(() => onClick());
            if (!string.IsNullOrEmpty(label))
            {
                var t = Label(go.transform, label, fontSize, FontStyle.Bold, TextColor, 20);
                t.alignment = TextAnchor.MiddleCenter;
                Stretch(t.rectTransform);
            }
            return btn;
        }

        Slider Slider(Transform parent, string label, float min, float max, Func<float> get, Action<float> set, string format, string unit = "")
        {
            var row = Row(parent, 22);
            var l = Label(row, label, 12, FontStyle.Normal, DimText, 22);
            l.GetComponent<LayoutElement>().preferredWidth = 112;

            var go = new GameObject("Slider", typeof(RectTransform), typeof(Slider), typeof(LayoutElement));
            go.transform.SetParent(row, false);
            go.GetComponent<LayoutElement>().flexibleWidth = 1;

            var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(go.transform, false);
            var bgRt = bg.GetComponent<RectTransform>();
            bgRt.anchorMin = new Vector2(0, 0.4f);
            bgRt.anchorMax = new Vector2(1, 0.6f);
            bgRt.offsetMin = bgRt.offsetMax = Vector2.zero;
            bg.GetComponent<Image>().color = ControlColor;

            var fillArea = new GameObject("Fill Area", typeof(RectTransform));
            fillArea.transform.SetParent(go.transform, false);
            var faRt = fillArea.GetComponent<RectTransform>();
            faRt.anchorMin = new Vector2(0, 0.4f);
            faRt.anchorMax = new Vector2(1, 0.6f);
            faRt.offsetMin = new Vector2(0, 0);
            faRt.offsetMax = new Vector2(-6, 0);
            var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fill.transform.SetParent(fillArea.transform, false);
            var fillRt = fill.GetComponent<RectTransform>();
            fillRt.sizeDelta = Vector2.zero;
            fill.GetComponent<Image>().color = AccentColor;

            var handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
            handleArea.transform.SetParent(go.transform, false);
            var haRt = handleArea.GetComponent<RectTransform>();
            haRt.anchorMin = Vector2.zero;
            haRt.anchorMax = Vector2.one;
            haRt.offsetMin = new Vector2(6, 0);
            haRt.offsetMax = new Vector2(-6, 0);
            var handle = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handle.transform.SetParent(handleArea.transform, false);
            var hRt = handle.GetComponent<RectTransform>();
            hRt.sizeDelta = new Vector2(12, 0);
            handle.GetComponent<Image>().color = Color.white;

            var slider = go.GetComponent<Slider>();
            slider.fillRect = fillRt;
            slider.handleRect = hRt;
            slider.targetGraphic = handle.GetComponent<Image>();
            slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;

            var valueText = Label(row, "", 12, FontStyle.Normal, TextColor, 22);
            valueText.alignment = TextAnchor.MiddleRight;
            valueText.GetComponent<LayoutElement>().preferredWidth = 58;

            slider.onValueChanged.AddListener(v =>
            {
                if (refreshing || manager == null) return;
                set(v);
                valueText.text = v.ToString(format) + unit;
                manager.NotifySettingsChanged();
            });
            refreshers.Add(() =>
            {
                if (manager == null) return;
                float v = get();
                slider.SetValueWithoutNotify(v);
                valueText.text = v.ToString(format) + unit;
            });
            return slider;
        }

        Toggle Toggle(Transform parent, string label, Func<bool> get, Action<bool> set)
        {
            var row = Row(parent, 22);
            var go = new GameObject("Toggle", typeof(RectTransform), typeof(Toggle), typeof(LayoutElement));
            go.transform.SetParent(row, false);
            var le = go.GetComponent<LayoutElement>();
            le.preferredWidth = 22;
            le.preferredHeight = 22;
            var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(go.transform, false);
            Stretch(bg.GetComponent<RectTransform>());
            bg.GetComponent<Image>().color = ControlColor;
            var check = new GameObject("Checkmark", typeof(RectTransform), typeof(Image));
            check.transform.SetParent(bg.transform, false);
            var cRt = check.GetComponent<RectTransform>();
            Stretch(cRt);
            cRt.offsetMin = new Vector2(5, 5);
            cRt.offsetMax = new Vector2(-5, -5);
            check.GetComponent<Image>().color = AccentColor;

            var toggle = go.GetComponent<Toggle>();
            toggle.targetGraphic = bg.GetComponent<Image>();
            toggle.graphic = check.GetComponent<Image>();
            var l = Label(row, label, 12, FontStyle.Normal, DimText, 22);
            l.GetComponent<LayoutElement>().flexibleWidth = 1;

            toggle.onValueChanged.AddListener(v =>
            {
                if (refreshing || manager == null) return;
                set(v);
                manager.NotifySettingsChanged();
            });
            refreshers.Add(() =>
            {
                if (manager == null) return;
                toggle.SetIsOnWithoutNotify(get());
            });
            return toggle;
        }
    }
}
