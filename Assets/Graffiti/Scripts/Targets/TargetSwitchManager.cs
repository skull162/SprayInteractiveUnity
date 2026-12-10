using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using Graffiti.Calibration;

namespace Graffiti.Targets
{
    /// <summary>
    /// Switches the active paint target (Wall / Train / Plane) with a transition:
    ///   1. painting suspended, stroke ended, spray particles stop, a fresh trigger press is required
    ///   2. ink curtain covers the view
    ///   3. behind the curtain: old target hidden, new target shown, camera framed, clear scope moved to the new target
    ///   4. curtain drains away, painting resumes (after a fresh trigger press)
    /// Requests during a transition, a melt clear or an active calibration wizard are refused.
    /// Every target keeps its own paint buffers; Clear / melt affect the active target only.
    /// </summary>
    [DefaultExecutionOrder(-85)]
    public class TargetSwitchManager : MonoBehaviour
    {
        public static TargetSwitchManager Instance { get; private set; }

        public GraffitiManager manager;
        public SprayController sprayController;
        public DisplayConfigurationManager display;
        public CalibrationWizard calibrationWizard;
        public TargetTransitionController transition;
        public PaintTarget[] targets = new PaintTarget[0];
        public TargetKind startTarget = TargetKind.Wall;
        [Tooltip("Clear Canvas (button, C / Delete, PS Move PS-hold) clears only the active target.")]
        public bool clearActiveTargetOnly = true;

        [Header("Keys")]
        public Key wallKey = Key.F9;
        public Key trainKey = Key.F10;
        public Key planeKey = Key.F11;

        public PaintTarget Active { get; private set; }
        public bool IsSwitching { get; private set; }
        public TargetKind PendingTarget { get; private set; }
        public string Notice { get; private set; } = "";
        public int SwitchCount { get; private set; }
        public float LastSwitchSeconds { get; private set; }
        public event Action<PaintTarget> TargetChanged;
        public event Action<TargetKind> SwitchStarted;

        CanvasOutputMode wallOutputMode = CanvasOutputMode.CanvasFit;
        Func<PaintableSurface, bool> scope;

        void Awake()
        {
            Instance = this;
            if (manager == null) manager = GraffitiManager.Instance;
            scope = InActiveScope;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (manager != null && manager.Engine != null && manager.Engine.SurfaceFilter == scope) manager.Engine.SurfaceFilter = null;
        }

        void Start()
        {
            if (display != null) wallOutputMode = display.outputMode;
            var first = Find(startTarget) ?? (targets.Length > 0 ? targets[0] : null);
            if (first != null) Activate(first);
        }

        public PaintTarget Find(TargetKind k)
        {
            foreach (var t in targets)
                if (t != null && t.kind == k) return t;
            return null;
        }

        /// <summary>Surfaces of the active target, plus any surface that belongs to no target (always in scope).</summary>
        bool InActiveScope(PaintableSurface s)
        {
            if (!clearActiveTargetOnly || Active == null) return true;
            if (Active.Owns(s)) return true;
            foreach (var t in targets)
                if (t != null && t.Owns(s)) return false;
            return true;
        }

        void LateUpdate()
        {
            // The engine is created in GraffitiManager.Awake; (re)install the clear scope if needed.
            if (manager != null && manager.Engine != null && manager.Engine.SurfaceFilter != scope) manager.Engine.SurfaceFilter = scope;
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null || GraffitiUIKit.TextInputFocused) return;
            if (wallKey != Key.None && kb[wallKey].wasPressedThisFrame) RequestTarget(TargetKind.Wall);
            if (trainKey != Key.None && kb[trainKey].wasPressedThisFrame) RequestTarget(TargetKind.Train);
            if (planeKey != Key.None && kb[planeKey].wasPressedThisFrame) RequestTarget(TargetKind.Plane);
        }

        /// <summary>Starts a transition to the target. Returns false when refused (see <see cref="Notice"/>).</summary>
        public bool RequestTarget(TargetKind kind)
        {
            var next = Find(kind);
            if (next == null) { Notice = PaintTarget.Label(kind) + " target is not in this scene"; return false; }
            if (IsSwitching) { Notice = "Switching in progress"; return false; }
            if (Active == next) { Notice = ""; return false; }
            if (manager != null && manager.IsClearing) { Notice = "Wait for the canvas clear to finish"; return false; }
            if (calibrationWizard != null && calibrationWizard.Active) { Notice = "Finish or cancel the calibration first"; return false; }
            StartCoroutine(Switch(next));
            return true;
        }

        IEnumerator Switch(PaintTarget next)
        {
            IsSwitching = true;
            PendingTarget = next.kind;
            Notice = "Switching to " + next.displayName;
            SwitchStarted?.Invoke(next.kind);
            float t0 = Time.realtimeSinceStartup;

            bool suspendedBefore = sprayController != null && sprayController.paintingSuspended;
            if (sprayController != null)
            {
                sprayController.paintingSuspended = true;   // no deposition, particles stop, stroke ends
                sprayController.RequireFreshTrigger();
            }
            manager?.Engine?.DiscardQueuedStamps();          // nothing sprayed in the request frame lands after it

            Color rim = manager != null ? manager.CurrentColor : Color.magenta;
            if (transition != null) yield return transition.Cover(rim, next.displayName);
            Activate(next);
            yield return null;                               // one frame with the new framing before revealing
            if (transition != null) yield return transition.Reveal();

            if (sprayController != null)
            {
                sprayController.paintingSuspended = suspendedBefore;
                sprayController.RequireFreshTrigger();      // a trigger held through the switch never paints
            }
            LastSwitchSeconds = Time.realtimeSinceStartup - t0;
            SwitchCount++;
            IsSwitching = false;
            Notice = "";
            TargetChanged?.Invoke(next);
        }

        /// <summary>Shows exactly one target and frames it. Used behind the curtain (and once at start without one).</summary>
        void Activate(PaintTarget next)
        {
            foreach (var t in targets)
                if (t != null) t.SetShown(t == next);
            Active = next;

            if (display != null)
            {
                if (next.useDisplayCanvasOutput)
                {
                    display.RestoreSceneCameraPose();
                    display.SetOutputMode(wallOutputMode);
                }
                else if (next.cameraAnchor != null)
                {
                    if (display.outputMode != CanvasOutputMode.SceneCamera) wallOutputMode = display.outputMode;
                    display.SetSceneCameraPose(next.cameraAnchor.position, next.cameraAnchor.rotation, next.cameraFieldOfView);
                    display.SetOutputMode(CanvasOutputMode.SceneCamera);
                }
            }
            else if (next.cameraAnchor != null && sprayController != null && sprayController.aimCamera != null)
            {
                var cam = sprayController.aimCamera;
                cam.orthographic = false;
                cam.transform.SetPositionAndRotation(next.cameraAnchor.position, next.cameraAnchor.rotation);
                cam.fieldOfView = next.cameraFieldOfView;
            }
            if (manager != null && manager.Engine != null) manager.Engine.SurfaceFilter = scope;
        }

        /// <summary>Remembers the wall's display mode when an operator changes it while the wall is active.</summary>
        public void NotifyWallOutputModeChanged()
        {
            if (Active != null && Active.useDisplayCanvasOutput && display != null) wallOutputMode = display.outputMode;
        }
    }
}
