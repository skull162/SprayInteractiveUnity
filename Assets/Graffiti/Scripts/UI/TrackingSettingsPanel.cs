using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Graffiti.PSMove;
using Graffiti.Tracking;

namespace Graffiti
{
    /// <summary>
    /// V0.3 tracking panel: input mode, 6DoF tracking status and measurements (always visible, compact) and a
    /// collapsible settings section (tracking origin, nozzle calibration, filtering, spray distance / angle model,
    /// display toggles, profile save/load, coverage test). Hidden in presentation mode. F6 toggles the panel.
    /// </summary>
    [RequireComponent(typeof(Canvas))]
    public class TrackingSettingsPanel : MonoBehaviour
    {
        public GraffitiManager manager;
        public SprayInputRouter router;
        public PSMoveConnectionManager connection;
        public PSMove6DoFInputProvider provider;
        public TrackingSpace trackingSpace;
        public TrackingDiagnostics diagnostics;
        public SprayRayVisualizer rayVisualizer;
        public TrackedController trackedController;
        public SprayController sprayController;
        public TrackingConfigBinder configBinder;
        public bool showModeButtons = true;
        public Key toggleKey = Key.F6;
        public Vector2 anchor = new Vector2(1, 0);
        public Vector2 position = new Vector2(-16, 16);
        public PSMoveLedController ledController;

        readonly GraffitiUIKit kit = new GraffitiUIKit();
        readonly StringBuilder sb = new StringBuilder(2048);
        readonly Image[] modeButtons = new Image[4];
        GameObject root;
        GameObject settings;
        Text status;
        Text banner;
        Text coverageButtonText;
        bool panelVisible = true;
        bool settingsOpen;
        float nextText;

