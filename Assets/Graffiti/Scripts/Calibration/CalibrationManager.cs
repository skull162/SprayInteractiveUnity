using System.Collections.Generic;
using UnityEngine;
using Graffiti.PSMove;
using Graffiti.Tracking;

namespace Graffiti.Calibration
{
    /// <summary>
    /// Central calibration state. Owns the target layouts and settings, reads tracking samples in the normalized
    /// tracking space, and applies a solved canvas pose by moving the V0.3 <see cref="TrackingSpace"/> origin:
    ///
    ///   canvas in tracking      p_t = Rc q + tc            (solved)
    ///   canvas in Unity world   p_w = Rw q + tw            (PhysicalCanvasDefinition transform)
    ///   TrackingSpace           p_w = Ro p_t + to   with   Ro = Rw Rc^-1,  to = tw - Ro tc
    ///
    /// One rigid transform, no extra axis flips, offsets or warps. Nothing runs per frame during normal painting
    /// except the cheap live readout used by the operator panel.
    /// </summary>
    [DefaultExecutionOrder(-80)]
    public class CalibrationManager : MonoBehaviour
    {
        public PhysicalCanvasDefinition canvas;
        public TrackingSpace trackingSpace;
        public PSMove6DoFInputProvider provider;
        public PSMoveConnectionManager connection;
        public SprayController sprayController;
        public SprayInputRouter router;
        public DisplayConfigurationManager display;
        public CalibrationSolver solver;

        [Header("Targets (canvas UV, origin bottom-left)")]
        [Tooltip("Calibration targets: bottom-left, bottom-right, top-right, top-left, centre (+ optional extras).")]
        public List<Vector2> calibrationTargets = DefaultCalibrationTargets(0.08f);
        [Tooltip("Independent validation targets (edge midpoints + interior points, not used for solving).")]
        public List<Vector2> validationTargets = DefaultValidationTargets(0.08f);
        [Tooltip("Quick check targets (subset of validation).")]
        public List<Vector2> quickCheckTargets = new List<Vector2> { new Vector2(0.5f, 0.5f), new Vector2(0.25f, 0.3f), new Vector2(0.75f, 0.7f) };

        [Header("Settings")]
        public CaptureSettings capture = new CaptureSettings();
        public AccuracyThresholds thresholds = new AccuracyThresholds();
        [Tooltip("Ray calibration: rays per target, each from a different position.")]
        [Range(1, 6)] public int raysPerTarget = 2;
        [Tooltip("Ray calibration: two rays at the same target must start at least this far apart (m).")]
        [Range(0.05f, 2f)] public float minRayOriginSeparation = 0.25f;

        // State
        public CalibrationMethod ActiveMethod { get; set; } = CalibrationMethod.PhysicalPoints;
        public bool HasPhysicalRegistration { get; private set; }
        public CalibrationResult LastResult { get; private set; }
        public ValidationReport LastValidation { get; private set; }
        public List<CalibrationObservation> LastObservations { get; private set; } = new List<CalibrationObservation>();
        public List<CalibrationObservation> LastValidationObservations { get; private set; } = new List<CalibrationObservation>();
        public string ProfileName { get; set; } = "";
        public string StatusMessage { get; set; } = "Not calibrated";
        public string ValidationStatus { get; set; } = "NotValidated";
        public bool SimulatedData => connection != null && connection.IsSimulated;

        public static List<Vector2> DefaultCalibrationTargets(float inset)
        {
            float a = inset, b = 1f - inset;
            return new List<Vector2> { new Vector2(a, a), new Vector2(b, a), new Vector2(b, b), new Vector2(a, b), new Vector2(0.5f, 0.5f) };
        }

        public static List<Vector2> DefaultValidationTargets(float inset)
        {
            float a = inset, b = 1f - inset;
            return new List<Vector2>
            {
                new Vector2(0.5f, a), new Vector2(b, 0.5f), new Vector2(0.5f, b), new Vector2(a, 0.5f),        // edge midpoints
                new Vector2(0.3f, 0.32f), new Vector2(0.7f, 0.32f), new Vector2(0.7f, 0.68f), new Vector2(0.3f, 0.68f) // interior
            };
        }

