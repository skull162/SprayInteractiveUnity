using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Graffiti.PSMove;
using Graffiti.Tracking;

namespace Graffiti.Calibration
{
    /// <summary>
    /// Operator panel (F7) for V0.4: status (profile, canvas, controller, 6DoF, calibration validity, nozzle / hit /
    /// distance, errors, coverage), the calibration wizard, canvas dimensions, tracking origin / nozzle adjustment,
    /// profiles, display configuration and diagnostic visibility. F8 = presentation mode (all operator UI and
    /// diagnostic geometry hidden; the participant sees only the painting).
    /// </summary>
    public class CalibrationOperatorPanel : MonoBehaviour
    {
        public CalibrationManager calibration;
        public CalibrationWizard wizard;
        public CalibrationProfileManager profiles;
        public DisplayConfigurationManager display;
        public CanvasCoverageDiagnostics coverage;
        public CalibrationTargetRenderer targets;
        public SprayRayVisualizer rayVisualizer;
        public GraffitiManager manager;
        [Tooltip("Multi-target scenes: target switching (optional).")]
        public Graffiti.Targets.TargetSwitchManager targetSwitcher;
        [Tooltip("NDI output to Resolume (optional).")]
        public Graffiti.Output.NdiOutput ndiOutput;
        public Key toggleKey = Key.F7;
        public Key presentationKey = Key.F8;
        public Vector2 anchor = new Vector2(1, 1);
        public Vector2 position = new Vector2(-16, -16);
        public bool startVisible = true;

        enum Tab { Wizard, Canvas, Profiles, Display, View }

        readonly GraffitiUIKit kit = new GraffitiUIKit();
        readonly StringBuilder sb = new StringBuilder(2048);
        GameObject root;
        Text status;
        Text wizardHeader;
        Text wizardMessage;
        Image captureBar;
        Image stabilityBar;
        GameObject wizardGroup, methodRow, dimsGroup, captureGroup, saveRow;
        GameObject[] tabGroups;
        Image[] tabButtons;
        Tab tab = Tab.Wizard;
        bool panelVisible;
        float nextText;
        InputField nameField;
        string browseName = "";
        Text browseLabel;
        bool ownPresentation;

        void Awake()
        {
            if (manager == null) manager = GraffitiManager.Instance;
            panelVisible = startVisible;
            Build();
        }

        void OnEnable()
        {
            if (manager != null) manager.UIVisibilityChanged += OnUIVisibility;
        }

        void OnDisable()
        {
            if (manager != null) manager.UIVisibilityChanged -= OnUIVisibility;
        }

        void OnUIVisibility(bool v) => ApplyVisibility();

        void Start()
        {
            kit.Refresh();
            ApplyVisibility();
        }

        bool UIVisible => manager != null ? manager.UIVisible : !ownPresentation;

        void ApplyVisibility()
        {
            if (root != null) root.SetActive(panelVisible && UIVisible);
        }

        public void SetPresentationMode(bool on)
        {
            if (manager != null) manager.SetUIVisible(!on);
            else ownPresentation = on;
            if (on)
            {
                if (targets != null) targets.showPreviewGrid = false;
                if (coverage != null) coverage.showHeatmap = false;
            }
            ApplyVisibility();
        }

        // -------------------------------------------------------------------------------------------------
        // Build
        // -------------------------------------------------------------------------------------------------

        void Build()
        {
            var panel = kit.Panel(transform, "CalibrationPanel", anchor, anchor, position, 470);
            root = panel.gameObject;
            var top = kit.Row(panel, 24);
            var title = kit.Label(top, "CALIBRATION  ·  V0.4", 15, FontStyle.Bold, GraffitiUIKit.AccentColor, 24);
            title.GetComponent<LayoutElement>().flexibleWidth = 1;
            var hide = kit.Button(top, "HIDE (F7)", () => { panelVisible = false; ApplyVisibility(); }, 11, 0f);
            hide.GetComponent<LayoutElement>().preferredWidth = 80;
            var pres = kit.Button(top, "PRESENT (F8)", () => SetPresentationMode(true), 11, 0f);
            pres.GetComponent<LayoutElement>().preferredWidth = 100;

            status = kit.Label(panel, "", 11, FontStyle.Normal, GraffitiUIKit.TextColor, 200);
            status.alignment = TextAnchor.UpperLeft;

            var actions = kit.Row(panel, 26);
            kit.Button(actions, "START CALIBRATION", () => { wizard.Begin(); tab = Tab.Wizard; ShowTab(); }, 11);
            kit.Button(actions, "QUICK CHECK", () => { wizard.BeginQuickCheck(); tab = Tab.Wizard; ShowTab(); }, 11);
            kit.Button(actions, "FULL (6DoF)", () =>
            {
                wizard.Begin();
                wizard.SelectMethod(CalibrationMethod.PhysicalPoints);
                wizard.Next();
                tab = Tab.Wizard;
                ShowTab();
            }, 11);

            var tabs = kit.Row(panel, 22);
            string[] names = { "WIZARD", "CANVAS", "PROFILES", "DISPLAY", "VIEW" };
            tabButtons = new Image[names.Length];
            tabGroups = new GameObject[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                int k = i;
                tabButtons[i] = kit.Button(tabs, names[i], () => { tab = (Tab)k; ShowTab(); }, 10).GetComponent<Image>();
                tabGroups[i] = kit.Group(panel, names[i]).gameObject;
            }
            BuildWizard(tabGroups[0].transform);
            BuildCanvas(tabGroups[1].transform);
            BuildProfiles(tabGroups[2].transform);
            BuildDisplay(tabGroups[3].transform);
            BuildView(tabGroups[4].transform);
            ShowTab();
        }

