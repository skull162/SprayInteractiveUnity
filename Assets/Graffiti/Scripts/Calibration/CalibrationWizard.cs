using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Graffiti.PSMove;

namespace Graffiti.Calibration
{
    public enum WizardStep
    {
        SelectMethod,
        Dimensions,
        TrackingCheck,
        NozzleCheck,
        CaptureTargets,
        Solve,
        ValidateTargets,
        Accuracy,
        SaveProfile,
        Done,
        // Mode A
        DisplayMapping,
        TestPaint,
        // Quick check
        QuickCheck
    }

    public enum TargetStatus
    {
        Pending,
        Active,
        Captured,
        Rejected
    }

    /// <summary>
    /// Step-by-step runtime calibration. Physical modes (B points / C rays):
    ///   1 method, 2 dimensions, 3 tracking check, 4 nozzle check, 5-7 targets (first target, capture, repeat),
    ///   8 solve, 9 independent validation targets, 10 accuracy, 11 save profile, 12 painting.
    /// Mode A (mouse): method, dimensions, display mapping (+ target layout), test painting, save, painting.
    /// Painting is suspended while the wizard runs (except the mouse test step); cancel restores the previous
    /// calibration. Artwork is never cleared by the wizard.
    /// </summary>
    [DefaultExecutionOrder(-75)]
    public class CalibrationWizard : MonoBehaviour
    {
        public CalibrationManager calibration;
        public CalibrationProfileManager profiles;
        public DisplayConfigurationManager display;
        [Tooltip("PS Move trigger above this raw value starts a capture.")]
        [Range(1, 255)] public int captureTriggerThreshold = 160;
        public Key captureKey = Key.Space;

        public bool Active { get; private set; }
        public bool QuickCheckMode { get; private set; }
        public WizardStep Step { get; private set; } = WizardStep.SelectMethod;
        public CalibrationMethod Method { get; private set; } = CalibrationMethod.PhysicalPoints;
        public int TargetIndex { get; private set; }
        public string Message { get; private set; } = "";
        public StableSampleCapture Capture { get; private set; }
        public int LastCapturedIndex { get; private set; } = -1;
        public float LastCaptureTime { get; private set; } = -10f;
        public bool LastCaptureFailed { get; private set; }
        public CalibrationResult Result { get; private set; }
        public ValidationReport Report { get; private set; }
        public readonly List<CalibrationObservation> observations = new List<CalibrationObservation>();
        public readonly List<CalibrationObservation> validationObservations = new List<CalibrationObservation>();

        CalibrationManager.Snapshot snapshot;
        bool suspendedPainting;
        bool triggerWasDown;
        long lastFedTimestamp;
        int dragTarget = -1;
        SprayInputMode modeBefore;
        bool modeSaved;

        public List<WizardStep> Flow
        {
            get
            {
                if (QuickCheckMode) return new List<WizardStep> { WizardStep.QuickCheck, WizardStep.Accuracy, WizardStep.Done };
                if (Method == CalibrationMethod.MouseAssisted)
                    return new List<WizardStep> { WizardStep.SelectMethod, WizardStep.Dimensions, WizardStep.DisplayMapping, WizardStep.TestPaint, WizardStep.SaveProfile, WizardStep.Done };
                return new List<WizardStep> { WizardStep.SelectMethod, WizardStep.Dimensions, WizardStep.TrackingCheck, WizardStep.NozzleCheck, WizardStep.CaptureTargets,
                                              WizardStep.Solve, WizardStep.ValidateTargets, WizardStep.Accuracy, WizardStep.SaveProfile, WizardStep.Done };
            }
        }

        /// <summary>Step number as listed in the operator procedure (1..12).</summary>
        public string StepLabel
        {
            get
            {
                if (QuickCheckMode) return "Quick check " + (Flow.IndexOf(Step) + 1) + "/" + Flow.Count;
                if (Method == CalibrationMethod.MouseAssisted) return "Step " + (Flow.IndexOf(Step) + 1) + "/" + Flow.Count;
                switch (Step)
                {
                    case WizardStep.SelectMethod: return "Step 1/12";
                    case WizardStep.Dimensions: return "Step 2/12";
                    case WizardStep.TrackingCheck: return "Step 3/12";
                    case WizardStep.NozzleCheck: return "Step 4/12";
                    case WizardStep.CaptureTargets: return Capture.State == CaptureState.Collecting ? "Step 6/12" : observations.Count == 0 ? "Step 5/12" : "Step 7/12";
                    case WizardStep.Solve: return "Step 8/12";
                    case WizardStep.ValidateTargets: return "Step 9/12";
                    case WizardStep.Accuracy: return "Step 10/12";
                    case WizardStep.SaveProfile: return "Step 11/12";
                    default: return "Step 12/12";
                }
            }
        }

