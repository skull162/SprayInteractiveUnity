using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Graffiti.PSMove;

namespace Graffiti
{
    /// <summary>
    /// Collapsible PS Move panel: input source selection, recenter, link status, live controller data,
    /// trigger / button indicators and aim settings. Hidden together with the rest of the UI (H).
    /// Data from the simulated backend is always labelled SIMULATED.
    /// </summary>
    [RequireComponent(typeof(Canvas))]
    public class PSMoveDiagnosticsPanel : MonoBehaviour
    {
        public GraffitiManager manager;
        public SprayController controller;
        public SprayInputRouter router;
        public PSMoveConnectionManager connection;
        public PSMoveInputProvider provider;
        public bool startExpanded = true;
        [Tooltip("Show input-mode buttons (off in the diagnostics scene, which has no painting).")]
        public bool showInputModes = true;
        public Key toggleKey = Key.F4;
        public Vector2 anchor = new Vector2(1, 1);
        public Vector2 position = new Vector2(-16, -16);

        static readonly string[] ButtonNames = { "△", "○", "✕", "□", "SEL", "START", "PS", "MOVE", "T" };
        static readonly PSMoveButtons[] ButtonFlags =
        {
            PSMoveButtons.Triangle, PSMoveButtons.Circle, PSMoveButtons.Cross, PSMoveButtons.Square, PSMoveButtons.Select,
            PSMoveButtons.Start, PSMoveButtons.PS, PSMoveButtons.Move, PSMoveButtons.Trigger
        };

        readonly GraffitiUIKit kit = new GraffitiUIKit();
        readonly StringBuilder sb = new StringBuilder(2048);
        GameObject root;
        GameObject body;
        Text header;
        Text simulatedBanner;
        Text status;
        Text triggerText;
        Image triggerBar;
        Image pressureBar;
        readonly Image[] buttonImages = new Image[9];
        readonly Image[] modeButtons = new Image[3];
        Text backendButtonText;
        bool expanded;
        bool panelVisible = true;
        float nextText;

        public bool Expanded => expanded;

        void Awake()
        {
            if (manager == null) manager = GraffitiManager.Instance;
            expanded = startExpanded;
            Build();
        }

        void OnEnable()
        {
            if (manager != null) manager.UIVisibilityChanged += OnUIVisibility;
            if (provider != null) provider.ActionTriggered += OnAction;
        }

        void OnDisable()
        {
            if (manager != null) manager.UIVisibilityChanged -= OnUIVisibility;
            if (provider != null) provider.ActionTriggered -= OnAction;
        }

        void Start()
        {
            kit.Refresh();
            ApplyVisibility();
        }

        void OnUIVisibility(bool visible) => ApplyVisibility();

        void OnAction(PSMoveAction action)
        {
            if (action == PSMoveAction.ToggleDiagnostics) TogglePanel();
        }

        public void TogglePanel()
        {
            panelVisible = !panelVisible;
            ApplyVisibility();
        }

        void ApplyVisibility()
        {
            bool uiVisible = manager == null || manager.UIVisible;
            if (root != null) root.SetActive(uiVisible && panelVisible);
            if (body != null) body.SetActive(expanded);
        }