        void ShowTab()
        {
            for (int i = 0; i < tabGroups.Length; i++)
            {
                tabGroups[i].SetActive(i == (int)tab);
                tabButtons[i].color = i == (int)tab ? new Color(0.45f, 0.05f, 0.28f) : GraffitiUIKit.ControlColor;
            }
            kit.Refresh();
        }

        void BuildWizard(Transform g)
        {
            wizardGroup = g.gameObject;
            wizardHeader = kit.Label(g, "", 13, FontStyle.Bold, GraffitiUIKit.Warn, 20);
            wizardMessage = kit.Label(g, "", 12, FontStyle.Normal, GraffitiUIKit.TextColor, 46);
            wizardMessage.alignment = TextAnchor.UpperLeft;

            methodRow = kit.Row(g, 26).gameObject;
            kit.Button(methodRow.transform, "A · MOUSE SETUP", () => wizard.SelectMethod(CalibrationMethod.MouseAssisted), 10);
            kit.Button(methodRow.transform, "B · POINTS", () => wizard.SelectMethod(CalibrationMethod.PhysicalPoints), 10);
            kit.Button(methodRow.transform, "C · RAYS", () => wizard.SelectMethod(CalibrationMethod.RayBased), 10);

            dimsGroup = kit.Group(g, "Dims").gameObject;
            BuildDimensionControls(dimsGroup.transform);

            captureGroup = kit.Group(g, "Capture").gameObject;
            var cr = kit.Row(captureGroup.transform, 14);
            kit.Label(cr, "capture", 11, FontStyle.Normal, GraffitiUIKit.DimText, 14).GetComponent<LayoutElement>().preferredWidth = 70;
            captureBar = kit.Bar(cr, 12, GraffitiUIKit.Good);
            var sr = kit.Row(captureGroup.transform, 14);
            kit.Label(sr, "stability", 11, FontStyle.Normal, GraffitiUIKit.DimText, 14).GetComponent<LayoutElement>().preferredWidth = 70;
            stabilityBar = kit.Bar(sr, 12, new Color(0.4f, 0.75f, 1f));
            var tr = kit.Row(captureGroup.transform, 24);
            kit.Button(tr, "◀ TARGET", () => wizard.SelectTarget(Mathf.Max(0, wizard.TargetIndex - 1)), 10);
            kit.Button(tr, "CAPTURE (trigger / SPACE)", () => wizard.BeginCapture(), 10, 2f);
            kit.Button(tr, "TARGET ▶", () => wizard.SelectTarget(wizard.TargetIndex + 1), 10);
            kit.Slider(captureGroup.transform, "Probe standoff", 0, 10, () => calibration.SolverSettings.probeStandoff * 100f, v => calibration.SolverSettings.probeStandoff = v / 100f, "F1", " cm");

            var nav = kit.Row(g, 26);
            kit.Button(nav, "◀ PREVIOUS", () => wizard.Previous(), 11);
            kit.Button(nav, "NEXT ▶", () => wizard.Next(), 11);
            kit.Button(nav, "RETRY POINT", () => wizard.RetryCurrent(), 11);
            var nav2 = kit.Row(g, 24);
            kit.Button(nav2, "CANCEL", () => wizard.Cancel(), 11);
            kit.Button(nav2, "RESET", () => wizard.ResetCalibration(), 11);
            kit.Button(nav2, "SAVE PROFILE", () => wizard.SaveProfile(NameOrNull(), false), 11);
            kit.Button(nav2, "LOAD PROFILE", () => { tab = Tab.Profiles; ShowTab(); }, 11);
            saveRow = kit.Row(g, 24).gameObject;
            kit.Button(saveRow.transform, "SAVE AS NEW PROFILE", () => wizard.SaveProfile(NameOrNull() ?? "Calibration", true), 11);
            kit.Button(saveRow.transform, "RESET TARGET LAYOUT", () => wizard.ResetTargetLayout(), 11);
        }

