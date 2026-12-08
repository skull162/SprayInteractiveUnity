using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Graffiti.PSMove;
using Graffiti.Tracking;

namespace Graffiti.Calibration
{
    /// <summary>
    /// Play Mode end-to-end calibration test with the SIMULATED PS Move backend (Tools > Graffiti > Run Calibration
    /// Tests). A hidden "true" physical canvas pose is used to synthesise noisy tracking samples; the wizard must
    /// recover it through the same capture / solve / apply / validate path the operator uses. All results are
    /// labelled SIMULATED: they prove the software, not the optical hardware accuracy.
    /// </summary>
    public class CalibrationDiagnosticSequence : MonoBehaviour
    {
        public CalibrationManager calibration;
        public CalibrationWizard wizard;
        public DisplayConfigurationManager display;
        public GraffitiManager manager;
        [Tooltip("Simulated tracking noise (1 sigma).")]
        public float positionNoiseMm = 1.0f;
        public float angleNoiseDeg = 0.08f;

        public bool Running { get; private set; }
        public int Passed { get; private set; }
        public int Failed { get; private set; }
        public string Report { get; private set; } = "";

        readonly StringBuilder log = new StringBuilder();
        SimulatedPSMoveBackend sim;
        System.Random rng;
        CanvasPose truth;
        PSMove6DoFInputProvider P => calibration.provider;
        SprayController Spray => calibration.sprayController;

        public void Run()
        {
            if (!Running) StartCoroutine(Sequence());
        }

        void Check(string name, bool ok, string detail)
        {
            if (ok) Passed++;
            else Failed++;
            log.Append(ok ? "PASS  " : "FAIL  ").Append(name).Append("   [").Append(detail).Append("]\n");
        }

        void Note(string s) => log.Append("      ").Append(s).Append('\n');

        static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        static IEnumerator Seconds(float s)
        {
            float end = Time.unscaledTime + s;
            while (Time.unscaledTime < end) yield return null;
        }

        float Gauss()
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }

        /// <summary>Places the simulated controller so its nozzle tip is at tipLocal (normalized tracking space).</summary>
        void PlaceTip(Vector3 tipLocal, Quaternion rotLocal, bool noise, bool valid = true)
        {
            if (noise)
            {
                tipLocal += new Vector3(Gauss(), Gauss(), Gauss()) * (positionNoiseMm / 1000f);
                rotLocal = rotLocal * Quaternion.Euler(Gauss() * angleNoiseDeg, Gauss() * angleNoiseDeg, Gauss() * angleNoiseDeg);
            }
            // The provider applies the TrackingSpace rotation; nozzle offset is controller-local.
            Vector3 controller = tipLocal - rotLocal * P.nozzle.localOffset;
            sim.SetTrackedPose(controller, rotLocal, valid);
        }

        IEnumerator HoldAndCapture(Vector3 tipLocal, Quaternion rotLocal, float timeout = 6f)
        {
            for (int i = 0; i < 4; i++)
            {
                PlaceTip(tipLocal, rotLocal, true);
                yield return null;
            }
            wizard.BeginCapture();
            float end = Time.unscaledTime + timeout;
            while (wizard.Capture.State == CaptureState.Collecting && Time.unscaledTime < end)
            {
                PlaceTip(tipLocal, rotLocal, true);
                yield return null;
            }
        }

        Quaternion Facing(Vector3 dirLocal) => Quaternion.LookRotation(dirLocal.normalized, truth.rotation * Vector3.up);

        Vector3 TruePoint(Vector2 uv, float z = 0f)
        {
            var c = calibration.canvas;
            return truth.CanvasToFrame(CanvasCalibrationSolver.ModelPoint(uv, c.widthMeters, c.heightMeters, z));
        }

        IEnumerator Goto(WizardStep step)
        {
            for (int i = 0; i < 20 && wizard.Step != step; i++)
            {
                wizard.Next();
                yield return null;
            }
        }

