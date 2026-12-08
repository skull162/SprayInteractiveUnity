using UnityEngine;
using UnityEngine.InputSystem;
using Graffiti.PSMove;
using Graffiti.Tracking;

namespace Graffiti
{
    public enum SprayInputMode
    {
        Mouse,
        PSMove,
        /// <summary>PS Move (3DoF) while it streams valid data, otherwise mouse.</summary>
        Automatic,
        /// <summary>V0.3 true 6DoF: optical position + orientation, physical nozzle ray. Never falls back automatically.</summary>
        PSMove6DoF
    }

    /// <summary>
    /// Chooses which device drives the <see cref="SprayController"/>. Every switch ends the current
    /// stroke and requires a fresh trigger / button press on the new device, so no accidental line is
    /// painted; artwork, brush settings and colour are preserved.
    /// </summary>
    [DefaultExecutionOrder(-110)]
    public class SprayInputRouter : MonoBehaviour
    {
        public SprayController controller;
        public MouseSprayInputProvider mouse;
        public PSMoveInputProvider psMove;
        [Tooltip("V0.3 6DoF provider (optional; without it the PS Move 6DoF mode is skipped).")]
        public PSMove6DoFInputProvider psMove6DoF;
        public PSMoveConnectionManager connection;
        public SprayInputMode mode = SprayInputMode.Automatic;
        [Tooltip("Automatic mode: PS Move must be unusable this long before falling back to the mouse.")]
        [Range(0f, 5f)] public float fallbackDelay = 1f;
        [Tooltip("Cycles Mouse / PS Move / Automatic.")]
        public Key cycleModeKey = Key.I;
        [Tooltip("If PS Move 6DoF is selected but PSMoveServiceEx reports no tracking cameras, switch once to PS Move 3DoF " +
                 "(never during a stroke). Selecting 6DoF again afterwards is respected.")]
        public bool fallbackTo3DoFWithoutCameras = true;

        bool fallbackDone;

        /// <summary>Last message for the user (e.g. why the mode changed). Empty when there is nothing to report.</summary>
        public string Notice { get; private set; } = "";

        ISprayInputProvider current;
        float unusableSince = -1f;

        public ISprayInputProvider Current => current;
        public string ActiveSourceName => ReferenceEquals(current, psMove6DoF) ? "PS Move 6DoF" :
                                          ReferenceEquals(current, psMove) ? "PS Move 3DoF" :
                                          ReferenceEquals(current, mouse) ? "Mouse" : "None";
        public int SwitchCount { get; private set; }

        void OnEnable()
        {
            if (psMove != null) psMove.ActionTriggered += OnControllerAction;
            if (psMove6DoF != null) psMove6DoF.ActionTriggered += OnControllerAction;
        }

        void OnDisable()
        {
            if (psMove != null) psMove.ActionTriggered -= OnControllerAction;
            if (psMove6DoF != null) psMove6DoF.ActionTriggered -= OnControllerAction;
        }

        void OnControllerAction(PSMoveAction action)
        {
            if (action == PSMoveAction.CycleInputMode) CycleControllerMode();
        }

        /// <summary>6DoF is offered only when it can work: optical trackers reported by the service (or the simulator).</summary>
        public bool SixDoFAvailable => psMove6DoF != null && connection != null && (connection.IsSimulated || connection.Info.trackerCount > 0);

        /// <summary>SELECT on the PS Move: PS Move 3DoF -> PS Move 6DoF (only with tracking cameras) -> Mouse -> PS Move 3DoF.</summary>
        public void CycleControllerMode()
        {
            SprayInputMode next;
            switch (mode)
            {
                case SprayInputMode.PSMove: next = SixDoFAvailable ? SprayInputMode.PSMove6DoF : SprayInputMode.Mouse; break;
                case SprayInputMode.PSMove6DoF: next = SprayInputMode.Mouse; break;
                default: next = SprayInputMode.PSMove; break;
            }
            fallbackDone = true; // an explicit choice is never overridden by the automatic fallback
            Notice = "Input mode: " + next + (next == SprayInputMode.Mouse && !SixDoFAvailable && psMove6DoF != null
                ? "   (6DoF skipped: no tracking cameras)" : "");
            SetMode(next);
        }

        void Start()
        {
            Apply(Desired(), force: true);
        }

        public void SetMode(SprayInputMode m)
        {
            mode = m;
            Apply(Desired(), force: false);
        }

        /// <summary>Mouse -> PS Move 3DoF -> Automatic -> PS Move 6DoF (when a 6DoF provider exists).</summary>
        public void CycleMode()
        {
            int count = psMove6DoF != null ? 4 : 3;
            SetMode((SprayInputMode)(((int)mode + 1) % count));
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && !GraffitiUIKit.TextInputFocused && cycleModeKey != Key.None && kb[cycleModeKey].wasPressedThisFrame)
            {
                fallbackDone = true;
                CycleMode();
            }

            // No tracking cameras at all -> 6DoF can never paint here. Fall back once, never mid-stroke.
            if (fallbackTo3DoFWithoutCameras && !fallbackDone && mode == SprayInputMode.PSMove6DoF && psMove6DoF != null &&
                psMove6DoF.State == SixDoFTrackingState.ConnectedWithoutOpticalTracking && connection != null &&
                !connection.IsSimulated && connection.Info.trackerCount == 0 && (controller == null || !controller.IsSpraying))
            {
                fallbackDone = true;
                Notice = "No tracking cameras reported by PSMoveServiceEx - 6DoF needs 2+ calibrated PS3 Eye cameras. " +
                         "Switched to PS Move 3DoF: point at the wall and press MOVE to recenter. (SELECT changes mode.)";
                Debug.Log("[Input] " + Notice);
                SetMode(SprayInputMode.PSMove);
            }
            Apply(Desired(), force: false);
        }

        ISprayInputProvider Desired()
        {
            switch (mode)
            {
                case SprayInputMode.Mouse: return mouse;
                case SprayInputMode.PSMove: return psMove;
                case SprayInputMode.PSMove6DoF: return psMove6DoF != null ? (ISprayInputProvider)psMove6DoF : psMove;
            }

            bool usable = connection != null && connection.IsUsable;
            if (usable)
            {
                unusableSince = -1f;
                return psMove;
            }
            if (!ReferenceEquals(current, psMove)) return mouse;
            if (unusableSince < 0f) unusableSince = Time.unscaledTime;
            return Time.unscaledTime - unusableSince >= fallbackDelay ? (ISprayInputProvider)mouse : psMove;
        }

        void Apply(ISprayInputProvider desired, bool force)
        {
            if (desired == null || controller == null) return;
            if (!force && desired == current) return;
            current = desired;
            SwitchCount++;
            // Exactly one PS Move provider handles controller buttons (both read the same snapshot).
            bool sixActive = ReferenceEquals(desired, psMove6DoF) || (psMove6DoF != null && mode == SprayInputMode.PSMove6DoF);
            if (psMove6DoF != null) psMove6DoF.handleButtons = sixActive;
            if (psMove != null) psMove.handleButtons = !sixActive;
            controller.SetPrimaryProvider(desired);
            (desired as IFreshActivation)?.RequireFreshActivation();
        }
    }
}