        public string StepTitle
        {
            get
            {
                switch (Step)
                {
                    case WizardStep.SelectMethod: return "Select calibration method";
                    case WizardStep.Dimensions: return "Physical screen size and output resolution";
                    case WizardStep.TrackingCheck: return "Verify PS Move 6DoF tracking";
                    case WizardStep.NozzleCheck: return "Verify nozzle offset and orientation";
                    case WizardStep.CaptureTargets: return Method == CalibrationMethod.RayBased ? "Aim at the targets" : "Register the reference points";
                    case WizardStep.Solve: return "Calculate canvas transformation";
                    case WizardStep.ValidateTargets: return "Independent validation targets";
                    case WizardStep.Accuracy: return "Calibration accuracy";
                    case WizardStep.SaveProfile: return "Save calibration profile";
                    case WizardStep.Done: return "Ready to paint";
                    case WizardStep.DisplayMapping: return "Display mapping (mouse)";
                    case WizardStep.TestPaint: return "Test painting with the mouse";
                    case WizardStep.QuickCheck: return "Quick calibration check";
                }
                return Step.ToString();
            }
        }

        /// <summary>Targets shown in the current step (null when no targets are shown).</summary>
        public List<Vector2> TargetList
        {
            get
            {
                if (calibration == null) return null;
                switch (Step)
                {
                    case WizardStep.CaptureTargets:
                    case WizardStep.DisplayMapping:
                    case WizardStep.Solve:
                        return calibration.calibrationTargets;
                    case WizardStep.ValidateTargets:
                    case WizardStep.Accuracy:
                        return QuickCheckMode ? calibration.quickCheckTargets : calibration.validationTargets;
                    case WizardStep.QuickCheck:
                        return calibration.quickCheckTargets;
                }
                return null;
            }
        }

        public bool ShowingValidationTargets => Step == WizardStep.ValidateTargets || Step == WizardStep.QuickCheck || Step == WizardStep.Accuracy;
        public bool CapturingStep => Step == WizardStep.CaptureTargets || Step == WizardStep.ValidateTargets || Step == WizardStep.QuickCheck;
        int RequiredPerTarget => ShowingValidationTargets ? 1 : Method == CalibrationMethod.RayBased ? Mathf.Max(1, calibration.raysPerTarget) : 1;

        void Awake()
        {
            if (calibration == null) calibration = GetComponent<CalibrationManager>();
            Capture = new StableSampleCapture(calibration != null ? calibration.capture : new CaptureSettings());
        }

        // -------------------------------------------------------------------------------------------------
        // Lifecycle
        // -------------------------------------------------------------------------------------------------

        /// <summary>Calibration registers the physical canvas = the WALL target. Refused while another target is shown.</summary>
        bool WallTargetActive()
        {
            var ts = Graffiti.Targets.TargetSwitchManager.Instance;
            if (ts == null || ts.Active == null || ts.Active.kind == Graffiti.Targets.TargetKind.Wall) return true;
            Message = "Calibration registers the WALL canvas - switch to the Wall target first (F9).";
            return false;
        }

        public void Begin()
        {
            if (calibration == null || calibration.canvas == null || !WallTargetActive()) return;
            if (!Active) snapshot = calibration.TakeSnapshot();
            Active = true;
            QuickCheckMode = false;
            Method = calibration.ActiveMethod;
            ClearSession();
            SetPaintingSuspended(true);
            GoTo(WizardStep.SelectMethod);
        }

        public void BeginQuickCheck()
        {
            if (calibration == null || calibration.canvas == null || !WallTargetActive()) return;
            if (!Active) snapshot = calibration.TakeSnapshot();
            Active = true;
            QuickCheckMode = true;
            ClearSession();
            SetPaintingSuspended(true);
            UseSixDoF();
            GoTo(WizardStep.QuickCheck);
            if (!calibration.HasPhysicalRegistration) Message = "No physical registration yet: the check measures the scene's default tracking origin.";
        }

        void ClearSession()
        {
            observations.Clear();
            validationObservations.Clear();
            Result = null;
            Report = null;
            TargetIndex = 0;
            LastCapturedIndex = -1;
            Capture.Cancel();
        }