        void BuildDimensionControls(Transform g)
        {
            var canvas = calibration.canvas;
            kit.Label(g, "PHYSICAL CANVAS (measure the visible image area)", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 16);
            var presets = kit.Row(g, 22);
            foreach (CanvasPreset p in new[] { CanvasPreset.DesktopMonitor24, CanvasPreset.Screen2m, CanvasPreset.LedWall4m, CanvasPreset.ProjectionWall8m })
            {
                var pp = p;
                kit.Button(presets, PhysicalCanvasDefinition.PresetLabel(p), () => { canvas.ApplyPreset(pp); kit.Refresh(); }, 10);
            }
            kit.Slider(g, "Width", 0.1f, 12f, () => canvas.widthMeters, v => SetDims(v, canvas.heightMeters), "F3", " m");
            kit.Slider(g, "Height", 0.1f, 8f, () => canvas.heightMeters, v => SetDims(canvas.widthMeters, v), "F3", " m");
            var fine = kit.Row(g, 20);
            kit.Button(fine, "W −1cm", () => SetDims(canvas.widthMeters - 0.01f, canvas.heightMeters), 10);
            kit.Button(fine, "W +1cm", () => SetDims(canvas.widthMeters + 0.01f, canvas.heightMeters), 10);
            kit.Button(fine, "H −1cm", () => SetDims(canvas.widthMeters, canvas.heightMeters - 0.01f), 10);
            kit.Button(fine, "H +1cm", () => SetDims(canvas.widthMeters, canvas.heightMeters + 0.01f), 10);
            kit.Slider(g, "Pixels X", 320, 7680, () => canvas.displayResolution.x, v => SetPixels(Mathf.RoundToInt(v), canvas.displayResolution.y), "F0", " px");
            kit.Slider(g, "Pixels Y", 240, 4320, () => canvas.displayResolution.y, v => SetPixels(canvas.displayResolution.x, Mathf.RoundToInt(v)), "F0", " px");
            kit.Slider(g, "Max spray dist.", 0.3f, 5f, () => canvas.maxEffectiveSprayDistance, v => canvas.maxEffectiveSprayDistance = v, "F2", " m");
        }

        void SetDims(float w, float h)
        {
            if (kit.Refreshing) return;
            var c = calibration.canvas;
            c.preset = CanvasPreset.Custom;
            c.SetDimensions(Mathf.Clamp(w, 0.05f, 50f), Mathf.Clamp(h, 0.05f, 50f), c.displayResolution);
            kit.Refresh();
        }

        void SetPixels(int x, int y)
        {
            if (kit.Refreshing) return;
            var c = calibration.canvas;
            c.SetDimensions(c.widthMeters, c.heightMeters, new Vector2Int(x, y));
        }

        void BuildCanvas(Transform g)
        {
            BuildDimensionControls(g);
            var ts = calibration.trackingSpace;
            if (ts != null)
            {
                kit.Label(g, "TRACKING ORIGIN (manual adjust, world m / deg)", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 16);
                kit.Slider(g, "Origin X", -5, 5, () => ts.OriginPosition.x, v => SetOrigin(0, v), "F3");
                kit.Slider(g, "Origin Y", -3, 5, () => ts.OriginPosition.y, v => SetOrigin(1, v), "F3");
                kit.Slider(g, "Origin Z", -8, 4, () => ts.OriginPosition.z, v => SetOrigin(2, v), "F3");
                kit.Slider(g, "Origin yaw", -180, 180, () => Mathf.DeltaAngle(0f, ts.OriginEuler.y), v => { if (!kit.Refreshing) ts.OriginEuler = new Vector3(ts.OriginEuler.x, v, ts.OriginEuler.z); }, "F1");
            }
            var p = calibration.provider;
            if (p != null)
            {
                var n = p.nozzle;
                kit.Label(g, "NOZZLE OFFSET (controller-local, cm / deg)", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 16);
                kit.Slider(g, "Nozzle X", -20, 20, () => n.localOffset.x * 100f, v => n.localOffset.x = v / 100f, "F1");
                kit.Slider(g, "Nozzle Y", -20, 20, () => n.localOffset.y * 100f, v => n.localOffset.y = v / 100f, "F1");
                kit.Slider(g, "Nozzle Z", -30, 30, () => n.localOffset.z * 100f, v => n.localOffset.z = v / 100f, "F1");
                kit.Slider(g, "Nozzle pitch", -90, 90, () => n.localEuler.x, v => n.localEuler.x = v, "F1");
                kit.Slider(g, "Nozzle yaw", -90, 90, () => n.localEuler.y, v => n.localEuler.y = v, "F1");
            }
        }