        void Awake()
        {
            if (manager == null) manager = GraffitiManager.Instance;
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

        void Start()
        {
            kit.Refresh();
            ApplyVisibility();
        }

        void OnUIVisibility(bool v) => ApplyVisibility();

        void ApplyVisibility()
        {
            bool uiVisible = manager == null || manager.UIVisible;
            if (root != null) root.SetActive(uiVisible && panelVisible);
            if (settings != null) settings.SetActive(settingsOpen);
        }

        void Build()
        {
            var panel = kit.Panel(transform, "TrackingPanel", anchor, anchor, position, 430);
            root = panel.gameObject;

            var top = kit.Row(panel, 24);
            var title = kit.Label(top, "TRACKING  ·  V0.3 6DoF", 15, FontStyle.Bold, GraffitiUIKit.AccentColor, 24);
            title.GetComponent<LayoutElement>().flexibleWidth = 1;
            var toggle = kit.Button(top, "SETTINGS ▸", () => { }, 11, 0f);
            toggle.GetComponent<LayoutElement>().preferredWidth = 100;
            var toggleText = toggle.GetComponentInChildren<Text>();
            toggle.onClick.AddListener(() =>
            {
                settingsOpen = !settingsOpen;
                toggleText.text = settingsOpen ? "SETTINGS ▾" : "SETTINGS ▸";
                kit.Refresh();
                ApplyVisibility();
            });

            banner = kit.Label(panel, "", 12, FontStyle.Bold, GraffitiUIKit.Warn, 16);

            if (showModeButtons && router != null)
            {
                var modes = kit.Row(panel, 24);
                modeButtons[0] = kit.Button(modes, "Mouse", () => router.SetMode(SprayInputMode.Mouse), 11).GetComponent<Image>();
                modeButtons[1] = kit.Button(modes, "PS Move 3DoF", () => router.SetMode(SprayInputMode.PSMove), 11).GetComponent<Image>();
                modeButtons[2] = kit.Button(modes, "Auto (3DoF)", () => router.SetMode(SprayInputMode.Automatic), 11).GetComponent<Image>();
                modeButtons[3] = kit.Button(modes, "PS Move 6DoF", () => router.SetMode(SprayInputMode.PSMove6DoF), 11).GetComponent<Image>();
            }

            status = kit.Label(panel, "", 11, FontStyle.Normal, GraffitiUIKit.TextColor, 270);
            status.alignment = TextAnchor.UpperLeft;

            settings = kit.Group(panel, "Settings").gameObject;
            var s = settings.transform;
            if (trackingSpace != null)
            {
                kit.Label(s, "TRACKING ORIGIN (world, m / deg)", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 16);
                kit.Slider(s, "Origin X", -5, 5, () => trackingSpace.OriginPosition.x, v => SetOrigin(0, v), "F2");
                kit.Slider(s, "Origin Y", -2, 4, () => trackingSpace.OriginPosition.y, v => SetOrigin(1, v), "F2");
                kit.Slider(s, "Origin Z", -8, 4, () => trackingSpace.OriginPosition.z, v => SetOrigin(2, v), "F2");
                kit.Slider(s, "Origin yaw", -180, 180, () => Mathf.DeltaAngle(0f, trackingSpace.OriginEuler.y), v => trackingSpace.OriginEuler = new Vector3(0f, v, 0f), "F0");
            }
            if (provider != null)
            {
                var n = provider.nozzle;
                kit.Label(s, "NOZZLE (controller-local, cm / deg)", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 16);
                kit.Slider(s, "Nozzle X", -20, 20, () => n.localOffset.x * 100f, v => n.localOffset.x = v / 100f, "F1");
                kit.Slider(s, "Nozzle Y", -20, 20, () => n.localOffset.y * 100f, v => n.localOffset.y = v / 100f, "F1");
                kit.Slider(s, "Nozzle Z", -30, 30, () => n.localOffset.z * 100f, v => n.localOffset.z = v / 100f, "F1");
                kit.Slider(s, "Nozzle pitch", -90, 90, () => n.localEuler.x, v => n.localEuler.x = v, "F0");
                kit.Slider(s, "Nozzle yaw", -90, 90, () => n.localEuler.y, v => n.localEuler.y = v, "F0");

                var f = provider.filter;
                kit.Label(s, "FILTERING", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 16);
                kit.Slider(s, "Position smoothing", 0, 1, () => f.positionSmoothing, v => f.positionSmoothing = v, "F2");
                kit.Slider(s, "Rotation smoothing", 0, 1, () => f.rotationSmoothing, v => f.rotationSmoothing = v, "F2");
                kit.Slider(s, "Responsiveness", 0, 1, () => f.responsiveness, v => f.responsiveness = v, "F2");
                kit.Slider(s, "Prediction (ms)", 0, 100, () => f.predictionMs, v => f.predictionMs = v, "F0");
                kit.Toggle(s, "Raw tracking (no filter)", () => f.mode == PoseFilterMode.Raw, v => f.mode = v ? PoseFilterMode.Raw : PoseFilterMode.OneEuro);
            }
            if (sprayController != null)
            {
                var m = sprayController.physicalSpray;
                kit.Label(s, "PHYSICAL SPRAY", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 16);
                kit.Slider(s, "Min distance (m)", 0.01f, 0.5f, () => m.minDistance, v => { m.minDistance = v; m.Validate(); }, "F2");
                kit.Slider(s, "Max distance (m)", 0.3f, 5f, () => m.maxDistance, v => { m.maxDistance = v; m.Validate(); }, "F2");
                kit.Slider(s, "Cone half-angle", 2, 45, () => m.coneHalfAngleDegrees, v => m.coneHalfAngleDegrees = v, "F0", "°");
                kit.Slider(s, "Distance fade (m)", 0, 1, () => m.fadeDistance, v => m.fadeDistance = v, "F2");
                kit.Slider(s, "Angle falloff", 0, 2, () => m.angleFalloff, v => m.angleFalloff = v, "F2");
                kit.Slider(s, "Max elongation", 1, 6, () => m.maxElongation, v => m.maxElongation = v, "F1");
            }
            kit.Label(s, "DISPLAY / PROFILE", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 16);
            if (trackedController != null)
            {
                kit.Toggle(s, "Show tracking geometry", () => trackedController.showGeometry, v => trackedController.showGeometry = v);
                kit.Toggle(s, "Show raw pose", () => trackedController.showRawPose, v => trackedController.showRawPose = v);
            }
            if (rayVisualizer != null) kit.Toggle(s, "Show spray ray", () => rayVisualizer.showRay, v => rayVisualizer.showRay = v);
            if (diagnostics != null) kit.Toggle(s, "Show tracking trajectory", () => diagnostics.showTrajectory, v => diagnostics.showTrajectory = v);
            if (ledController != null)
            {
                kit.Toggle(s, "PS Move light follows paint colour", () => ledController.followPaintColor, v => ledController.followPaintColor = v);
                kit.Slider(s, "Light brightness", 0.05f, 1f, () => ledController.brightness, v => ledController.brightness = v, "F2");
            }
            var row1 = kit.Row(s, 24);
            if (configBinder != null)
            {
                kit.Button(row1, "Save profile", () => configBinder.Save(), 11);
                kit.Button(row1, "Load profile", () => { configBinder.Load(); kit.Refresh(); }, 11);
            }
            if (manager != null) kit.Button(row1, "Presentation (H)", () => manager.SetUIVisible(false), 11);
            if (diagnostics != null)
            {
                var row2 = kit.Row(s, 24);
                var cov = kit.Button(row2, "Start coverage", ToggleCoverage, 11);
                coverageButtonText = cov.GetComponentInChildren<Text>();
                kit.Button(row2, "Export coverage", () => Note(diagnostics.ExportCoverage()), 11);
                kit.Button(row2, "Clear trajectory", () => { diagnostics.ClearTrajectory(); diagnostics.ResetStatistics(); }, 11);
            }
        }

        string note = "";

        void Note(string text)
        {
            note = string.IsNullOrEmpty(text) ? "Nothing to export (run the coverage test first)." : "Exported " + text;
        }

        void ToggleCoverage()
        {
            if (diagnostics.CoverageRunning) diagnostics.StopCoverage();
            else diagnostics.StartCoverage();
            coverageButtonText.text = diagnostics.CoverageRunning ? "Stop coverage" : "Start coverage";
        }

        void SetOrigin(int axis, float v)
        {
            var p = trackingSpace.OriginPosition;
            p[axis] = v;
            trackingSpace.OriginPosition = p;
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && toggleKey != Key.None && kb[toggleKey].wasPressedThisFrame)
            {
                panelVisible = !panelVisible;
                ApplyVisibility();
            }
            if (root == null || !root.activeSelf || Time.unscaledTime < nextText) return;
            nextText = Time.unscaledTime + 0.1f;

            if (router != null)
                for (int i = 0; i < 4; i++)
                    if (modeButtons[i] != null)
                        modeButtons[i].color = (int)router.mode == i ? GraffitiUIKit.AccentColor : GraffitiUIKit.ControlColor;

            bool sim = connection != null && connection.IsSimulated;
            if (sim) banner.text = "SIMULATED 6DoF TRACKING — not optical hardware data";
            else if (router != null && router.mode == SprayInputMode.PSMove6DoF && provider != null &&
                     provider.State == SixDoFTrackingState.ConnectedWithoutOpticalTracking)
                banner.text = "6DoF needs tracking cameras (service reports none). Press SELECT or click PS Move 3DoF.";
            else banner.text = router != null ? router.Notice : "";

            sb.Clear();
            sb.Append("<b>Input</b>  ").Append(router != null ? router.ActiveSourceName : "-");
            if (router != null) sb.Append("   (mode ").Append(router.mode).Append(')');
            sb.Append('\n');
            if (connection != null)
            {
                var info = connection.Info;
                sb.Append("<b>Link</b>  ").Append(connection.State).Append("   trackers (API) ")
                  .Append(info.trackerCount < 0 ? "?" : info.trackerCount.ToString()).Append("   ").Append(info.trackerListText).Append('\n');
            }
            if (provider != null)
            {
                var st = provider.State;
                string col = st == SixDoFTrackingState.FullyTracked ? "#33e673" :
                             st == SixDoFTrackingState.TrackingLost || st == SixDoFTrackingState.DataStale ? "#ff4040" : "#ffbf1a";
                sb.Append("<b>6DoF</b>  <color=").Append(col).Append('>').Append(st).Append("</color>");
                if (connection != null && connection.HasSnapshot)
                {
                    var s = connection.Snapshot;
                    sb.Append("   #").Append(s.controllerId).Append("  pos ").Append(s.positionValid ? "valid" : "invalid")
                      .Append("  ori ").Append(s.HasOrientation ? "valid" : "invalid").Append("  optical ").Append(s.isTracking ? "seen" : "not seen");
                }
                sb.Append('\n');
                if (provider.HasFilteredPose)
                {
                    var e = provider.FilteredRotation.eulerAngles;
                    sb.Append("controller  local ").Append(V(provider.LocalPosition)).Append(" m   world ").Append(V(provider.FilteredPosition)).Append('\n');
                    sb.Append("orientation (debug euler) ").Append(e.x.ToString("F0")).Append(", ").Append(e.y.ToString("F0")).Append(", ").Append(e.z.ToString("F0")).Append('\n');
                    sb.Append("nozzle  ").Append(V(provider.NozzlePosition)).Append("   dir ").Append(V(provider.NozzleDirection)).Append('\n');
                }
                else sb.Append("controller  no valid pose\n");
            }
            if (sprayController != null && sprayController.PhysicalMode)
            {
                if (sprayController.HasAim)
                {
                    var h = sprayController.LastHit;
                    sb.Append("<b>Hit</b>  ").Append(h.surface != null ? h.surface.name : "-").Append(' ').Append(V(h.point))
                      .Append("  UV ").Append(h.uv.x.ToString("F3")).Append(", ").Append(h.uv.y.ToString("F3")).Append('\n');
                    sb.Append("distance ").Append((sprayController.LastDistance * 100f).ToString("F1")).Append(" cm   incidence ")
                      .Append(sprayController.LastIncidenceDegrees.ToString("F0")).Append("°   elongation ").Append(sprayController.LastElongation.ToString("F2"))
                      .Append("   radius ").Append((sprayController.LastRadius * 100f).ToString("F1")).Append(" cm   deposition ×")
                      .Append(sprayController.LastAmountScale.ToString("F2")).Append('\n');
                }
                else sb.Append("<b>Hit</b>  ray misses the canvas (no paint)\n");
            }
            else if (rayVisualizer != null && rayVisualizer.HasHit)
            {
                sb.Append("<b>Hit</b>  ").Append(rayVisualizer.Hit.collider.name).Append(' ').Append(V(rayVisualizer.Hit.point))
                  .Append("  UV ").Append(rayVisualizer.Hit.textureCoord.x.ToString("F3")).Append(", ").Append(rayVisualizer.Hit.textureCoord.y.ToString("F3")).Append('\n');
                sb.Append("distance ").Append((rayVisualizer.Distance * 100f).ToString("F1")).Append(" cm   incidence ")
                  .Append(rayVisualizer.IncidenceDegrees.ToString("F0")).Append("°   radius ").Append((rayVisualizer.Radius * 100f).ToString("F1"))
                  .Append(" cm   deposition ×").Append(rayVisualizer.DepositionScale.ToString("F2")).Append('\n');
            }
            if (connection != null && connection.HasSnapshot)
            {
                var s = connection.Snapshot;
                sb.Append("<b>Stream</b>  ").Append(s.sampleRate.ToString("F0")).Append(" Hz   age ")
                  .Append(float.IsInfinity(connection.SampleAgeMs) ? "-" : connection.SampleAgeMs.ToString("F0")).Append(" ms\n");
            }
            if (diagnostics != null)
            {
                sb.Append("<b>Quality</b> (local estimate, not hardware confidence) ").Append(diagnostics.LocalQualityEstimate.ToString("F2"))
                  .Append("   jitter ").Append(diagnostics.PositionJitterMm.ToString("F1")).Append(" mm / ").Append(diagnostics.RotationJitterDeg.ToString("F2")).Append("°\n");
                sb.Append("samples valid ").Append(diagnostics.ValidSamples).Append(" / invalid ").Append(diagnostics.InvalidSamples)
                  .Append("   dropouts ").Append(diagnostics.Dropouts);
                if (provider != null) sb.Append("   losses ").Append(provider.TrackingLossCount).Append("   rejected jumps ").Append(provider.RejectedJumps);
                if (diagnostics.LastLossTime >= 0f) sb.Append("   last loss ").Append((Time.unscaledTime - diagnostics.LastLossTime).ToString("F1")).Append(" s ago");
                sb.Append('\n');
                if (diagnostics.CoverageRunning || diagnostics.CoverageVisitedVoxels > 0)
                    sb.Append("coverage  visited ").Append(diagnostics.CoverageVisitedVoxels).Append(" voxels, valid in ").Append(diagnostics.CoverageValidVoxels).Append('\n');
            }
            if (configBinder != null && !string.IsNullOrEmpty(configBinder.LastMessage)) sb.Append("<color=#9a9aa5>").Append(configBinder.LastMessage).Append("</color>\n");
            if (!string.IsNullOrEmpty(note)) sb.Append("<color=#9a9aa5>").Append(note).Append("</color>");
            status.text = sb.ToString();
        }

        static string V(Vector3 v) => $"({v.x:F2}, {v.y:F2}, {v.z:F2})";
    }
}