        public void SelectMethod(CalibrationMethod m)
        {
            Method = m;
            calibration.ActiveMethod = m;
            if (Step == WizardStep.SelectMethod) Message = m == CalibrationMethod.MouseAssisted
                ? "Mouse-assisted setup adjusts the display mapping only - it is not a physical 6DoF registration."
                : m == CalibrationMethod.RayBased ? $"Aim the nozzle at each target from {calibration.raysPerTarget} different positions." : "Hold the nozzle tip (or probe) at each target point.";
        }

        /// <summary>Cancel: restores the calibration that was active before the wizard. Artwork is untouched.</summary>
        public void Cancel()
        {
            if (!Active) return;
            Capture.Cancel();
            calibration.Restore(snapshot);
            calibration.StatusMessage = snapshot.status;
            Finish(false);
            Message = "Calibration cancelled - previous calibration restored";
            Debug.Log("[Calibration] " + Message);
        }

        /// <summary>Discards everything captured in this session and returns to step 1 (previous calibration restored).</summary>
        public void ResetCalibration()
        {
            if (!Active) return;
            calibration.Restore(snapshot);
            ClearSession();
            QuickCheckMode = false;
            GoTo(WizardStep.SelectMethod);
            Message = "Calibration session reset";
        }

        void Finish(bool enterPainting)
        {
            if (display != null) display.SetEditingViewport(false);
            Active = false;
            QuickCheckMode = false;
            dragTarget = -1;
            SetPaintingSuspended(false);
            if (enterPainting)
            {
                if (calibration.router != null)
                    calibration.router.SetMode(Method == CalibrationMethod.MouseAssisted || !calibration.HasPhysicalRegistration
                        ? (modeSaved ? modeBefore : calibration.router.mode)
                        : SprayInputMode.PSMove6DoF);
            }
            else if (modeSaved && calibration.router != null) calibration.router.SetMode(modeBefore);
            modeSaved = false;
        }

        void SetPaintingSuspended(bool on)
        {
            var sc = calibration.sprayController;
            if (sc == null) return;
            if (on && !sc.paintingSuspended)
            {
                sc.paintingSuspended = true;
                suspendedPainting = true;
            }
            else if (!on && suspendedPainting)
            {
                sc.paintingSuspended = false;
                suspendedPainting = false;
            }
        }

        void UseSixDoF()
        {
            var r = calibration.router;
            if (r == null || r.psMove6DoF == null) return;
            if (!modeSaved)
            {
                modeBefore = r.mode;
                modeSaved = true;
            }
            if (r.mode != SprayInputMode.PSMove6DoF) r.SetMode(SprayInputMode.PSMove6DoF);
        }

        // -------------------------------------------------------------------------------------------------
        // Navigation
        // -------------------------------------------------------------------------------------------------

        public bool CanNext(out string why)
        {
            why = "";
            switch (Step)
            {
                case WizardStep.Dimensions:
                    if (!CanvasCalibrationSolver.DimensionsValid(calibration.canvas.widthMeters, calibration.canvas.heightMeters, out why)) return false;
                    break;
                case WizardStep.TrackingCheck:
                    if (!calibration.TrackingUsable)
                    {
                        why = "6DoF tracking is not valid (" + (calibration.provider != null ? calibration.provider.State.ToString() : "no provider") + "). Needs PSMoveServiceEx with 2+ calibrated cameras.";
                        return false;
                    }
                    break;
                case WizardStep.CaptureTargets:
                {
                    int need = Method == CalibrationMethod.RayBased ? calibration.calibrationTargets.Count : Mathf.Min(calibration.calibrationTargets.Count, 5);
                    int done = CompletedTargets(calibration.calibrationTargets, false);
                    int min = Method == CalibrationMethod.RayBased ? 3 : 4;
                    if (done < Mathf.Min(min, need))
                    {
                        why = $"{done} of {calibration.calibrationTargets.Count} targets captured (at least {Mathf.Min(min, need)} needed, all recommended)";
                        return false;
                    }
                    break;
                }
                case WizardStep.Solve:
                    if (Result == null || !Result.success)
                    {
                        why = Result == null ? "not solved yet" : "calibration failed: " + Result.message + " - press RETRY POINT or PREVIOUS to re-capture";
                        return false;
                    }
                    break;
                case WizardStep.ValidateTargets:
                case WizardStep.QuickCheck:
                    if (validationObservations.Count == 0)
                    {
                        why = "capture at least one validation target";
                        return false;
                    }
                    break;
                case WizardStep.Done:
                    return true;
            }
            return true;
        }