        public static string TargetName(List<Vector2> list, int i, bool validation)
        {
            if (validation) return "V" + (i + 1);
            if (i < 5 && list.Count >= 5)
            {
                string[] n = { "Bottom-left", "Bottom-right", "Top-right", "Top-left", "Centre" };
                return n[i];
            }
            return "P" + (i + 1);
        }

        void Awake()
        {
            if (solver == null) solver = GetComponent<CalibrationSolver>();
            if (canvas == null) canvas = FindAnyObjectByType<PhysicalCanvasDefinition>();
            if (trackingSpace == null) trackingSpace = FindAnyObjectByType<TrackingSpace>();
            capture.Validate();
            thresholds.Validate();
        }

        // -------------------------------------------------------------------------------------------------
        // Live samples
        // -------------------------------------------------------------------------------------------------

        public bool TrackingUsable => provider != null && provider.State == SixDoFTrackingState.FullyTracked && provider.HasRawPose;

        /// <summary>Current raw nozzle sample in the normalized tracking space (unfiltered: averaging happens in the capture).</summary>
        public TrackingSample LiveSample()
        {
            var s = new TrackingSample { time = Time.unscaledTime, ageMs = connection != null ? connection.SampleAgeMs : float.PositiveInfinity };
            if (!TrackingUsable || trackingSpace == null) return s;
            provider.nozzle.Compute(provider.RawPosition, provider.RawRotation, out var np, out _, out var nd);
            s.nozzlePosition = trackingSpace.WorldToLocalPoint(np);
            s.nozzleDirection = Quaternion.Inverse(trackingSpace.transform.rotation) * nd;
            s.controllerPosition = trackingSpace.WorldToLocalPoint(provider.RawPosition);
            s.valid = true;
            return s;
        }

        /// <summary>Current canvas pose in the normalized tracking space implied by the TrackingSpace origin.</summary>
        public CanvasPose CurrentCanvasInTracking()
        {
            if (trackingSpace == null || canvas == null) return CanvasPose.Identity;
            Quaternion ro = trackingSpace.transform.rotation;
            Vector3 to = trackingSpace.transform.position;
            return new CanvasPose(Quaternion.Inverse(ro) * (canvas.Center - to), Quaternion.Inverse(ro) * canvas.Orientation);
        }

        /// <summary>Live filtered nozzle ray vs the canvas (for the operator readout).</summary>
        public bool LiveHit(out CanvasHit hit)
        {
            hit = default;
            if (provider == null || canvas == null || !provider.HasFilteredPose) return false;
            return canvas.IntersectRay(provider.NozzlePosition, provider.NozzleDirection, out hit);
        }

        // -------------------------------------------------------------------------------------------------
        // Solve / apply
        // -------------------------------------------------------------------------------------------------

        public SolverSettings SolverSettings => solver != null ? solver.settings : (fallbackSettings ?? (fallbackSettings = new SolverSettings()));
        SolverSettings fallbackSettings;

        public CalibrationResult Solve(CalibrationMethod method, List<CalibrationObservation> observations)
        {
            var settings = SolverSettings;
            settings.Validate();
            CalibrationResult r;
            CanvasPose? init = HasPhysicalRegistration ? CurrentCanvasInTracking() : (CanvasPose?)null;
            if (solver != null)
                r = method == CalibrationMethod.RayBased ? solver.SolveRays(observations, canvas.widthMeters, canvas.heightMeters, init)
                                                         : solver.SolvePoints(observations, canvas.widthMeters, canvas.heightMeters);
            else if (method == CalibrationMethod.RayBased)
                r = CanvasCalibrationSolver.SolveRays(observations, canvas.widthMeters, canvas.heightMeters, settings, init);
            else
                r = CanvasCalibrationSolver.SolvePoints(observations, canvas.widthMeters, canvas.heightMeters, settings);
            LastResult = r;
            LastObservations = new List<CalibrationObservation>();
            foreach (var o in observations) LastObservations.Add(o.Clone());
            Debug.Log("[Calibration] " + method + " solve: " + r.Summary() + (solver != null ? $"  ({solver.LastSolveMilliseconds:F1} ms)" : "") + (SimulatedData ? "  [SIMULATED]" : ""));
            return r;
        }