        void SetOrigin(int axis, float v)
        {
            if (kit.Refreshing) return;
            var p = calibration.trackingSpace.OriginPosition;
            p[axis] = v;
            calibration.trackingSpace.OriginPosition = p;
        }

        void BuildProfiles(Transform g)
        {
            kit.Label(g, "PROFILE NAME", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 16);
            nameField = InputField(g, "Calibration");
            var browse = kit.Row(g, 24);
            kit.Button(browse, "◀", () => { browseName = profiles.NextProfile(browseName, -1); }, 11, 0.3f);
            browseLabel = kit.Label(browse, "", 12, FontStyle.Bold, GraffitiUIKit.TextColor, 24);
            browseLabel.alignment = TextAnchor.MiddleCenter;
            browseLabel.GetComponent<LayoutElement>().flexibleWidth = 2;
            kit.Button(browse, "▶", () => { browseName = profiles.NextProfile(browseName, 1); }, 11, 0.3f);
            kit.Button(browse, "LOAD", () => { if (!string.IsNullOrEmpty(browseName)) wizard.LoadProfile(browseName); kit.Refresh(); }, 11, 0.8f);
            var r1 = kit.Row(g, 24);
            kit.Button(r1, "CREATE / SAVE", () => profiles.Save(NameOrNull()), 11);
            kit.Button(r1, "SAVE AS NEW", () => profiles.SaveAsNew(NameOrNull() ?? "Calibration"), 11);
            kit.Button(r1, "RENAME", () => { if (NameOrNull() != null) profiles.Rename(NameOrNull()); }, 11);
            var r2 = kit.Row(g, 24);
            kit.Button(r2, "DELETE (confirm)", () => profiles.RequestDelete(string.IsNullOrEmpty(browseName) ? profiles.CurrentName : browseName), 11);
            kit.Button(r2, "EXPORT", () => profiles.Export(), 11);
            kit.Button(r2, "IMPORT", () => profiles.ImportAll(), 11);
            var folder = kit.Label(g, "", 10, FontStyle.Normal, GraffitiUIKit.DimText, 40);
            folder.text = "Folder: " + profiles.Directory + "\nImport: put *.json into " + profiles.Store.ImportDirectory;
        }

        string NameOrNull() => nameField != null && !string.IsNullOrWhiteSpace(nameField.text) ? nameField.text.Trim() : null;

        void BuildDisplay(Transform g)
        {
            kit.Label(g, "OUTPUT", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 16);
            var m = kit.Row(g, 24);
            kit.Button(m, "CANVAS OUTPUT (1:1)", () => display.SetOutputMode(CanvasOutputMode.CanvasFit), 10);
            kit.Button(m, "SCENE CAMERA", () => display.SetOutputMode(CanvasOutputMode.SceneCamera), 10);
            var w = kit.Row(g, 24);
            kit.Button(w, "WINDOWED", () => display.fullScreenMode = FullScreenMode.Windowed, 10);
            kit.Button(w, "BORDERLESS", () => display.fullScreenMode = FullScreenMode.FullScreenWindow, 10);
            kit.Button(w, "EXCLUSIVE", () => display.fullScreenMode = FullScreenMode.ExclusiveFullScreen, 10);
            kit.Slider(g, "Display index", 0, 7, () => display.displayIndex, v => display.displayIndex = Mathf.RoundToInt(v), "F0");
            kit.Slider(g, "Resolution X", 640, 7680, () => display.resolution.x, v => display.resolution = new Vector2Int(Mathf.RoundToInt(v), display.resolution.y), "F0", " px");
            kit.Slider(g, "Resolution Y", 480, 4320, () => display.resolution.y, v => display.resolution = new Vector2Int(display.resolution.x, Mathf.RoundToInt(v)), "F0", " px");
            var a = kit.Row(g, 24);
            kit.Button(a, "APPLY WINDOW SETTINGS", () => display.ApplyWindowSettings(), 10);
            kit.Button(a, "EDIT OUTPUT AREA (mouse)", () => display.SetEditingViewport(!display.EditingViewport), 10);
            kit.Button(a, "RESET AREA", () => display.ResetViewport(), 10, 0.6f);
            kit.Toggle(g, "Preserve canvas aspect ratio", () => display.preserveAspect, v => { display.preserveAspect = v; display.Apply(); });

            var ndi = ndiOutput != null ? ndiOutput : FindAnyObjectByType<Graffiti.Output.NdiOutput>();
            if (ndi != null)
            {
                ndiOutput = ndi;
                kit.Label(g, "RESOLUME OUTPUT (NDI)", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 16);
                kit.Toggle(g, "Send to Resolume (NDI)", () => ndi.IsSending, v => { if (!kit.Refreshing) ndi.SetSending(v); });
                var nm = kit.Row(g, 24);
                kit.Button(nm, "CLEAN CANVAS (no UI)", () => ndi.mode = Graffiti.Output.NdiSourceMode.CleanCanvas, 10);
                kit.Button(nm, "GAME VIEW (with UI)", () => ndi.mode = Graffiti.Output.NdiSourceMode.GameView, 10);
                kit.Slider(g, "NDI width", 640, 3840, () => ndi.resolution.x, v => { if (!kit.Refreshing) ndi.resolution = new Vector2Int(Mathf.RoundToInt(v / 16f) * 16, ndi.resolution.y); }, "F0", " px");
                kit.Slider(g, "NDI height", 360, 2160, () => ndi.resolution.y, v => { if (!kit.Refreshing) ndi.resolution = new Vector2Int(ndi.resolution.x, Mathf.RoundToInt(v / 8f) * 8); }, "F0", " px");
                kit.Slider(g, "NDI max fps", 15, 120, () => ndi.maxFps, v => ndi.maxFps = Mathf.RoundToInt(v), "F0");
                kit.Toggle(g, "Flip vertically (only if Resolume shows it upside down)", () => ndi.flipVertical, v => ndi.flipVertical = v);
            }
        }