        public void Next()
        {
            if (!Active) return;
            if (!CanNext(out string why))
            {
                Message = why;
                return;
            }
            var flow = Flow;
            int i = flow.IndexOf(Step);
            if (Step == WizardStep.Done || i < 0 || i + 1 >= flow.Count)
            {
                Finish(true);
                Message = calibration.HasPhysicalRegistration ? "Calibration active - painting" : "Painting (no physical registration)";
                return;
            }
            GoTo(flow[i + 1]);
        }

        public void Previous()
        {
            if (!Active) return;
            var flow = Flow;
            int i = flow.IndexOf(Step);
            if (i > 0) GoTo(flow[i - 1]);
        }

        void GoTo(WizardStep s)
        {
            Capture.Cancel();
            if (display != null) display.SetEditingViewport(s == WizardStep.DisplayMapping);
            if (Step == WizardStep.TestPaint && s != WizardStep.TestPaint) SetPaintingSuspended(true);
            Step = s;
            Message = "";
            switch (s)
            {
                case WizardStep.TrackingCheck:
                case WizardStep.NozzleCheck:
                    UseSixDoF();
                    break;
                case WizardStep.CaptureTargets:
                    UseSixDoF();
                    TargetIndex = FirstIncomplete(calibration.calibrationTargets, false);
                    Message = Method == CalibrationMethod.RayBased
                        ? "Aim the nozzle at the red target, hold still and pull the trigger (or SPACE)."
                        : "Hold the nozzle tip at the red target" + (calibration.SolverSettings.probeStandoff > 0 ? $" ({calibration.SolverSettings.probeStandoff * 100f:F1} cm spacer)" : "") + ", keep still and pull the trigger (or SPACE).";
                    break;
                case WizardStep.Solve:
                    RunSolve();
                    break;
                case WizardStep.ValidateTargets:
                case WizardStep.QuickCheck:
                    UseSixDoF();
                    validationObservations.Clear();
                    Report = null;
                    TargetIndex = 0;
                    Message = "Aim the nozzle at each numbered target from a normal painting distance, hold still and pull the trigger.";
                    break;
                case WizardStep.Accuracy:
                    Report = calibration.Validate(validationObservations);
                    Message = Report.passed ? "Accuracy within the configured limits." : "Accuracy OUTSIDE the configured limits - the calibration is not reported as successful.";
                    break;
                case WizardStep.DisplayMapping:
                    Message = "Drag the red corners to the visible screen area. Drag a target to move it. Corners keep the canvas aspect ratio.";
                    break;
                case WizardStep.TestPaint:
                    SetPaintingSuspended(false);
                    if (calibration.router != null)
                    {
                        if (!modeSaved)
                        {
                            modeBefore = calibration.router.mode;
                            modeSaved = true;
                        }
                        calibration.router.SetMode(SprayInputMode.Mouse);
                    }
                    calibration.MarkDisplayMappingOnly();
                    Message = "Paint across the whole output area (corners and edges). Nothing is erased when you continue.";
                    break;
                case WizardStep.SaveProfile:
                    Message = "Save the profile (or continue without saving).";
                    break;
            }
        }

        void RunSolve()
        {
            var r = calibration.Solve(Method, observations);
            Result = r;
            foreach (var o in observations)
                if (o.rejectedAsOutlier) Debug.Log($"[Calibration] outlier: {o.targetName} residual {o.residualMm:F1} mm");
            if (r.success)
            {
                calibration.ApplyCanvasInTracking(r.canvasInTracking);
                calibration.ValidationStatus = "NotValidated";
                calibration.StatusMessage = $"{Method} calibration applied (residual RMS {r.rmsResidualMm:F1} mm) - validation pending";
                Message = "Solved: " + r.Summary();
            }
            else
            {
                Message = "Calibration rejected: " + r.message;
            }
        }

        /// <summary>Re-captures the current target (removes its observations). Also re-solves when on the solve step.</summary>
        public void RetryCurrent()
        {
            if (!Active) return;
            if (Step == WizardStep.Solve)
            {
                // Return to capture with the worst point selected.
                int worst = -1;
                float worstRes = -1f;
                foreach (var o in observations)
                    if (o.residualMm > worstRes) { worstRes = o.residualMm; worst = o.targetIndex; }
                GoTo(WizardStep.CaptureTargets);
                if (worst >= 0) SelectTarget(worst);
                return;
            }
            if (!CapturingStep) return;
            Capture.Cancel();
            var list = ShowingValidationTargets ? validationObservations : observations;
            list.RemoveAll(o => o.targetIndex == TargetIndex);
            Message = "Re-capture " + CalibrationManager.TargetName(TargetList, TargetIndex, ShowingValidationTargets);
        }

