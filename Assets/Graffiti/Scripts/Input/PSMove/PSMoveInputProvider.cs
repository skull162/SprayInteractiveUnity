using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Graffiti.PSMove
{
    /// <summary>
    /// V0.2 PS Move input: 3DoF orientation aiming from a virtual nozzle origin (no position tracking).
    /// Translates controller samples into the existing <see cref="SprayInputState"/>, so the V0.1
    /// spray pipeline and paint engine are used unchanged. Trigger pressure scales emission.
    /// </summary>
    [DefaultExecutionOrder(-120)]
    public class PSMoveInputProvider : MonoBehaviour, ISprayInputProvider, IVirtualDistanceProvider, IFreshActivation
    {
        public PSMoveConnectionManager connection;
        public GraffitiManager manager;
        [Tooltip("Camera whose view defines the aimable area (and the virtual nozzle origin unless overridden).")]
        public Camera aimCamera;
        [Tooltip("Optional virtual nozzle origin. Empty = the aim camera position.")]
        public Transform nozzleOrigin;
        [Tooltip("Optional canvas: recenter aligns the aim with its centre and the aim range spans exactly its bounds. Empty = camera view.")]
        public PaintableSurface canvasTarget;
        [Tooltip("Aim range reaches slightly past the canvas edges so corners are comfortably paintable.")]
        [Range(1f, 1.3f)] public float canvasOverscan = 1.02f;

        public PSMoveOrientationProcessor orientation = new PSMoveOrientationProcessor();
        public PSMoveTriggerProcessor trigger = new PSMoveTriggerProcessor();
        public PSMoveButtonMapper buttons = new PSMoveButtonMapper();

        [Tooltip("Virtual nozzle-to-surface distance (metres) used by the V0.1 distance model.")]
        [SerializeField] float virtualDistance = 0.3f;
        [Tooltip("Brush size multiplier per Circle / Cross press.")]
        public float sizeStep = 1.15f;
        [Tooltip("When false, controller buttons are handled by another PS Move provider (set by the router).")]
        public bool handleButtons = true;
        [Tooltip("Keyboard fallback for recentering.")]
        public Key recenterKey = Key.Space;

        public event Action<PSMoveAction> ActionTriggered;

        int seenEpoch = -1;
        Action<PSMoveAction> actionHandler;
        bool usable;

        public string ProviderName => connection != null && connection.IsSimulated ? "PS Move (SIMULATED)" : "PS Move";
        public bool IsAvailable => connection != null;
        public bool Usable => usable;
        public Ray AimRay { get; private set; }
        public Vector3 AimDirection { get; private set; } = Vector3.forward;
        public PSMoveAction LastAction { get; private set; }
        public float LastActionTime { get; private set; } = -1f;

        public float VirtualDistance
        {
            get => virtualDistance;
            set => virtualDistance = value;
        }

        void Awake()
        {
            actionHandler = HandleAction;
            if (connection == null) connection = GetComponent<PSMoveConnectionManager>();
            if (manager == null) manager = GraffitiManager.Instance;
            if (aimCamera == null) aimCamera = Camera.main;
            if (manager != null) virtualDistance = manager.nozzle.ClampDistance(virtualDistance);
        }

        public void RequireFreshActivation()
        {
            trigger.RequireRelease();
        }

        public void Recenter()
        {
            orientation.Recenter();
        }

        void Update()
        {
            if (manager == null) manager = GraffitiManager.Instance;
            if (aimCamera == null) aimCamera = Camera.main;
            var kb = Keyboard.current;
            if (kb != null && recenterKey != Key.None && kb[recenterKey].wasPressedThisFrame) Recenter();

            if (connection == null)
            {
                usable = false;
                trigger.Reset();
                return;
            }

            if (connection.ConnectionEpoch != seenEpoch)
            {
                // (Re)connected: forget filter history and demand a fresh trigger press.
                seenEpoch = connection.ConnectionEpoch;
                orientation.ResetFilter();
                trigger.RequireRelease();
            }

            ref readonly var s = ref connection.Snapshot;
            usable = connection.IsUsable;
            if (usable && orientation.TryConvert(s.rawW, s.rawX, s.rawY, s.rawZ, out var q))
            {
                orientation.Filter(q, Time.unscaledDeltaTime);
                ComputeAim();
            }
            else
            {
                usable = false;
            }

            if (handleButtons && connection.HasSnapshot && s.connected)
                buttons.Process(s.buttons, connection.ConsumePressed(), Time.unscaledDeltaTime, actionHandler);
            else
                buttons.Process(PSMoveButtons.None, PSMoveButtons.None, 0f, actionHandler);

            trigger.Process(usable ? s.triggerRaw : (byte)0, usable);
        }

        void ComputeAim()
        {
            if (aimCamera == null) return;
            Vector3 origin = nozzleOrigin != null ? nozzleOrigin.position : aimCamera.transform.position;
            Quaternion anchor = aimCamera.transform.rotation;
            float tanY = Mathf.Tan(aimCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float tanX = tanY * aimCamera.aspect;
            var r = canvasTarget != null ? canvasTarget.GetComponent<Renderer>() : null;
            if (r != null)
            {
                // Centre the aim on the canvas and let +-1 normalized aim reach exactly its edges.
                var b = r.bounds;
                anchor = Quaternion.LookRotation(b.center - origin, aimCamera.transform.up);
                Quaternion inv = Quaternion.Inverse(anchor);
                float mx = 0f, my = 0f;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    Vector3 l = inv * (corner - origin);
                    if (l.z <= 1e-3f) continue;
                    mx = Mathf.Max(mx, Mathf.Abs(l.x / l.z));
                    my = Mathf.Max(my, Mathf.Abs(l.y / l.z));
                }
                if (mx > 0f && my > 0f)
                {
                    tanX = mx * canvasOverscan;
                    tanY = my * canvasOverscan;
                }
            }
            AimDirection = orientation.ComputeAimDirection(anchor, tanX, tanY);
            AimRay = new Ray(origin, AimDirection);
        }

        void HandleAction(PSMoveAction action)
        {
            LastAction = action;
            LastActionTime = Time.unscaledTime;
            switch (action)
            {
                case PSMoveAction.Recenter:
                    Recenter();
                    break;
                case PSMoveAction.NextColor:
                case PSMoveAction.PreviousColor:
                    if (manager != null && manager.palette != null && manager.palette.Length > 0)
                    {
                        int i = PaletteIndex();
                        int n = manager.palette.Length;
                        i = action == PSMoveAction.NextColor ? (i + 1) % n : (i - 1 + n) % n;
                        manager.SelectPaletteColor(i);
                    }
                    break;
                case PSMoveAction.IncreaseBrushSize:
                case PSMoveAction.DecreaseBrushSize:
                    if (manager != null)
                    {
                        float f = action == PSMoveAction.IncreaseBrushSize ? sizeStep : 1f / sizeStep;
                        manager.brush.brushSize = Mathf.Clamp(manager.brush.brushSize * f, 0.01f, 0.6f);
                        manager.NotifySettingsChanged();
                    }
                    break;
                case PSMoveAction.ToggleSettings:
                    if (manager != null) manager.SetUIVisible(!manager.UIVisible);
                    break;
                case PSMoveAction.ClearCanvas:
                    if (manager != null) manager.ClearCanvas();
                    break;
                case PSMoveAction.NextPreset:
                    if (manager != null && manager.presets != null && manager.presets.Length > 0)
                        manager.ApplyPreset((manager.activePreset + 1) % manager.presets.Length);
                    break;
            }
            ActionTriggered?.Invoke(action);
        }

        int PaletteIndex()
        {
            var c = manager.CurrentColor;
            for (int i = 0; i < manager.palette.Length; i++)
            {
                var p = manager.palette[i];
                if (Mathf.Abs(p.r - c.r) + Mathf.Abs(p.g - c.g) + Mathf.Abs(p.b - c.b) < 0.01f) return i;
            }
            return -1;
        }

        public SprayInputState ReadState(Camera camera, SprayNozzleSettings nozzle)
        {
            if (!usable || aimCamera == null) return SprayInputState.Invalid;
            virtualDistance = nozzle.ClampDistance(virtualDistance);
            Vector3 screen = aimCamera.WorldToScreenPoint(AimRay.origin + AimDirection);
            return new SprayInputState
            {
                valid = true,
                blockedByUI = false,
                hasScreenPosition = screen.z > 0f,
                screenPosition = screen,
                aimRay = AimRay,
                nozzlePosition = AimRay.origin,
                nozzleRotation = Quaternion.LookRotation(AimDirection),
                virtualNozzle = true,
                trigger = trigger.Active,
                pressure = trigger.Pressure,
                sprayDistance = virtualDistance
            };
        }
    }
}