        /// <summary>Moves the tracking origin so that the measured canvas coincides with the virtual canvas.</summary>
        public void ApplyCanvasInTracking(CanvasPose canvasInTracking)
        {
            if (trackingSpace == null || canvas == null || !canvasInTracking.IsFinite) return;
            Quaternion ro = canvas.Orientation * Quaternion.Inverse(canvasInTracking.rotation);
            Vector3 to = canvas.Center - ro * canvasInTracking.position;
            trackingSpace.transform.SetPositionAndRotation(to, CanvasPose.Normalize(ro));
            HasPhysicalRegistration = true;
            provider?.filter.Reset();
        }

        public struct Snapshot
        {
            public Vector3 originPosition;
            public Quaternion originRotation;
            public float width, height;
            public Vector2Int pixels;
            public bool registered;
            public CalibrationResult result;
            public ValidationReport validation;
            public string status, validationStatus;
        }

        public Snapshot TakeSnapshot()
        {
            return new Snapshot
            {
                originPosition = trackingSpace != null ? trackingSpace.transform.position : Vector3.zero,
                originRotation = trackingSpace != null ? trackingSpace.transform.rotation : Quaternion.identity,
                width = canvas != null ? canvas.widthMeters : 0f,
                height = canvas != null ? canvas.heightMeters : 0f,
                pixels = canvas != null ? canvas.displayResolution : Vector2Int.zero,
                registered = HasPhysicalRegistration,
                result = LastResult,
                validation = LastValidation,
                status = StatusMessage,
                validationStatus = ValidationStatus
            };
        }

        /// <summary>Restores a snapshot (wizard cancel). Artwork is never touched.</summary>
        public void Restore(Snapshot s)
        {
            if (trackingSpace != null) trackingSpace.transform.SetPositionAndRotation(s.originPosition, s.originRotation);
            if (canvas != null && (!Mathf.Approximately(canvas.widthMeters, s.width) || !Mathf.Approximately(canvas.heightMeters, s.height) || canvas.displayResolution != s.pixels))
                canvas.SetDimensions(s.width, s.height, s.pixels);
            HasPhysicalRegistration = s.registered;
            LastResult = s.result;
            LastValidation = s.validation;
            StatusMessage = s.status;
            ValidationStatus = s.validationStatus;
            provider?.filter.Reset();
        }

        public ValidationReport Validate(List<CalibrationObservation> validationRays)
        {
            var rep = CalibrationValidation.Evaluate(validationRays, CurrentCanvasInTracking(), canvas.widthMeters, canvas.heightMeters,
                                                     canvas.displayResolution, thresholds, SimulatedData);
            LastValidation = rep;
            LastValidationObservations = new List<CalibrationObservation>();
            foreach (var o in validationRays) LastValidationObservations.Add(o.Clone());
            ValidationStatus = rep.passed ? "Passed" : "FailedThreshold";
            Debug.Log("[Calibration] validation: " + rep.Summary());
            return rep;
        }

        public void MarkDisplayMappingOnly()
        {
            ValidationStatus = "DisplayMappingOnly";
            StatusMessage = "Mouse display mapping only - NOT a physical 6DoF registration";
        }

        // -------------------------------------------------------------------------------------------------
        // Profiles
        // -------------------------------------------------------------------------------------------------