        public void SelectTarget(int i)
        {
            var list = TargetList;
            if (list == null || i < 0 || i >= list.Count) return;
            Capture.Cancel();
            TargetIndex = i;
            if (CapturingStep)
            {
                var obs = ShowingValidationTargets ? validationObservations : observations;
                obs.RemoveAll(o => o.targetIndex == i && (!(Method == CalibrationMethod.RayBased && !ShowingValidationTargets)));
            }
        }

        // -------------------------------------------------------------------------------------------------
        // Capture
        // -------------------------------------------------------------------------------------------------

        public int CapturedCount(List<Vector2> list, bool validation)
        {
            if (list == null) return 0;
            var obs = validation ? validationObservations : observations;
            return obs.Count;
        }

        public int CountFor(int target, bool validation)
        {
            int n = 0;
            foreach (var o in validation ? validationObservations : observations) if (o.targetIndex == target) n++;
            return n;
        }

        int CompletedTargets(List<Vector2> list, bool validation)
        {
            int need = validation ? 1 : RequiredPerTargetFor(validation);
            int n = 0;
            for (int i = 0; i < list.Count; i++) if (CountFor(i, validation) >= need) n++;
            return n;
        }

        int RequiredPerTargetFor(bool validation) => validation ? 1 : Method == CalibrationMethod.RayBased ? Mathf.Max(1, calibration.raysPerTarget) : 1;

        int FirstIncomplete(List<Vector2> list, bool validation)
        {
            int need = RequiredPerTargetFor(validation);
            for (int i = 0; i < list.Count; i++) if (CountFor(i, validation) < need) return i;
            return -1;
        }

        public TargetStatus StatusOf(int i)
        {
            bool validation = ShowingValidationTargets;
            int need = RequiredPerTargetFor(validation);
            int n = CountFor(i, validation);
            if (Step == WizardStep.Solve && Result != null)
                foreach (var o in observations) if (o.targetIndex == i && o.rejectedAsOutlier) return TargetStatus.Rejected;
            if (n >= need) return TargetStatus.Captured;
            if (i == TargetIndex && CapturingStep) return TargetStatus.Active;
            return TargetStatus.Pending;
        }

        public bool BeginCapture()
        {
            if (!Active || !CapturingStep) return false;
            var list = TargetList;
            if (list == null || TargetIndex < 0 || TargetIndex >= list.Count)
            {
                Message = "All targets captured - press NEXT";
                return false;
            }
            if (!calibration.TrackingUsable)
            {
                Message = "Cannot capture: 6DoF tracking not valid (" + (calibration.provider != null ? calibration.provider.State.ToString() : "-") + ")";
                return false;
            }
            Capture.settings = calibration.capture;
            Capture.Begin(Time.unscaledTime);
            Message = "Hold still…";
            return true;
        }

        void Update()
        {
            if (!Active) return;
            if (Step == WizardStep.DisplayMapping) UpdateTargetDragging();
            if (!CapturingStep) return;

            // Trigger / SPACE start a capture (edge-triggered, so holding the trigger cannot re-capture).
            bool down = false;
            var c = calibration.connection;
            if (c != null && c.HasSnapshot && c.Snapshot.connected) down = c.Snapshot.triggerRaw >= captureTriggerThreshold;
            var kb = Keyboard.current;
            bool key = kb != null && captureKey != Key.None && kb[captureKey].wasPressedThisFrame && !GraffitiUIKit.TextInputFocused;
            if ((down && !triggerWasDown) || key)
            {
                if (Capture.State != CaptureState.Collecting) BeginCapture();
            }
            triggerWasDown = down;

            if (Capture.State == CaptureState.Collecting)
            {
                // Only NEW tracker samples are statistics: the render loop runs faster than the tracker, and feeding
                // the same sample several times would under-state the measured jitter. Invalid frames always count.
                bool fresh = c == null || !c.HasSnapshot || c.Snapshot.sampleTimestamp != lastFedTimestamp;
                if (c != null && c.HasSnapshot) lastFedTimestamp = c.Snapshot.sampleTimestamp;
                var sample = calibration.LiveSample();
                if (sample.valid && !fresh) return;
                if (Capture.Feed(sample)) OnCaptured(Capture.Result);
                else if (Capture.State == CaptureState.Failed)
                {
                    Message = "Capture failed: " + Capture.LastRejection;
                    LastCaptureFailed = true;
                }
            }
        }