        void Build()
        {
            var existing = transform.Find("PSMovePanel");
            if (existing != null) Destroy(existing.gameObject);

            var panel = kit.Panel(transform, "PSMovePanel", anchor, anchor, position, 390);
            root = panel.gameObject;

            var top = kit.Row(panel, 26);
            header = kit.Label(top, "PS MOVE  ·  V0.2 orientation aiming", 15, FontStyle.Bold, GraffitiUIKit.AccentColor, 26);
            header.GetComponent<LayoutElement>().flexibleWidth = 1;
            var collapse = kit.Button(top, expanded ? "▾" : "▸", () => { }, 14, 0f);
            collapse.GetComponent<LayoutElement>().preferredWidth = 30;
            var collapseText = collapse.GetComponentInChildren<Text>();
            collapse.onClick.AddListener(() =>
            {
                expanded = !expanded;
                collapseText.text = expanded ? "▾" : "▸";
                ApplyVisibility();
            });

            simulatedBanner = kit.Label(panel, "", 13, FontStyle.Bold, GraffitiUIKit.Warn, 18);

            body = kit.Group(panel, "Body").gameObject;
            var b = body.transform;

            if (showInputModes && router != null)
            {
                var modes = kit.Row(b, 26);
                var ml = kit.Label(modes, "Input", 12, FontStyle.Normal, GraffitiUIKit.DimText, 26);
                ml.GetComponent<LayoutElement>().preferredWidth = 46;
                modeButtons[0] = kit.Button(modes, "Mouse", () => router.SetMode(SprayInputMode.Mouse)).GetComponent<Image>();
                modeButtons[1] = kit.Button(modes, "PS Move", () => router.SetMode(SprayInputMode.PSMove)).GetComponent<Image>();
                modeButtons[2] = kit.Button(modes, "Auto", () => router.SetMode(SprayInputMode.Automatic)).GetComponent<Image>();
            }

            var actions = kit.Row(b, 26);
            kit.Button(actions, "RECENTER (Space / Move)", () => provider?.Recenter(), 11, 1.6f);
            var backend = kit.Button(actions, "Hardware", ToggleBackend, 11);
            backendButtonText = backend.GetComponentInChildren<Text>();
            kit.Button(actions, "Reconnect", () => connection?.StartBackend(), 11);

            status = kit.Label(b, "", 11, FontStyle.Normal, GraffitiUIKit.TextColor, 300);
            status.alignment = TextAnchor.UpperLeft;

            var trigRow = kit.Row(b, 14);
            var tl = kit.Label(trigRow, "Trigger", 11, FontStyle.Normal, GraffitiUIKit.DimText, 14);
            tl.GetComponent<LayoutElement>().preferredWidth = 60;
            triggerBar = kit.Bar(trigRow, 12, new Color(0.4f, 0.75f, 1f));
            var presRow = kit.Row(b, 14);
            var pl = kit.Label(presRow, "Pressure", 11, FontStyle.Normal, GraffitiUIKit.DimText, 14);
            pl.GetComponent<LayoutElement>().preferredWidth = 60;
            pressureBar = kit.Bar(presRow, 12, GraffitiUIKit.AccentColor);
            triggerText = kit.Label(b, "", 11, FontStyle.Normal, GraffitiUIKit.TextColor, 16);

            var buttonsRow = kit.Row(b, 20);
            for (int i = 0; i < ButtonNames.Length; i++)
            {
                var go = new GameObject("Btn " + ButtonNames[i], typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                go.transform.SetParent(buttonsRow, false);
                go.GetComponent<LayoutElement>().flexibleWidth = 1;
                buttonImages[i] = go.GetComponent<Image>();
                buttonImages[i].color = GraffitiUIKit.ControlColor;
                var t = kit.Label(go.transform, ButtonNames[i], 10, FontStyle.Bold, GraffitiUIKit.TextColor, 20);
                t.alignment = TextAnchor.MiddleCenter;
                GraffitiUIKit.Stretch(t.rectTransform);
            }

            if (provider != null)
            {
                kit.Label(b, "AIM SETTINGS", 11, FontStyle.Bold, GraffitiUIKit.AccentColor, 16);
                var o = provider.orientation;
                kit.Slider(b, "Aim range X (°)", 5, 90, () => o.aimRangeX, v => o.aimRangeX = v, "F0");
                kit.Slider(b, "Aim range Y (°)", 5, 90, () => o.aimRangeY, v => o.aimRangeY = v, "F0");
                kit.Slider(b, "Sensitivity X", 0.1f, 4, () => o.sensitivityX, v => o.sensitivityX = v, "F2");
                kit.Slider(b, "Sensitivity Y", 0.1f, 4, () => o.sensitivityY, v => o.sensitivityY = v, "F2");
                kit.Slider(b, "Smoothing", 0, 1, () => o.smoothingStrength, v => o.smoothingStrength = v, "F2");
                kit.Slider(b, "Dead zone (°)", 0, 5, () => o.deadZoneDegrees, v => o.deadZoneDegrees = v, "F1");
                var smoothRow = kit.Row(b, 22);
                foreach (PSMoveSmoothingMode mode in System.Enum.GetValues(typeof(PSMoveSmoothingMode)))
                {
                    var m = mode;
                    kit.Button(smoothRow, m.ToString(), () => { o.smoothing = m; }, 11);
                }
                kit.Toggle(b, "Invert X", () => o.invertX, v => o.invertX = v);
                kit.Toggle(b, "Invert Y", () => o.invertY, v => o.invertY = v);
                kit.Toggle(b, "Binary trigger (ignore analog pressure)", () => provider.trigger.binaryMode, v => provider.trigger.binaryMode = v);
            }
        }

        void ToggleBackend()
        {
            if (connection == null) return;
            connection.SetBackend(connection.backend == PSMoveBackendType.PSMoveService ? PSMoveBackendType.Simulated : PSMoveBackendType.PSMoveService);
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && toggleKey != Key.None && kb[toggleKey].wasPressedThisFrame) TogglePanel();
            if (root == null || !root.activeSelf || connection == null) return;

            ref readonly var s = ref connection.Snapshot;
            bool has = connection.HasSnapshot;
            bool simulated = connection.IsSimulated;

            simulatedBanner.text = simulated ? "SIMULATED CONTROLLER — not hardware data" : "";
            if (backendButtonText != null) backendButtonText.text = simulated ? "Simulated" : "Hardware";

            if (router != null)
            {
                for (int i = 0; i < 3; i++)
                    if (modeButtons[i] != null)
                        modeButtons[i].color = (int)router.mode == i ? GraffitiUIKit.AccentColor : GraffitiUIKit.ControlColor;
            }

            var held = has ? s.buttons : PSMoveButtons.None;
            for (int i = 0; i < ButtonFlags.Length; i++)
                buttonImages[i].color = (held & ButtonFlags[i]) != 0 ? GraffitiUIKit.Good : GraffitiUIKit.ControlColor;

            float raw = has ? s.TriggerNormalized : 0f;
            triggerBar.fillAmount = raw;
            pressureBar.fillAmount = provider != null ? provider.trigger.Pressure : 0f;

            if (Time.unscaledTime < nextText) return;
            nextText = Time.unscaledTime + 0.1f;

            if (provider != null)
            {
                var t = provider.trigger;
                triggerText.text = $"raw {(has ? s.triggerRaw : 0),3}/255   normalized {t.Normalized:F2}   pressure {t.Pressure:F2}   " +
                                   (t.WaitingForRelease ? "<color=#ffbf1a>release trigger to arm</color>" : t.Active ? "<color=#33e673>SPRAY</color>" : "idle");
            }

            var info = connection.Info;
            var st = connection.State;
            sb.Clear();
            sb.Append("<b>Input</b>  ").Append(router != null ? router.ActiveSourceName : "-");
            if (router != null) sb.Append("   (mode ").Append(router.mode).Append(')');
            sb.Append('\n');
            sb.Append("<b>Link</b>  <color=").Append(StateColor(st)).Append('>').Append(st).Append("</color>   ")
              .Append(info.serviceAddress).Append(':').Append(info.servicePort);
            if (!string.IsNullOrEmpty(info.serviceVersion)) sb.Append("   service ").Append(info.serviceVersion);
            sb.Append('\n');
            sb.Append("<b>Controllers</b>  ").Append(string.IsNullOrEmpty(info.controllerListText) ? "-" : info.controllerListText).Append('\n');
            if (has)
            {
                sb.Append("<b>Active</b>  #").Append(s.controllerId).Append("  ").Append(info.controllerModel)
                  .Append("  ").Append(info.controllerSerial).Append("  ").Append(s.connectionType)
                  .Append("  battery ").Append(s.BatteryText).Append('\n');
                sb.Append("<b>Stream</b>  ").Append(s.sampleRate.ToString("F0")).Append(" Hz   age ")
                  .Append(float.IsInfinity(connection.SampleAgeMs) ? "-" : connection.SampleAgeMs.ToString("F0")).Append(" ms   seq ").Append(s.sequence)
                  .Append("   optical tracking ").Append(s.isTracking ? "yes" : "no").Append("   position n/a (3DoF)\n");
                sb.Append("<b>Orientation</b>  ").Append(s.HasOrientation ? "<color=#33e673>valid</color>" : "<color=#ff4040>INVALID</color>").Append('\n');
                sb.Append("raw  (w,x,y,z)  ").Append(s.rawW.ToString("F3")).Append(", ").Append(s.rawX.ToString("F3")).Append(", ")
                  .Append(s.rawY.ToString("F3")).Append(", ").Append(s.rawZ.ToString("F3")).Append('\n');
            }
            else
            {
                sb.Append("<b>Active</b>  no controller data\n");
            }

            if (provider != null)
            {
                var o = provider.orientation;
                var q = o.RawConverted;
                var e = q.eulerAngles;
                sb.Append("unity (x,y,z,w)  ").Append(q.x.ToString("F3")).Append(", ").Append(q.y.ToString("F3")).Append(", ")
                  .Append(q.z.ToString("F3")).Append(", ").Append(q.w.ToString("F3")).Append('\n');
                sb.Append("euler (debug only)  ").Append(e.x.ToString("F0")).Append(", ").Append(e.y.ToString("F0")).Append(", ").Append(e.z.ToString("F0")).Append('\n');
                sb.Append("forward ").Append(Vec(o.Forward)).Append("   up ").Append(Vec(o.Up)).Append('\n');
                sb.Append("rel yaw/pitch ").Append(o.RelativeYawPitch.x.ToString("F1")).Append("° / ").Append(o.RelativeYawPitch.y.ToString("F1"))
                  .Append("°   aim ").Append(o.NormalizedAim.x.ToString("F2")).Append(", ").Append(o.NormalizedAim.y.ToString("F2"))
                  .Append("   ω ").Append(o.AngularSpeed.ToString("F0")).Append("°/s\n");
                if (provider.buttons.HoldingAction != PSMoveAction.None)
                    sb.Append("<color=#ffbf1a>holding ").Append(provider.buttons.HoldingAction).Append("  ")
                      .Append((provider.buttons.HoldProgress * 100f).ToString("F0")).Append(" %</color>\n");
                if (provider.LastActionTime >= 0f)
                    sb.Append("last button action  ").Append(provider.LastAction).Append(" (").Append((Time.unscaledTime - provider.LastActionTime).ToString("F1")).Append(" s ago)\n");
            }

            if (controller != null)
            {
                if (controller.HasAim)
                {
                    var h = controller.LastHit;
                    sb.Append("<b>Aim hit</b>  ").Append(h.surface != null ? h.surface.name : "-").Append("  ").Append(Vec(h.point))
                      .Append("  UV ").Append(h.uv.x.ToString("F3")).Append(", ").Append(h.uv.y.ToString("F3")).Append('\n');
                }
                else sb.Append("<b>Aim hit</b>  off canvas (no paint)\n");
                sb.Append("<b>Spray</b>  ").Append(controller.Status).Append('\n');
            }
            if (manager != null) sb.Append("<b>Colour</b>  #").Append(ColorUtility.ToHtmlStringRGB(manager.CurrentColor))
                                  .Append("   brush ").Append(manager.brush.brushSize.ToString("F3")).Append(" m\n");
            sb.Append("<b>LED</b>  ").Append(connection.LedRequest.ToString()).Append('\n');
            if (router != null && !string.IsNullOrEmpty(router.Notice)) sb.Append("<color=#ffbf1a>").Append(router.Notice).Append("</color>\n");
            if (!string.IsNullOrEmpty(info.lastError)) sb.Append("<b>Last error</b>  <color=#ffbf1a>").Append(info.lastError).Append("</color>");
            status.text = sb.ToString();
        }

        static string Vec(Vector3 v) => $"({v.x:F2}, {v.y:F2}, {v.z:F2})";

        static string StateColor(PSMoveLinkState s)
        {
            switch (s)
            {
                case PSMoveLinkState.Streaming: return "#33e673";
                case PSMoveLinkState.Connected:
                case PSMoveLinkState.Connecting:
                case PSMoveLinkState.Reconnecting:
                case PSMoveLinkState.DataStale: return "#ffbf1a";
                default: return "#ff4040";
            }
        }
    }
}