        public CalibrationProfile CollectProfile(string name, string installation)
        {
            var p = new CalibrationProfile
            {
                profileName = string.IsNullOrWhiteSpace(name) ? "Default" : name,
                installationName = installation ?? "",
                calibrationMethod = ActiveMethod.ToString(),
                validationStatus = ValidationStatus,
                hasPhysicalRegistration = HasPhysicalRegistration,
                simulated = SimulatedData,
                calibrationTargets = new List<Vector2>(calibrationTargets),
                validationTargets = new List<Vector2>(validationTargets),
                observations = new List<CalibrationObservation>(LastObservations),
                validationObservations = new List<CalibrationObservation>(LastValidationObservations),
                probeStandoff = SolverSettings.probeStandoff
            };
            if (canvas != null)
            {
                p.canvasWidth = canvas.widthMeters;
                p.canvasHeight = canvas.heightMeters;
                p.canvasPixels = canvas.displayResolution;
                p.maxSprayDistance = canvas.maxEffectiveSprayDistance;
                p.canvasWorldPosition = canvas.Center;
                p.canvasWorldEuler = canvas.Orientation.eulerAngles;
                var ct = CurrentCanvasInTracking();
                p.canvasInTrackingPosition = ct.position;
                p.canvasInTrackingRotation = ct.rotation;
            }
            if (trackingSpace != null)
            {
                p.trackingOriginPosition = trackingSpace.transform.position;
                p.trackingOriginEuler = trackingSpace.transform.eulerAngles;
                p.trackingUnitScale = trackingSpace.unitScale;
                p.trackingConvention = trackingSpace.axisConvention.ToString();
            }
            if (provider != null)
            {
                p.nozzleLocalOffset = provider.nozzle.localOffset;
                p.nozzleLocalEuler = provider.nozzle.localEuler;
                p.nozzleForwardAxis = provider.nozzle.forwardAxis.ToString();
            }
            if (connection != null)
            {
                var info = connection.Info;
                p.controllerSerial = info.controllerSerial ?? "";
                p.trackerCount = info.trackerCount;
                if (info.trackers != null)
                    foreach (var t in info.trackers)
                        p.trackers.Add(new TrackerFingerprint { id = t.id, positionCm = t.sourcePositionCm, rotation = new Quaternion(t.qx, t.qy, t.qz, t.qw) });
            }
            if (display != null)
            {
                p.displayIndex = display.displayIndex;
                p.outputResolution = display.resolution;
                p.fullScreenMode = display.fullScreenMode.ToString();
                p.outputMode = display.outputMode.ToString();
                p.viewportRect = display.viewportRect;
            }
            if (LastResult != null && LastResult.success)
            {
                p.residualRmsMm = LastResult.rmsResidualMm;
                p.residualMaxMm = LastResult.maxResidualMm;
                p.uncertaintyMm = float.IsNaN(LastResult.uncertaintyMm) ? -1f : LastResult.uncertaintyMm;
            }
            if (LastValidation != null) p.validation = LastValidation;
            return p;
        }