        void BuildView(Transform g)
        {
            kit.Toggle(g, "Show calibration grid (targets)", () => targets != null && targets.showPreviewGrid, v => { if (targets != null) targets.showPreviewGrid = v; });
            kit.Toggle(g, "Show tracking coverage heatmap", () => coverage != null && coverage.showHeatmap, v => { if (coverage != null) coverage.showHeatmap = v; });
            kit.Toggle(g, "Record tracking coverage", () => coverage != null && coverage.recording, v => { if (coverage != null) coverage.SetRecording(v); });
            kit.Toggle(g, "Show physical spray ray", () => rayVisualizer != null && rayVisualizer.enabled, v => { if (rayVisualizer != null) rayVisualizer.enabled = v; });
            kit.Toggle(g, "Show 3D calibration diagnostics", () => targets != null && targets.show3DDiagnostics, v => { if (targets != null) targets.show3DDiagnostics = v; });
            var r = kit.Row(g, 24);
            kit.Button(r, "CLEAR COVERAGE", () => coverage?.ResetGrid(), 11);
            kit.Button(r, "ADD VALIDATION ERRORS", () => coverage?.AttachValidation(calibration.LastValidation), 11);

            var ts = targetSwitcher != null ? targetSwitcher : Graffiti.Targets.TargetSwitchManager.Instance;
            if (ts != null)
            {
                kit.Label(g, "PAINT TARGETS", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 16);
                var tr = kit.Row(g, 24);
                kit.Button(tr, "WALL (F9)", () => ts.RequestTarget(Graffiti.Targets.TargetKind.Wall), 10);
                kit.Button(tr, "TRAIN (F10)", () => ts.RequestTarget(Graffiti.Targets.TargetKind.Train), 10);
                kit.Button(tr, "PLANE (F11)", () => ts.RequestTarget(Graffiti.Targets.TargetKind.Plane), 10);
                var tt = ts.transition;
                if (tt != null)
                {
                    kit.Slider(g, "Curtain in", 0.15f, 1.5f, () => tt.coverDuration, v => tt.coverDuration = v, "F2", " s");
                    kit.Slider(g, "Hold", 0f, 1f, () => tt.holdDuration, v => tt.holdDuration = v, "F2", " s");
                    kit.Slider(g, "Curtain out", 0.15f, 1.5f, () => tt.revealDuration, v => tt.revealDuration = v, "F2", " s");
                }
                kit.Toggle(g, "Clear affects the active target only", () => ts.clearActiveTargetOnly, v => ts.clearActiveTargetOnly = v);
                if (manager != null) kit.Button(kit.Row(g, 24), "CLEAR ALL TARGETS (instant, operator reset)", () => manager.ClearAllTargets(), 10);
            }

            if (manager != null)
            {
                var m = manager.meltTransition;
                kit.Label(g, "CANVAS CLEAR · MELT TRANSITION", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 16);
                var c = kit.Row(g, 24);
                kit.Button(c, "CLEAR (MELT)", () => manager.ClearCanvasAnimated(), 11);
                kit.Button(c, "INSTANT CLEAR", () => manager.ClearCanvasInstant(), 11);
                kit.Toggle(g, "Enable melt transition (default clear)", () => m.enableMeltTransition, v => m.enableMeltTransition = v);
                kit.Slider(g, "Duration", 0.5f, 10f, () => m.transitionDuration, v => m.transitionDuration = v, "F1", " s");
                kit.Slider(g, "Melt speed", 0.2f, 3f, () => m.meltSpeed, v => m.meltSpeed = v, "F2");
                kit.Slider(g, "Gravity", 0f, 3f, () => m.gravityStrength, v => m.gravityStrength = v, "F2");
                kit.Slider(g, "Viscosity", 0f, 1f, () => m.liquidViscosity, v => m.liquidViscosity = v, "F2");
                kit.Slider(g, "Flow variation", 0f, 1f, () => m.flowVariation, v => m.flowVariation = v, "F2");
                kit.Slider(g, "Drip length", 0f, 3f, () => m.dripLength, v => m.dripLength = v, "F2");
                kit.Slider(g, "Droplet density", 0f, 1f, () => m.dropletDensity, v => m.dropletDensity = v, "F2");
                kit.Slider(g, "Horizontal distortion", 0f, 1f, () => m.horizontalDistortion, v => m.horizontalDistortion = v, "F2");
                kit.Slider(g, "Liquid thickness", 0.2f, 3f, () => m.liquidThickness, v => m.liquidThickness = v, "F2");
                kit.Button(kit.Row(g, 22), "RESET MELT DEFAULTS", () => { JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new MeltTransitionSettings()), m); kit.Refresh(); }, 10);
            }
        }

        InputField InputField(Transform parent, string placeholder)
        {
            var go = new GameObject("NameField", typeof(RectTransform), typeof(Image), typeof(InputField), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = GraffitiUIKit.ControlColor;
            go.GetComponent<LayoutElement>().preferredHeight = 24;
            var text = kit.Label(go.transform, "", 12, FontStyle.Normal, GraffitiUIKit.TextColor, 24);
            text.supportRichText = false;
            var trt = text.rectTransform;
            GraffitiUIKit.Stretch(trt);
            trt.offsetMin = new Vector2(6, 0);
            trt.offsetMax = new Vector2(-6, 0);
            var ph = kit.Label(go.transform, placeholder, 12, FontStyle.Italic, GraffitiUIKit.DimText, 24);
            GraffitiUIKit.Stretch(ph.rectTransform);
            ph.rectTransform.offsetMin = new Vector2(6, 0);
            var f = go.GetComponent<InputField>();
            f.textComponent = text;
            f.placeholder = ph;
            f.characterLimit = 64;
            return f;
        }

        // -------------------------------------------------------------------------------------------------
        // Update
        // -------------------------------------------------------------------------------------------------

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && !GraffitiUIKit.TextInputFocused)
            {
                if (toggleKey != Key.None && kb[toggleKey].wasPressedThisFrame)
                {
                    if (!UIVisible) SetPresentationMode(false);
                    panelVisible = !panelVisible || !UIVisible;
                    ApplyVisibility();
                }
                if (presentationKey != Key.None && kb[presentationKey].wasPressedThisFrame) SetPresentationMode(UIVisible);
            }
            if (root == null || !root.activeInHierarchy) return;

            bool wizardActive = wizard != null && wizard.Active;
            bool capturing = wizardActive && wizard.CapturingStep;
            if (tab == Tab.Wizard)
            {
                methodRow.SetActive(wizardActive && wizard.Step == WizardStep.SelectMethod);
                dimsGroup.SetActive(wizardActive && wizard.Step == WizardStep.Dimensions);
                captureGroup.SetActive(capturing);
                saveRow.SetActive(!wizardActive || wizard.Step == WizardStep.SaveProfile || wizard.Step == WizardStep.DisplayMapping);
                if (capturing)
                {
                    captureBar.fillAmount = wizard.Capture.State == CaptureState.Collecting ? wizard.Capture.Progress : 0f;
                    stabilityBar.fillAmount = wizard.Capture.State == CaptureState.Collecting ? wizard.Capture.Stability : 0f;
                    stabilityBar.color = wizard.Capture.Stability > 0.3f ? GraffitiUIKit.Good : GraffitiUIKit.Warn;
                }
            }
            if (Time.unscaledTime < nextText) return;
            nextText = Time.unscaledTime + 0.15f;
            status.text = BuildStatus();
            FitHeight(status, 14f);
            if (browseLabel != null)
            {
                if (string.IsNullOrEmpty(browseName)) browseName = !string.IsNullOrEmpty(profiles.CurrentName) ? profiles.CurrentName : profiles.NextProfile("", 0);
                browseLabel.text = string.IsNullOrEmpty(browseName) ? "(no profiles)" : browseName;
            }
            if (tab == Tab.Wizard) UpdateWizardText();
        }

        void UpdateWizardText()
        {
            if (wizard == null || !wizard.Active)
            {
                wizardHeader.text = "Wizard idle";
                wizardMessage.text = string.IsNullOrEmpty(wizard?.Message) ? "START CALIBRATION opens the 12-step wizard (method A / B / C). QUICK CHECK re-measures 3 targets against the current calibration." : wizard.Message;
                return;
            }
            string method = wizard.QuickCheckMode ? "quick check" : wizard.Method == CalibrationMethod.MouseAssisted ? "A · mouse (display only)" : wizard.Method == CalibrationMethod.PhysicalPoints ? "B · physical points" : "C · rays";
            wizardHeader.text = $"{wizard.StepLabel}  {wizard.StepTitle}   <size=11><color=#a0a0a8>[{method}]</color></size>";
            sb.Clear();
            sb.Append(wizard.Message);
            switch (wizard.Step)
            {
                case WizardStep.TrackingCheck:
                    sb.Append("\nState: ").Append(calibration.provider != null ? calibration.provider.State.ToString() : "-")
                      .Append(", trackers: ").Append(calibration.connection != null ? calibration.connection.Info.trackerCount.ToString() : "-")
                      .Append(", sample age ").Append(calibration.connection != null ? calibration.connection.SampleAgeMs.ToString("F0") : "-").Append(" ms");
                    break;
                case WizardStep.NozzleCheck:
                    if (calibration.provider != null)
                        sb.Append($"\nNozzle offset {calibration.provider.nozzle.localOffset * 100f} cm, rotation {calibration.provider.nozzle.localEuler}°, forward {calibration.provider.nozzle.forwardAxis}. Point at the canvas: the yellow ray must leave the nozzle tip (CANVAS tab adjusts it).");
                    break;
                case WizardStep.CaptureTargets:
                case WizardStep.ValidateTargets:
                case WizardStep.QuickCheck:
                    if (wizard.Capture.State == CaptureState.Collecting)
                        sb.Append($"\nholding: ±{wizard.Capture.PositionStdMm:F1} mm, ±{wizard.Capture.AngularStdDeg:F2}°  {wizard.Capture.LastRejection}");
                    else if (!string.IsNullOrEmpty(wizard.Capture.LastRejection) && wizard.Capture.State == CaptureState.Failed)
                        sb.Append("\n").Append(wizard.Capture.LastRejection);
                    break;
                case WizardStep.Solve:
                    if (wizard.Result != null) sb.Append("\n").Append(wizard.Result.Summary());
                    break;
                case WizardStep.Accuracy:
                    if (wizard.Report != null)
                    {
                        foreach (var e in wizard.Report.entries)
                            sb.Append(e.hit ? $"\n{e.targetName}: Δx {e.horizontalErrorMm:+0.0;-0.0} Δy {e.verticalErrorMm:+0.0;-0.0} = {e.totalErrorMm:F1} mm ({e.pixelError:F1} px)" : $"\n{e.targetName}: missed the canvas");
                    }
                    break;
            }
            wizardMessage.text = sb.ToString();
            FitHeight(wizardMessage, 15f);
        }

        /// <summary>Grows / shrinks a label's layout height with its line count (text never overlaps the buttons).</summary>
        static void FitHeight(Text t, float lineHeight)
        {
            int lines = 0;
            // Long lines wrap: rough estimate from the label width.
            float width = Mathf.Max(100f, t.rectTransform.rect.width);
            int perLine = Mathf.Max(20, Mathf.FloorToInt(width / (t.fontSize * 0.5f)));
            foreach (var line in t.text.Split('\n'))
            {
                lines++;
                int visible = System.Text.RegularExpressions.Regex.Replace(line, "<[^>]+>", "").Length;
                lines += Mathf.Max(0, (visible - 1) / perLine);
            }
            var le = t.GetComponent<LayoutElement>();
            float h = Mathf.Max(lineHeight, lines * lineHeight);
            if (le != null && !Mathf.Approximately(le.preferredHeight, h)) le.preferredHeight = h;
        }

        string BuildStatus()
        {
            sb.Clear();
            var c = calibration.canvas;
            var con = calibration.connection;
            var p = calibration.provider;
            string prof = string.IsNullOrEmpty(profiles != null ? profiles.CurrentName : "") ? "(none)" : profiles.CurrentName;
            sb.Append("Profile <b>").Append(prof).Append("</b>   canvas ").Append(c.widthMeters.ToString("F3")).Append(" × ").Append(c.heightMeters.ToString("F3"))
              .Append(" m (").Append(c.AspectRatio.ToString("F3")).Append(":1, ").Append(c.displayResolution.x).Append("×").Append(c.displayResolution.y).Append(" px)\n");
            string link = con == null ? "no connection manager" : con.IsSimulated ? "<color=#ffbf1a>SIMULATED</color> " + con.State : con.State + (con.Info.trackerCount >= 0 ? $", {con.Info.trackerCount} camera(s)" : "");
            sb.Append("Controller: ").Append(link).Append("   6DoF: ").Append(p != null ? Colour(p.State) : "-").Append('\n');
            string valid = calibration.HasPhysicalRegistration
                ? (calibration.ValidationStatus == "Passed" ? "<color=#33e673>physically registered, validated</color>" :
                   calibration.ValidationStatus == "FailedThreshold" ? "<color=#ff4040>registered, validation FAILED thresholds</color>" :
                   "<color=#ffbf1a>registered, not validated</color>")
                : calibration.ValidationStatus == "DisplayMappingOnly" ? "<color=#ffbf1a>display mapping only (no physical registration)</color>" : "<color=#ff4040>not calibrated (scene default origin)</color>";
            sb.Append("Calibration: ").Append(valid).Append('\n');
            var tsw = targetSwitcher != null ? targetSwitcher : Graffiti.Targets.TargetSwitchManager.Instance;
            if (tsw != null && tsw.Active != null)
                sb.Append("Paint target: <b>").Append(tsw.Active.displayName).Append("</b>").Append(tsw.IsSwitching ? "  (switching…)" : "")
                  .Append(tsw.Active.kind != Graffiti.Targets.TargetKind.Wall ? "  - physical calibration maps to the wall canvas" : "").Append('\n');
            if (p != null && p.HasFilteredPose)
            {
                Vector3 nl = calibration.trackingSpace != null ? calibration.trackingSpace.WorldToLocalPoint(p.NozzlePosition) : p.NozzlePosition;
                sb.Append($"Nozzle (tracking) {nl.x:F3} {nl.y:F3} {nl.z:F3} m\n");
                if (calibration.LiveHit(out var h))
                    sb.Append(h.inside ? $"Hit {h.canvasMetres.x:F3}, {h.canvasMetres.y:F3} m (uv {h.uv.x:F3} {h.uv.y:F3})  distance {h.distance:F2} m  incidence {h.incidenceDegrees:F0}°\n"
                                       : $"Hit outside canvas (uv {h.uv.x:F2} {h.uv.y:F2})  distance {h.distance:F2} m\n");
                else sb.Append("Hit: ").Append(h.reason).Append('\n');
            }
            else sb.Append("Nozzle / hit: no 6DoF pose\n");
            var sc = calibration.sprayController;
            if (sc != null && !float.IsNaN(sc.LastPlaneColliderDeltaMm)) sb.Append($"ray-plane vs collider: {sc.LastPlaneColliderDeltaMm:F2} mm\n");
            var v = calibration.LastValidation;
            if (v != null && v.measured > 0)
                sb.Append($"Validation: mean {v.meanErrorMm:F1} mm, RMS {v.rmsErrorMm:F1} mm, max {v.maxErrorMm:F1} mm ({(v.passed ? "PASS" : "FAIL")}{(v.simulated ? ", SIMULATED" : "")})\n");
            else if (calibration.LastResult != null && calibration.LastResult.success)
                sb.Append($"Residual: RMS {calibration.LastResult.rmsResidualMm:F1} mm, max {calibration.LastResult.maxResidualMm:F1} mm (no validation yet)\n");
            else sb.Append("Errors: not measured\n");
            if (coverage != null) sb.Append("Coverage ").Append(coverage.Summary()).Append('\n');
            if (ndiOutput != null)
                sb.Append("NDI → Resolume: ").Append(ndiOutput.IsSending ? $"<b>{ndiOutput.FullSourceName}</b> [{ndiOutput.mode}] {ndiOutput.Status}" : ndiOutput.Status).Append('\n');
            if (profiles != null && !string.IsNullOrEmpty(profiles.LastMessage)) sb.Append("<color=#a0a0a8>").Append(profiles.LastMessage).Append("</color>");
            foreach (var w in profiles != null ? profiles.LastWarnings : new System.Collections.Generic.List<string>())
                sb.Append("\n<color=#ffbf1a>⚠ ").Append(w).Append("</color>");
            return sb.ToString();
        }

        static string Colour(SixDoFTrackingState s)
        {
            switch (s)
            {
                case SixDoFTrackingState.FullyTracked: return "<color=#33e673>" + s + "</color>";
                case SixDoFTrackingState.TrackingLost:
                case SixDoFTrackingState.DataStale:
                case SixDoFTrackingState.Disconnected: return "<color=#ff4040>" + s + "</color>";
                default: return "<color=#ffbf1a>" + s + "</color>";
            }
        }
    }
}