        float CornerError(CanvasPose a, CanvasPose b)
        {
            var c = calibration.canvas;
            float m = 0f;
            for (int i = 0; i < 4; i++)
            {
                var q = CanvasCalibrationSolver.ModelPoint(new Vector2(i == 1 || i == 2 ? 1 : 0, i >= 2 ? 1 : 0), c.widthMeters, c.heightMeters);
                m = Mathf.Max(m, Vector3.Distance(a.CanvasToFrame(q), b.CanvasToFrame(q)));
            }
            return m * 1000f;
        }

        IEnumerator Sequence()
        {
            Running = true;
            Passed = Failed = 0;
            log.Clear();
            rng = new System.Random(4242);
            log.Append("V0.4 calibration diagnostic sequence — SIMULATED tracking data (not optical hardware) — ")
               .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append('\n');
            log.Append($"Simulated noise: {positionNoiseMm} mm / {angleNoiseDeg}° per sample (1 sigma)\n");

            var con = calibration.connection;
            var router = calibration.router;
            var canvas = calibration.canvas;
            var start = calibration.TakeSnapshot();
            var oldMode = router != null ? router.mode : SprayInputMode.Mouse;
            var oldFilter = P.filter.mode;
            var oldNozzle = JsonUtility.ToJson(P.nozzle);
            var oldBackend = con.backend;
            bool oldUi = manager == null || manager.UIVisible;
            bool oldDrips = manager != null && manager.brush.enableDrips;

            con.SetBackend(PSMoveBackendType.Simulated);
            sim = con.Simulator;
            router?.SetMode(SprayInputMode.PSMove6DoF);
            P.filter.mode = PoseFilterMode.Raw;
            P.nozzle.localOffset = new Vector3(0f, 0f, 0.025f);
            P.nozzle.localEuler = Vector3.zero;
            P.nozzle.forwardAxis = LocalAxis.PosZ;
            if (manager != null)
            {
                manager.brush.enableDrips = false;
                manager.ApplyPreset(0);
                manager.ClearCanvasInstant();
            }

            // Hidden ground truth: the physical canvas sits 11 / -7 / 16 cm and (1.5°, -3°, 0.8°) away from where the
            // scene's default tracking origin expects it. Calibration must find this from noisy samples only.
            var expected = calibration.CurrentCanvasInTracking();
            truth = new CanvasPose(expected.position + new Vector3(0.11f, -0.07f, 0.16f), expected.rotation * Quaternion.Euler(1.5f, -3f, 0.8f));
            Note($"true canvas in tracking space: {truth.position} / {truth.rotation.eulerAngles}  (default assumption {expected.position})");
            PlaceTip(TruePoint(new Vector2(0.5f, 0.5f), -0.6f), Facing(truth.rotation * Vector3.forward), false);
            yield return Frames(6);

            yield return TestPointRegistration();
            yield return TestValidation();
            if (manager != null) yield return TestPaintsWherePointing();
            yield return TestTrackingLoss();
            yield return TestCancelPreservesArtwork();
            yield return TestRayCalibration();
            yield return TestMouseMode();
            yield return TestProfileRoundTrip();
            if (manager != null) yield return TestDimensionChange();

            // Restore
            if (wizard.Active) wizard.Cancel();
            calibration.Restore(start);
            P.filter.mode = oldFilter;
            JsonUtility.FromJsonOverwrite(oldNozzle, P.nozzle);
            con.SetBackend(oldBackend);
            router?.SetMode(oldMode);
            display?.ResetViewport();
            if (manager != null)
            {
                manager.brush.enableDrips = oldDrips;
                manager.ClearCanvasInstant();
                manager.SetUIVisible(oldUi);
            }

            log.Append($"Result: {Passed} passed, {Failed} failed (SIMULATED data; physical hardware validation is separate)\n");
            Report = log.ToString();
            try
            {
                string path = Path.Combine(Application.dataPath, "Graffiti", "Documentation", "CalibrationTestReport.txt");
                File.WriteAllText(path, Report);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Calibration] could not write report: " + e.Message);
            }
            if (Failed > 0) Debug.LogError("[Calibration] " + Report);
            else Debug.Log("[Calibration] " + Report);
            Running = false;
        }

        // ---------------------------------------------------------------------------------------------
        IEnumerator TestPointRegistration()
        {
            wizard.Begin();
            wizard.SelectMethod(CalibrationMethod.PhysicalPoints);
            calibration.SolverSettings.probeStandoff = 0.02f;
            yield return Goto(WizardStep.CaptureTargets);
            Check("K0 wizard reaches target capture (steps 1-4 with valid simulated tracking)", wizard.Step == WizardStep.CaptureTargets, wizard.Step + " " + wizard.Message);
            Check("K0b painting suspended during calibration", Spray == null || Spray.paintingSuspended, "suspended=" + (Spray != null && Spray.paintingSuspended));

            var targets = calibration.calibrationTargets;
            for (int i = 0; i < targets.Count; i++)
            {
                Vector3 tip = TruePoint(targets[i], -calibration.SolverSettings.probeStandoff);
                // Probe held roughly perpendicular, slightly different tilt per point.
                Quaternion rot = Facing(truth.rotation * Quaternion.Euler(6f * (i - 2), 4f * (i % 2), 0f) * Vector3.forward);
                yield return HoldAndCapture(tip, rot);
            }
            int captured = wizard.observations.Count;
            float meanStd = 0f;
            foreach (var o in wizard.observations) meanStd += o.positionStdMm;
            Check("K1 five stable point captures", captured == targets.Count, $"{captured}/{targets.Count}, mean capture spread ±{meanStd / Mathf.Max(1, captured):F2} mm");
            yield return Goto(WizardStep.Solve);
            var r = wizard.Result;
            bool ok = r != null && r.success;
            float err = ok ? CornerError(r.canvasInTracking, truth) : float.NaN;
            float ang = ok ? CanvasPose.AngleDifference(r.canvasInTracking, truth) : float.NaN;
            Check("K2 point registration recovers the true canvas pose", ok && err < 4f && ang < 0.3f,
                  ok ? $"corner error {err:F2} mm, angle error {ang:F3}°, residual RMS {r.rmsResidualMm:F2} mm" : r?.Summary() ?? "no result");
            float applied = CornerError(calibration.CurrentCanvasInTracking(), truth);
            Check("K3 TrackingSpace updated so the virtual canvas coincides with the physical canvas", applied < 4f, $"{applied:F2} mm");
            calibration.SolverSettings.probeStandoff = 0f;
        }

        IEnumerator TestValidation()
        {
            yield return Goto(WizardStep.ValidateTargets);
            var list = calibration.validationTargets;
            for (int i = 0; i < list.Count; i++)
            {
                Vector3 target = TruePoint(list[i]);
                Vector3 dir = truth.rotation * Quaternion.Euler(10f * ((i % 3) - 1), 12f * ((i % 2) * 2 - 1), 0f) * Vector3.forward;
                yield return HoldAndCapture(target - dir * 0.6f, Facing(dir));
            }
            yield return Goto(WizardStep.Accuracy);
            var rep = wizard.Report;
            bool ok = rep != null && rep.measured == list.Count;
            Check("K4 independent validation targets measured and evaluated", ok && rep.passed,
                  ok ? rep.Summary() : "report missing");
            if (rep != null)
                foreach (var e in rep.entries)
                    Note($"{e.targetName}: Δx {e.horizontalErrorMm:+0.0;-0.0} mm Δy {e.verticalErrorMm:+0.0;-0.0} mm total {e.totalErrorMm:F1} mm ({e.pixelError:F2} px)");
            yield return Goto(WizardStep.SaveProfile);
            wizard.Next(); // Done
            wizard.Next(); // finish -> painting
            yield return null;
            Check("K5 wizard finishes into 6DoF painting; painting re-enabled", !wizard.Active && (Spray == null || !Spray.paintingSuspended) && (calibration.router == null || calibration.router.mode == SprayInputMode.PSMove6DoF),
                  $"active={wizard.Active}, suspended={Spray != null && Spray.paintingSuspended}, mode={calibration.router?.mode}");
        }

        IEnumerator TestPaintsWherePointing()
        {
            var canvas = calibration.canvas;
            var surface = canvas.surface;
            Vector2 uv = new Vector2(0.3f, 0.62f);
            Vector3 target = TruePoint(uv);
            Vector3 dir = truth.rotation * Quaternion.Euler(8f, -15f, 0f) * Vector3.forward;
            for (int i = 0; i < 4; i++)
            {
                PlaceTip(target - dir * 0.3f, Facing(dir), false);
                yield return null;
            }
            sim.SetTrigger(0);
            yield return Frames(3);
            sim.SetTrigger(255);
            float end = Time.unscaledTime + 0.35f;
            while (Time.unscaledTime < end)
            {
                PlaceTip(target - dir * 0.3f, Facing(dir), false);
                yield return null;
            }
            var hit = Spray.LastHit;
            float uvErrMm = Vector2.Distance(Vector2.Scale(hit.uv - uv, new Vector2(canvas.widthMeters, canvas.heightMeters)), Vector2.zero) * 1000f;
            float delta = Spray.LastPlaneColliderDeltaMm;
            sim.SetTrigger(0);
            yield return Frames(6);
            float alphaAt = PaintReadback.AlphaAtWorld(surface, canvas.UvToWorld(uv));
            float alphaAway = PaintReadback.AlphaAtWorld(surface, canvas.UvToWorld(uv + new Vector2(0.15f, 0.15f)));
            Check("K6 spray lands where the physical nozzle points (calibrated)", uvErrMm < 5f && alphaAt > 0.3f && alphaAway < 0.05f,
                  $"hit error {uvErrMm:F2} mm, paint alpha at target {alphaAt:F2}, 15% away {alphaAway:F2}");
            Check("K7 analytic ray-plane intersection matches the Unity collider", !float.IsNaN(delta) && delta < 1f, $"{delta:F3} mm");

            // Outside the canvas: no paint, no aim.
            long stamps = manager.Engine.TotalStamps;
            Vector3 outside = TruePoint(new Vector2(1.08f, 0.5f));
            for (int i = 0; i < 3; i++)
            {
                PlaceTip(outside - dir * 0.3f, Facing(dir), false);
                yield return null;
            }
            sim.SetTrigger(255);
            yield return Frames(10);
            sim.SetTrigger(0);
            bool insideFalse = canvas.IntersectRay(Spray.LastInput.aimRay.origin, Spray.LastInput.aimRay.direction, out var h) && !h.inside;
            Check("K8 no painting outside the calibrated canvas", manager.Engine.TotalStamps == stamps && insideFalse, $"stamps +{manager.Engine.TotalStamps - stamps}, analytic inside={h.inside}");

            // Behind the canvas plane: never valid.
            Vector3 behindW = canvas.UvToWorld(new Vector2(0.5f, 0.5f)) + canvas.transform.forward * 0.2f;
            bool behind = canvas.IntersectRay(behindW, canvas.transform.forward, out var hb);
            Check("K9 a nozzle behind the canvas / pointing away never intersects", !behind, hb.reason);
            yield return Frames(3);
        }

        IEnumerator TestTrackingLoss()
        {
            wizard.BeginQuickCheck();
            yield return null;
            Vector3 target = TruePoint(calibration.quickCheckTargets[0]);
            Vector3 dir = truth.rotation * Vector3.forward;
            Vector3 tip = target - dir * 0.5f;
            for (int i = 0; i < 4; i++)
            {
                PlaceTip(tip, Facing(dir), true);
                yield return null;
            }
            wizard.BeginCapture();
            float t0 = Time.unscaledTime;
            while (Time.unscaledTime - t0 < 0.35f)
            {
                PlaceTip(tip, Facing(dir), true);
                yield return null;
            }
            float progressBefore = wizard.Capture.Progress;
            sim.SetOpticalTracking(false);
            yield return Frames(8);
            bool reset = wizard.Capture.State == CaptureState.Collecting && wizard.Capture.Progress < 0.01f && wizard.validationObservations.Count == 0;
            string why = wizard.Capture.LastRejection;
            float end = Time.unscaledTime + 6f;
            while (wizard.Capture.State == CaptureState.Collecting && Time.unscaledTime < end)
            {
                PlaceTip(tip, Facing(dir), true);
                yield return null;
            }
            Check("K10 tracking loss during capture rejects samples and restarts the window", reset && progressBefore > 0.1f, $"progress {progressBefore:F2} -> 0, reason '{why}'");
            Check("K11 capture completes after tracking recovers", wizard.validationObservations.Count == 1, $"{wizard.validationObservations.Count} capture(s)");

            // Moving too fast: no capture.
            wizard.BeginCapture();
            end = Time.unscaledTime + 0.8f;
            int k = 0;
            while (Time.unscaledTime < end)
            {
                PlaceTip(tip + Vector3.right * (0.03f * Mathf.Sin(k++ * 0.9f)), Facing(dir), false);
                yield return null;
            }
            Check("K12 fast movement prevents accidental capture", wizard.Capture.State == CaptureState.Collecting && wizard.validationObservations.Count == 1, wizard.Capture.LastRejection);
            wizard.Cancel();
            yield return null;
        }

        IEnumerator TestCancelPreservesArtwork()
        {
            // Wet paint keeps evolving after a stroke (V0.1 wet / drying simulation): wait until it has settled so
            // the comparison isolates the calibration's effect.
            float settleWait = 0f;
            if (manager != null)
            {
                float prev = PaintReadback.RegionChecksum(calibration.canvas.surface);
                for (int i = 0; i < 40; i++)
                {
                    yield return Seconds(1f);
                    settleWait += 1f;
                    float now = PaintReadback.RegionChecksum(calibration.canvas.surface);
                    if (Mathf.Abs(now - prev) <= 1e-4f * Mathf.Max(1f, now)) break;
                    prev = now;
                }
            }
            float before = manager != null ? PaintReadback.RegionChecksum(calibration.canvas.surface) : 0f;
            long stampsBefore = manager != null ? manager.Engine.TotalStamps : 0;
            var originPos = calibration.trackingSpace.transform.position;
            var originRot = calibration.trackingSpace.transform.rotation;
            wizard.Begin();
            wizard.SelectMethod(CalibrationMethod.PhysicalPoints);
            yield return Goto(WizardStep.CaptureTargets);
            // Capture deliberately wrong points (canvas shifted 30 cm) then solve, then cancel.
            var t = calibration.calibrationTargets;
            for (int i = 0; i < t.Count; i++)
                yield return HoldAndCapture(TruePoint(t[i]) + truth.rotation * new Vector3(0.3f, 0f, 0f), Facing(truth.rotation * Vector3.forward));
            yield return Goto(WizardStep.Solve);
            bool moved = Vector3.Distance(calibration.trackingSpace.transform.position, originPos) > 0.1f;
            long stampsDuring = manager != null ? manager.Engine.TotalStamps - stampsBefore : 0;
            wizard.Cancel();
            yield return Frames(3);
            float after = manager != null ? PaintReadback.RegionChecksum(calibration.canvas.surface) : 0f;
            bool restored = Vector3.Distance(calibration.trackingSpace.transform.position, originPos) < 1e-4f && CanvasPose.AngleBetween(calibration.trackingSpace.transform.rotation, originRot) < 0.01f;
            Check("K13 cancel restores the previous calibration", moved && restored, $"moved during wizard={moved}, restored={restored}");
            if (manager != null)
                Check("K14 calibration / cancel never erases artwork", before > 0f && Mathf.Abs(after - before) <= 1e-3f * Mathf.Max(1f, before), $"paint checksum {before:F1} -> {after:F1}, stamps during wizard {stampsDuring}, after cancel {manager.Engine.TotalStamps - stampsBefore - stampsDuring}, wet paint settled after {settleWait:F0} s");
        }

        IEnumerator TestRayCalibration()
        {
            // Start from the scene default (wrong) origin so the ray solver must find the truth on its own.
            var def = calibration.TakeSnapshot();
            wizard.Begin();
            wizard.SelectMethod(CalibrationMethod.RayBased);
            yield return Goto(WizardStep.CaptureTargets);
            var t = calibration.calibrationTargets;
            Vector3[] stations = { new Vector3(-0.9f, 0.15f, -1.4f), new Vector3(0.8f, -0.2f, -1.1f) };

            // Same-position second ray is rejected.
            Vector3 p0 = TruePoint(t[0]);
            Vector3 o0 = truth.CanvasToFrame(CanvasCalibrationSolver.ModelPoint(t[0], calibration.canvas.widthMeters, calibration.canvas.heightMeters) + stations[0]);
            yield return HoldAndCapture(o0, Facing(p0 - o0));
            yield return HoldAndCapture(o0 + new Vector3(0.02f, 0f, 0f), Facing(p0 - o0));
            Check("K15 second ray from (almost) the same position is rejected", wizard.CountFor(0, false) == 1, wizard.Message);

            for (int i = 0; i < t.Count; i++)
            {
                for (int s = 0; s < 2; s++)
                {
                    if (i == 0 && s == 0) continue;
                    Vector3 p = TruePoint(t[i]);
                    // Stations relative to the canvas (not the target) so rays converge from two real viewpoints.
                    Vector3 o = truth.CanvasToFrame(new Vector3(stations[s].x * calibration.canvas.widthMeters * 0.3f, stations[s].y, stations[s].z));
                    yield return HoldAndCapture(o, Facing(p - o));
                }
            }
            Check("K16 ray captures (2 positions x 5 targets)", wizard.observations.Count == 2 * t.Count, $"{wizard.observations.Count} rays");
            yield return Goto(WizardStep.Solve);
            var r = wizard.Result;
            bool ok = r != null && r.success;
            float err = ok ? CornerError(r.canvasInTracking, truth) : float.NaN;
            float ang = ok ? CanvasPose.AngleDifference(r.canvasInTracking, truth) : float.NaN;
            Check("K17 ray-based calibration recovers the canvas pose and reports uncertainty", ok && err < 8f && ang < 0.4f && r.uncertaintyMm > 0f,
                  ok ? $"corner error {err:F2} mm, angle {ang:F3}°, ray residual RMS {r.rmsResidualMm:F2} mm, predicted ±{r.uncertaintyMm:F1} mm / ±{r.uncertaintyDeg:F3}°, cond {r.conditionNumber:E1}" : r?.Summary() ?? "no result");
            wizard.Cancel();
            yield return null;
            calibration.Restore(def);
        }

        IEnumerator TestMouseMode()
        {
            bool registeredBefore = calibration.HasPhysicalRegistration;
            wizard.Begin();
            wizard.SelectMethod(CalibrationMethod.MouseAssisted);
            yield return Goto(WizardStep.DisplayMapping);
            bool editing = display == null || display.EditingViewport;
            bool suspended = Spray == null || Spray.paintingSuspended;
            if (display != null) display.SetViewport(new Rect(0.1f, 0.05f, 0.8f, 0.9f));
            yield return null;
            var m = display != null ? display.Mapping : default;
            bool square = display == null || Mathf.Abs(m.pixelsPerMetreX - m.pixelsPerMetreY) < 0.01f * m.pixelsPerMetreX;
            Check("K18 mouse display mapping: corners editable, painting paused, aspect preserved (no stretch)", editing && suspended && square,
                  display != null ? $"canvas rect {m.canvasPixelRect}, {m.pixelsPerMetreX:F1} / {m.pixelsPerMetreY:F1} px/m" : "no display manager");
            yield return Goto(WizardStep.TestPaint);
            bool mouseMode = calibration.router == null || calibration.router.mode == SprayInputMode.Mouse;
            bool canPaint = Spray == null || !Spray.paintingSuspended;
            Check("K19 mouse test painting step enables mouse painting and is labelled display-only (not physical 6DoF)",
                  mouseMode && canPaint && calibration.ValidationStatus == "DisplayMappingOnly" && calibration.HasPhysicalRegistration == registeredBefore,
                  $"mode {calibration.router?.mode}, status {calibration.ValidationStatus}, physical {calibration.HasPhysicalRegistration}");
            wizard.Cancel();
            display?.ResetViewport();
            yield return null;
        }

        IEnumerator TestProfileRoundTrip()
        {
            string dir = Path.Combine(Application.temporaryCachePath, "GraffitiCalibrationTest_" + DateTime.Now.Ticks);
            var store = new CalibrationProfileStore(dir);
            calibration.ApplyCanvasInTracking(truth);
            var p = calibration.CollectProfile("SequenceTest", "Simulated");
            bool saved = store.Save(p, false, out string m1);
            bool refused = !store.Save(calibration.CollectProfile("SequenceTest", "Simulated"), false, out _);
            var tsPos = calibration.trackingSpace.transform.position;
            calibration.trackingSpace.transform.position += new Vector3(1f, 0.5f, -0.3f);
            bool loaded = store.TryLoad("SequenceTest", out var back, out string m2);
            if (loaded) calibration.ApplyProfile(back);
            yield return null;
            float d = Vector3.Distance(calibration.trackingSpace.transform.position, tsPos) * 1000f;
            Check("K20 profile save -> load restores the calibration (JSON)", saved && loaded && d < 0.5f, $"{d:F3} mm; {m1}");
            Check("K21 saving over an existing profile without overwrite is refused", refused, "no silent overwrite");
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }

        IEnumerator TestDimensionChange()
        {
            var canvas = calibration.canvas;
            var surface = canvas.surface;
            Vector2 uv = new Vector2(0.3f, 0.62f);
            float before = PaintReadback.AlphaAtWorld(surface, canvas.UvToWorld(uv));
            float w = canvas.widthMeters, h = canvas.heightMeters;
            var px = canvas.displayResolution;
            canvas.SetDimensions(3f, 2.4f, new Vector2Int(1600, 1280)); // non-16:9 (5:4)
            yield return Frames(3);
            float after = PaintReadback.AlphaAtWorld(surface, canvas.UvToWorld(uv));
            bool hitOk = canvas.IntersectRay(canvas.UvToWorld(new Vector2(0.9f, 0.1f)) - canvas.transform.forward * 0.5f, canvas.transform.forward, out var hit);
            Check("K22 changing the canvas size (non-16:9) keeps the artwork in canvas UV", before > 0.3f && after > 0.3f, $"alpha {before:F2} -> {after:F2}");
            Check("K23 resized canvas maps rays to the new physical size", hitOk && Mathf.Abs(hit.uv.x - 0.9f) < 1e-3f && Mathf.Abs(hit.canvasMetres.x - 2.7f) < 1e-3f,
                  $"uv {hit.uv}, metres {hit.canvasMetres}");
            canvas.SetDimensions(w, h, px);
            yield return Frames(2);
        }
    }
}