        /// <summary>
        /// Applies a validated profile and returns warnings about changes since calibration (controller, cameras,
        /// mounting). The physical screen position cannot be sensed directly: run the quick check after loading.
        /// </summary>
        public List<string> ApplyProfile(CalibrationProfile p)
        {
            var warn = new List<string>();
            if (canvas != null)
            {
                canvas.preset = CanvasPreset.Custom;
                canvas.maxEffectiveSprayDistance = p.maxSprayDistance;
                canvas.SetDimensions(p.canvasWidth, p.canvasHeight, p.canvasPixels);
                if (Vector3.Distance(canvas.Center, p.canvasWorldPosition) > 0.001f || CanvasPose.AngleBetween(canvas.Orientation, Quaternion.Euler(p.canvasWorldEuler)) > 0.1f)
                    warn.Add("virtual canvas pose in this scene differs from the profile; the tracking origin is re-derived for this scene");
            }
            if (provider != null)
            {
                if (Vector3.Distance(provider.nozzle.localOffset, p.nozzleLocalOffset) > 0.002f || Vector3.Distance(provider.nozzle.localEuler, p.nozzleLocalEuler) > 0.5f)
                    warn.Add($"nozzle offset changed since calibration (now {provider.nozzle.localOffset * 100f} cm, profile {p.nozzleLocalOffset * 100f} cm) - profile values applied; check the controller mounting");
                provider.nozzle.localOffset = p.nozzleLocalOffset;
                provider.nozzle.localEuler = p.nozzleLocalEuler;
                if (System.Enum.TryParse(p.nozzleForwardAxis, out LocalAxis axis)) provider.nozzle.forwardAxis = axis;
            }
            if (trackingSpace != null && System.Enum.TryParse(p.trackingConvention, out TrackingAxisConvention conv) && conv != trackingSpace.axisConvention)
                warn.Add("tracking coordinate convention differs from the profile (" + p.trackingConvention + ")");
            if (trackingSpace != null && Mathf.Abs(trackingSpace.unitScale - p.trackingUnitScale) > 1e-6f)
                warn.Add($"tracking unit scale differs ({trackingSpace.unitScale} vs profile {p.trackingUnitScale})");

            if (p.hasPhysicalRegistration) ApplyCanvasInTracking(p.CanvasInTracking);
            else HasPhysicalRegistration = false;
            if (display != null)
            {
                display.displayIndex = p.displayIndex;
                display.resolution = p.outputResolution;
                if (System.Enum.TryParse(p.fullScreenMode, out FullScreenMode fm)) display.fullScreenMode = fm;
                if (System.Enum.TryParse(p.outputMode, out CanvasOutputMode om)) display.outputMode = om;
                display.viewportRect = p.viewportRect;
                display.Apply();
            }
            if (p.calibrationTargets.Count >= 3) calibrationTargets = new List<Vector2>(p.calibrationTargets);
            if (p.validationTargets.Count >= 1) validationTargets = new List<Vector2>(p.validationTargets);
            ActiveMethod = p.Method;
            LastObservations = new List<CalibrationObservation>(p.observations);
            LastValidationObservations = new List<CalibrationObservation>(p.validationObservations);
            LastValidation = p.validation;
            ValidationStatus = p.validationStatus;
            ProfileName = p.profileName;
            warn.AddRange(CompareEnvironment(p));
            StatusMessage = p.hasPhysicalRegistration
                ? $"Profile '{p.profileName}' loaded ({p.calibrationMethod}, {p.validationStatus}) - run the quick check to confirm the screen has not moved"
                : $"Profile '{p.profileName}' loaded (display mapping only, no physical registration)";
            foreach (var w in warn) Debug.LogWarning("[Calibration] " + w);
            return warn;
        }

        /// <summary>Camera placement / controller identity vs the profile.</summary>
        public List<string> CompareEnvironment(CalibrationProfile p)
        {
            var warn = new List<string>();
            if (connection == null || connection.IsSimulated) return warn;
            var info = connection.Info;
            if (!string.IsNullOrEmpty(p.controllerSerial) && !string.IsNullOrEmpty(info.controllerSerial) && p.controllerSerial != info.controllerSerial)
                warn.Add($"different controller ({info.controllerSerial}, profile {p.controllerSerial}) - check the nozzle mounting");
            if (p.trackerCount >= 0 && info.trackerCount >= 0 && p.trackerCount != info.trackerCount)
                warn.Add($"tracking camera count changed ({info.trackerCount}, profile {p.trackerCount}) - recalibrate");
            if (info.trackers != null && p.trackers != null)
            {
                foreach (var t in p.trackers)
                {
                    foreach (var live in info.trackers)
                    {
                        if (live.id != t.id) continue;
                        float moved = Vector3.Distance(live.sourcePositionCm, t.positionCm);
                        float turned = CanvasPose.AngleBetween(new Quaternion(live.qx, live.qy, live.qz, live.qw), t.rotation);
                        if (moved > 2f || turned > 2f)
                            warn.Add($"tracking camera {t.id} moved {moved:F1} cm / {turned:F1}° since calibration (tracking origin changed) - recalibrate");
                    }
                }
            }
            return warn;
        }
    }
}