        /// <summary>Feeds an externally produced capture result (tests / scripted diagnostics).</summary>
        public void OnCaptured(CalibrationObservation o)
        {
            var list = TargetList;
            bool validation = ShowingValidationTargets;
            o.targetIndex = TargetIndex;
            o.targetUv = list[TargetIndex];
            o.targetName = CalibrationManager.TargetName(list, TargetIndex, validation);
            o.kind = (validation ? ObservationKind.Validation : Method == CalibrationMethod.RayBased ? ObservationKind.Ray : ObservationKind.Point).ToString();

            if (!validation && Method == CalibrationMethod.RayBased)
            {
                foreach (var prev in observations)
                {
                    if (prev.targetIndex != TargetIndex) continue;
                    float d = Vector3.Distance(prev.position, o.position);
                    if (d < calibration.minRayOriginSeparation)
                    {
                        Message = $"Rejected: this ray starts only {d * 100f:F0} cm from the previous ray at {o.targetName}. Move at least {calibration.minRayOriginSeparation * 100f:F0} cm and aim again.";
                        LastCaptureFailed = true;
                        return;
                    }
                }
            }

            (validation ? validationObservations : observations).Add(o);
            LastCapturedIndex = TargetIndex;
            LastCaptureTime = Time.unscaledTime;
            LastCaptureFailed = false;
            int need = RequiredPerTargetFor(validation);
            int have = CountFor(TargetIndex, validation);
            Message = $"Captured {o.targetName}" + (need > 1 ? $" ray {have}/{need}" : "") +
                      $" ({o.sampleCount} samples, ±{o.positionStdMm:F1} mm, ±{o.angularStdDeg:F2}°)";
            Debug.Log("[Calibration] " + Message + $" at {o.position} dir {o.direction}" + (calibration.SimulatedData ? "  [SIMULATED]" : ""));
            if (have >= need)
            {
                int next = FirstIncomplete(list, validation);
                TargetIndex = next;
                if (next < 0) Message += " - all targets done, press NEXT";
            }
            else if (need > 1) Message += " - now move to another position and aim at the same target";
        }

        void UpdateTargetDragging()
        {
            var mouse = Mouse.current;
            var cam = display != null ? display.outputCamera : Camera.main;
            if (mouse == null || cam == null || calibration.canvas == null) return;
            if (display != null && display.DraggingCorner) return;
            Vector2 m = mouse.position.ReadValue();
            var list = calibration.calibrationTargets;
            if (mouse.leftButton.wasPressedThisFrame)
            {
                dragTarget = -1;
                for (int i = 0; i < list.Count; i++)
                {
                    Vector3 sp = cam.WorldToScreenPoint(calibration.canvas.UvToWorld(list[i]));
                    if (sp.z > 0 && Vector2.Distance(m, sp) < 22f) dragTarget = i;
                }
            }
            if (!mouse.leftButton.isPressed) dragTarget = -1;
            if (dragTarget >= 0)
            {
                Ray r = cam.ScreenPointToRay(m);
                if (calibration.canvas.IntersectRay(r.origin, r.direction, out var hit))
                    list[dragTarget] = new Vector2(Mathf.Clamp(hit.uv.x, 0.02f, 0.98f), Mathf.Clamp(hit.uv.y, 0.02f, 0.98f));
            }
        }

        public void ResetTargetLayout()
        {
            calibration.calibrationTargets = CalibrationManager.DefaultCalibrationTargets(0.08f);
            calibration.validationTargets = CalibrationManager.DefaultValidationTargets(0.08f);
        }

        // -------------------------------------------------------------------------------------------------
        // Profiles from the wizard
        // -------------------------------------------------------------------------------------------------

        public bool SaveProfile(string name, bool asNew)
        {
            if (profiles == null) return false;
            bool ok = asNew ? profiles.SaveAsNew(name) : profiles.Save(name);
            Message = profiles.LastMessage;
            return ok;
        }

        public bool LoadProfile(string name)
        {
            if (profiles == null) return false;
            bool ok = profiles.Load(name);
            Message = profiles.LastMessage;
            if (ok && Active) snapshot = calibration.TakeSnapshot();
            return ok;
        }
    }
}
