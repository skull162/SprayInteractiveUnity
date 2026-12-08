using System;
using System.Collections;
using System.Text;
using UnityEngine;
using Graffiti.PSMove;

namespace Graffiti.Tracking
{
    /// <summary>
    /// Deterministic V0.3 test sequence through the REAL 6DoF pipeline (simulated backend -> TrackingSpace ->
    /// filter -> nozzle ray -> SprayController -> GPU engine), measured by reading back the paint buffer.
    /// Wall scene: A translation, B rotation, C distance, D angle, E tracking loss, F recovery, H regression.
    /// 3D scene:   G curved geometry (+ camera independence).
    /// All data is SIMULATED and reported as such.
    /// </summary>
    public class SixDoFDiagnosticSequence : MonoBehaviour
    {
        public GraffitiManager manager;
        public SprayController controller;
        public SprayInputRouter router;
        public PSMoveConnectionManager connection;
        public PSMove6DoFInputProvider provider;
        public PSMoveInputProvider provider3DoF;
        public TrackingSpace trackingSpace;
        public GraffitiDiagnosticSequence v01Sequence;

        public bool Running { get; private set; }
        public string Report { get; private set; } = "";
        public int Passed { get; private set; }
        public int Failed { get; private set; }

        readonly StringBuilder log = new StringBuilder();
        SimulatedPSMoveBackend sim;

        public void Run()
        {
            if (Running) return;
            StartCoroutine(Sequence());
        }

        void Check(string name, bool ok, string detail)
        {
            if (ok) Passed++;
            else Failed++;
            log.Append(ok ? "PASS  " : "FAIL  ").Append(name).Append("   [").Append(detail).Append("]\n");
        }

        static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        static IEnumerator Seconds(float s)
        {
            float end = Time.time + s;
            while (Time.time < end) yield return null;
        }

        /// <summary>Places the simulated controller so that its calibrated nozzle sits at <paramref name="nozzleWorld"/> with world rotation <paramref name="rot"/>.</summary>
        Pose ControllerLocalForNozzle(Vector3 nozzleWorld, Quaternion rot)
        {
            Vector3 controllerWorld = nozzleWorld - rot * provider.nozzle.localOffset;
            return new Pose(trackingSpace.WorldToLocalPoint(controllerWorld), trackingSpace.WorldToLocalRotation(rot));
        }

        void PlaceNozzle(Vector3 nozzleWorld, Quaternion rot, bool valid = true)
        {
            var p = ControllerLocalForNozzle(nozzleWorld, rot);
            sim.SetTrackedPose(p.position, p.rotation, valid);
        }

        IEnumerator Spray(float seconds)
        {
            sim.SetTrigger(0);
            yield return Frames(3);
            sim.SetTrigger(255);
            yield return Seconds(seconds);
            sim.SetTrigger(0);
            yield return Frames(3);
        }

        IEnumerator Sequence()
        {
            Running = true;
            Passed = Failed = 0;
            log.Clear();
            log.Append("V0.3 6DoF diagnostic sequence — SIMULATED tracking data (not optical hardware) — ")
               .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append('\n');

            var oldMode = router.mode;
            var oldOriginPos = trackingSpace.OriginPosition;
            var oldOriginEuler = trackingSpace.OriginEuler;
            var oldFilter = provider.filter.mode;
            var oldNozzle = JsonUtility.ToJson(provider.nozzle);

            connection.SetBackend(PSMoveBackendType.Simulated);
            sim = connection.Simulator;
            router.SetMode(SprayInputMode.PSMove6DoF);
            trackingSpace.OriginPosition = new Vector3(0f, 0f, -2f);
            trackingSpace.OriginEuler = Vector3.zero;
            provider.filter.mode = PoseFilterMode.Raw;   // exact geometry; filtering is covered by EditMode tests
            provider.nozzle.localOffset = new Vector3(0f, 0f, 0.025f);
            provider.nozzle.localEuler = Vector3.zero;
            provider.nozzle.forwardAxis = LocalAxis.PosZ;
            manager.SetUIVisible(false);
            manager.ApplyPreset(0);
            manager.SelectPaletteColor(0);
            manager.ClearCanvasInstant();
            yield return Frames(5);

            bool wallScene = FindSurface("Graffiti Wall") != null;
            if (wallScene)
            {
                yield return TestTranslation();
                yield return TestRotation();
                // Footprint geometry is measured without the drip simulation (drips extend footprints downwards).
                bool drips = manager.brush.enableDrips;
                manager.brush.enableDrips = false;
                yield return TestDistance();
                yield return TestAngle();
                manager.brush.enableDrips = drips;
                yield return TestLossAndRecovery();
                yield return TestRegression();
            }
            else
            {
                yield return TestCurved();
            }

            sim.SetTrigger(0);
            provider.filter.mode = oldFilter;
            JsonUtility.FromJsonOverwrite(oldNozzle, provider.nozzle);
            trackingSpace.OriginPosition = oldOriginPos;
            trackingSpace.OriginEuler = oldOriginEuler;
            connection.SetBackend(PSMoveBackendType.PSMoveService);
            router.SetMode(oldMode);
            manager.SetUIVisible(true);

            log.Append($"Result: {Passed} passed, {Failed} failed\n");
            Report = log.ToString();
            Debug.Log("[6DoF tests]\n" + Report);
#if UNITY_EDITOR
            try
            {
                System.IO.File.WriteAllText(System.IO.Path.Combine(Application.dataPath, "Graffiti/Documentation/SixDoFTestReport_" +
                    (wallScene ? "Wall" : "3D") + ".txt"), Report);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Could not write report: " + e.Message);
            }
#endif
            Running = false;
        }

        PaintableSurface FindSurface(string name)
        {
            foreach (var s in PaintableSurface.Active)
                if (s.name == name) return s;
            return null;
        }

        // ---------------------------------------------------------------------------------------------
        // A. Translation: same orientation, moving nozzle -> hit follows the nozzle
        // ---------------------------------------------------------------------------------------------
        IEnumerator TestTranslation()
        {
            var rot = Quaternion.identity;               // nozzle points +Z, wall at z = 0
            float d = 0.25f, y = 3.9f;
            PlaceNozzle(new Vector3(-1.5f, y, -d), rot);
            yield return Frames(3);
            sim.SetTrigger(0);
            yield return Frames(2);
            float maxErr = 0f;
            int samples = 0;
            float x0 = -1.5f, x1 = -0.3f, dur = 1.2f;
            sim.PlayPosePath(t => ControllerLocalForNozzle(new Vector3(Mathf.Lerp(x0, x1, t / dur), y, -d), rot), t => t > 0.05f ? 1f : 0f, dur);
            while (sim.IsPlayingPosePath)
            {
                yield return null;
                if (controller.HasAim && provider.CanPaint)
                {
                    maxErr = Mathf.Max(maxErr, Mathf.Abs(controller.LastHit.point.x - provider.NozzlePosition.x), Mathf.Abs(controller.LastHit.point.y - provider.NozzlePosition.y));
                    samples++;
                }
            }
            sim.SetTrigger(0);
            yield return Frames(5);
            Check("A1 translation: hit point follows the nozzle (same orientation)", samples > 20 && maxErr < 0.003f, $"{samples} frames, max |hit - nozzle| {maxErr * 1000f:F2} mm");
            var surf = FindSurface("Graffiti Wall");
            float minCov = 1f;
            for (float x = -1.35f; x <= -0.45f; x += 0.05f) minCov = Mathf.Min(minCov, PaintReadback.AlphaAtWorld(surf, new Vector3(x, y, 0f)));
            Check("A2 translation stroke is continuous", minCov > 0.5f, $"min coverage along stroke {minCov:F2}");
        }

        // ---------------------------------------------------------------------------------------------
        // B. Rotation: fixed nozzle position, yaw sweep -> hit.x = nozzle.x + d * tan(yaw)
        // ---------------------------------------------------------------------------------------------
        IEnumerator TestRotation()
        {
            float d = 0.6f, y = 3.9f, x = 1.6f;
            Vector3 nozzleWorld = new Vector3(x, y, -d);
            float maxErr = 0f, posDrift = 0f;
            int samples = 0;
            float dur = 1.2f;
            PlaceNozzle(nozzleWorld, Quaternion.Euler(0f, -25f, 0f));
            yield return Frames(3);
            sim.PlayPosePath(t => ControllerLocalForNozzle(nozzleWorld, Quaternion.Euler(0f, Mathf.Lerp(-25f, 25f, t / dur), 0f)), t => t > 0.05f ? 1f : 0f, dur);
            while (sim.IsPlayingPosePath)
            {
                yield return null;
                if (!controller.HasAim || !provider.CanPaint) continue;
                float yaw = Mathf.Atan2(provider.NozzleDirection.x, provider.NozzleDirection.z);
                float expected = provider.NozzlePosition.x + d * Mathf.Tan(yaw);
                maxErr = Mathf.Max(maxErr, Mathf.Abs(controller.LastHit.point.x - expected));
                posDrift = Mathf.Max(posDrift, (provider.NozzlePosition - nozzleWorld).magnitude);
                samples++;
            }
            sim.SetTrigger(0);
            yield return Frames(5);
            Check("B1 rotation: hit = nozzle + d·tan(yaw) with the nozzle fixed", samples > 20 && maxErr < 0.003f && posDrift < 0.001f,
                  $"{samples} frames, max error {maxErr * 1000f:F2} mm, nozzle drift {posDrift * 1000f:F2} mm, sweep ±{d * Mathf.Tan(25f * Mathf.Deg2Rad):F2} m");
        }

        // ---------------------------------------------------------------------------------------------
        // C. Distance: radius grows, density falls, nothing beyond max + fade
        // ---------------------------------------------------------------------------------------------
        IEnumerator TestDistance()
        {
            var surf = FindSurface("Graffiti Wall");
            float[] distances = { 0.08f, 0.25f, 0.6f, 1.2f, 1.8f };
            float[] xs = { -3.1f, -1.9f, -0.5f, 1.2f, 3.1f };
            float y = 2.5f;
            var radii = new float[distances.Length];
            var effRadii = new float[distances.Length];
            var meanAlpha = new float[distances.Length];
            var sb = new StringBuilder();
            for (int i = 0; i < distances.Length; i++)
            {
                manager.ClearCanvasInstant();                      // isolate each burst (no drips / overspray from neighbours)
                PlaceNozzle(new Vector3(xs[i], y, -distances[i]), Quaternion.identity);
                yield return Frames(3);
                radii[i] = controller.LastRadius;
                var baseline = PaintReadback.Measure(surf, new Vector3(xs[i], y, 0f), 0.55f, 0.25f);
                long st = manager.Engine.TotalStamps;
                yield return Spray(0.3f);
                var m = PaintReadback.Measure(surf, new Vector3(xs[i], y, 0f), 0.55f, 0.25f);
                if (i == distances.Length - 1)
                    sb.Append($"[180cm: stamps {manager.Engine.TotalStamps - st}, baseline r {baseline.EquivalentRadius * 100f:F1}cm, deposition ×{controller.LastAmountScale:F2}, measured distance {controller.LastDistance * 100f:F0}cm] ");
                effRadii[i] = m.EquivalentRadius;
                meanAlpha[i] = PaintReadback.MeanAlphaInDisk(surf, new Vector3(xs[i], y, 0f), Mathf.Max(radii[i] * 0.5f, 0.01f));
                sb.Append($"d={distances[i] * 100f:F0}cm r_model={radii[i] * 100f:F1}cm r_painted={effRadii[i] * 100f:F1}cm coreα={meanAlpha[i]:F2}; ");
            }
            bool growing = true;
            for (int i = 1; i < 4; i++) growing &= radii[i] > radii[i - 1] && effRadii[i] > effRadii[i - 1];
            Check("C1 brush radius grows with measured distance (model and painted footprint)", growing, sb.ToString());
            Check("C2 pigment density falls with distance", meanAlpha[3] < meanAlpha[1] - 0.05f && meanAlpha[2] < meanAlpha[1],
                  $"mean coverage inside r/2: 25cm {meanAlpha[1]:F2}, 60cm {meanAlpha[2]:F2}, 120cm {meanAlpha[3]:F2}");
            Check("C3 no paint beyond max distance + fade", effRadii[4] < 0.005f, $"painted radius at 180 cm = {effRadii[4] * 100f:F2} cm (max {controller.physicalSpray.maxDistance} m + fade {controller.physicalSpray.fadeDistance} m)");
        }

        // ---------------------------------------------------------------------------------------------
        // D. Angle: circular at 0°, elongated along the projected direction at 60°, none at grazing
        // ---------------------------------------------------------------------------------------------
        IEnumerator TestAngle()
        {
            var surf = FindSurface("Graffiti Wall");
            float d = 0.35f, y = 1.2f;
            Vector3 targetA = new Vector3(-2.2f, y, 0f), targetB = new Vector3(0.2f, y, 0f), targetC = new Vector3(2.6f, y, 0f);

            manager.ClearCanvasInstant();
            PlaceNozzle(targetA - Vector3.forward * d, Quaternion.identity);
            yield return Frames(3);
            float scalePerp = controller.LastAmountScale;
            yield return Spray(0.06f);                                   // short burst: unsaturated density
            float coreA = PaintReadback.MeanAlphaInDisk(surf, targetA, controller.LastRadius * 0.5f);
            yield return Spray(0.25f);
            var a = PaintReadback.Measure(surf, targetA, 0.5f, 0.3f);

            var rot60 = Quaternion.Euler(0f, 60f, 0f);
            manager.ClearCanvasInstant();
            PlaceNozzle(targetB - rot60 * Vector3.forward * d, rot60);
            yield return Frames(3);
            float incidence = controller.LastIncidenceDegrees, scale60 = controller.LastAmountScale, elong = controller.LastElongation;
            yield return Spray(0.06f);
            float coreB = PaintReadback.MeanAlphaInDisk(surf, targetB, controller.LastRadius * 0.5f);
            yield return Spray(0.25f);
            var b = PaintReadback.Measure(surf, targetB, 0.8f, 0.3f);

            var rot86 = Quaternion.Euler(0f, 86f, 0f);
            manager.ClearCanvasInstant();
            PlaceNozzle(targetC - rot86 * Vector3.forward * d, rot86);
            yield return Frames(3);
            float inc86 = controller.LastIncidenceDegrees, scale86 = controller.LastAmountScale;
            long st86 = manager.Engine.TotalStamps;
            yield return Spray(0.3f);
            long stamps86 = manager.Engine.TotalStamps - st86;
            var c = PaintReadback.Measure(surf, targetC, 0.6f, 0.3f);

            Check("D1 perpendicular footprint is round", a.aspect < 1.3f, $"aspect {a.aspect:F2}, deposition ×{scalePerp:F2}");
            Check("D2 60° footprint is elongated along the projected spray direction",
                  b.aspect > 1.6f && b.aspect < 2.6f && Mathf.Abs(b.majorAxisAngleDeg) < 15f,
                  $"incidence {incidence:F0}°, model elongation {elong:F2}, painted aspect {b.aspect:F2}, major axis {b.majorAxisAngleDeg:F0}° from horizontal");
            Check("D3 oblique spray deposits less paint per area", scale60 < scalePerp && coreB < coreA,
                  $"deposition ×{scale60:F2} vs ×{scalePerp:F2}, mean coverage inside r/2 after 60 ms {coreB:F2} vs {coreA:F2}");
            Check("D4 grazing spray (86°) deposits nothing", c.EquivalentRadius < 0.005f && stamps86 == 0,
                  $"incidence {inc86:F1}°, deposition ×{scale86:F2}, {stamps86} stamps, painted radius {c.EquivalentRadius * 100f:F2} cm");
        }

        // ---------------------------------------------------------------------------------------------
        // E + F. Tracking loss while spraying, recovery elsewhere
        // ---------------------------------------------------------------------------------------------
        IEnumerator TestLossAndRecovery()
        {
            manager.ClearCanvasInstant();
            var surf = FindSurface("Graffiti Wall");
            float d = 0.25f, y = 0.6f, dur = 2.4f, xStart = -3.5f, xEnd = 3.5f;
            Func<float, float> X = t => Mathf.Lerp(xStart, xEnd, t / dur);
            PlaceNozzle(new Vector3(xStart, y, -d), Quaternion.identity);
            yield return Frames(3);
            sim.SetTrigger(0);
            yield return Frames(2);
            float tLoss = 0.8f, tRecover = 1.4f, tRelease = 1.75f, tRepress = 1.85f;
            sim.PlayPosePath(t => ControllerLocalForNozzle(new Vector3(X(t), y, -d), Quaternion.identity),
                             t => t < 0.05f ? 0f : (t >= tRelease && t < tRepress) ? 0f : 1f, dur);
            float start = Time.time;
            bool lostChecked = false, recoverChecked = false;
            long stampsAtLoss = 0, stampsDuringLoss = 0, stampsAfterRecoveryHeld = 0, stampsAtRecovery = 0;
            bool sprayingAfterLossFrame = true, stateLost = false;
            while (sim.IsPlayingPosePath)
            {
                float t = Time.time - start;
                if (!lostChecked && t >= tLoss)
                {
                    sim.SetOpticalTracking(false);
                    yield return null;                                   // the very next frame must not paint
                    sprayingAfterLossFrame = controller.IsSpraying;
                    stateLost = provider.State == SixDoFTrackingState.TrackingLost;
                    stampsAtLoss = manager.Engine.TotalStamps;
                    lostChecked = true;
                    continue;
                }
                if (lostChecked && !recoverChecked && t >= tRecover)
                {
                    stampsDuringLoss = manager.Engine.TotalStamps - stampsAtLoss;
                    sim.SetOpticalTracking(true);
                    stampsAtRecovery = manager.Engine.TotalStamps;
                    recoverChecked = true;
                }
                if (recoverChecked && t < tRelease) stampsAfterRecoveryHeld = manager.Engine.TotalStamps - stampsAtRecovery;
                yield return null;
            }
            sim.SetTrigger(0);
            yield return Frames(5);

            float xLoss = X(tLoss), xRec = X(tRecover), xResume = X(tRepress);
            float maxGap = 0f;
            for (float x = xLoss + 0.25f; x <= xResume - 0.25f; x += 0.04f) maxGap = Mathf.Max(maxGap, PaintReadback.AlphaAtWorld(surf, new Vector3(x, y, 0f)));
            float before = 1f;
            for (float x = xStart + 0.4f; x <= xLoss - 0.25f; x += 0.05f) before = Mathf.Min(before, PaintReadback.AlphaAtWorld(surf, new Vector3(x, y, 0f)));
            float after = 1f;
            for (float x = xResume + 0.3f; x <= xEnd - 0.3f; x += 0.05f) after = Mathf.Min(after, PaintReadback.AlphaAtWorld(surf, new Vector3(x, y, 0f)));

            Check("E1 tracking loss stops painting on the next frame", !sprayingAfterLossFrame && stateLost, $"spraying after loss frame: {sprayingAfterLossFrame}, state lost: {stateLost}");
            Check("E2 no stamps while tracking is lost", stampsDuringLoss == 0, $"{stampsDuringLoss} stamps during {(tRecover - tLoss) * 1000f:F0} ms loss");
            Check("F1 recovery with the trigger still held does not paint", stampsAfterRecoveryHeld == 0, $"{stampsAfterRecoveryHeld} stamps before the fresh press");
            Check("F2 no connecting line between loss and resume points", maxGap < 0.05f, $"max coverage between x={xLoss + 0.25f:F2} and {xResume - 0.25f:F2}: {maxGap:F3}");
            Check("F3 painting before loss and after a fresh press is intact", before > 0.5f && after > 0.5f, $"min coverage before {before:F2}, after {after:F2}");
        }

        // ---------------------------------------------------------------------------------------------
        // G. Curved geometry (3D scene)
        // ---------------------------------------------------------------------------------------------
        IEnumerator TestCurved()
        {
            var body = FindSurface("Body");
            if (body == null)
            {
                Check("G curved surface present", false, "no 'Body' PaintableSurface in this scene");
                yield break;
            }
            // Car side faces -Z (body half-width ~0.84 m). Nozzle 35 cm from the side, sweeping along the car
            // while yawing and pitching so the ray meets the curved panels at changing angles.
            trackingSpace.OriginPosition = new Vector3(0f, 0f, -2.5f);
            float dur = 2.4f;
            Func<float, Pose> path = t =>
            {
                float u = t / dur;
                var nozzle = new Vector3(Mathf.Lerp(-1.7f, 1.7f, u), 0.75f + 0.25f * Mathf.Sin(u * 6.28f), -1.2f);
                var rot = Quaternion.Euler(-12f * Mathf.Sin(u * 9f), 18f * Mathf.Sin(u * 5f), 0f);
                return ControllerLocalForNozzle(nozzle, rot);
            };
            PlaceNozzle(new Vector3(-1.7f, 0.75f, -1.2f), Quaternion.identity);
            yield return Frames(3);
            sim.SetTrigger(0);
            yield return Frames(2);
            sim.PlayPosePath(path, t => t > 0.05f ? 1f : 0f, dur);
            int frames = 0, onBody = 0, painted = 0;
            float minN = 1f, maxN = -1f, minD = 99f, maxD = 0f;
            var checkPoints = new Vector3[8];
            var checkNormals = new Vector3[8];
            int nCheck = 0;
            while (sim.IsPlayingPosePath)
            {
                yield return null;
                if (!provider.CanPaint) continue;
                frames++;
                if (controller.HasAim && controller.LastHit.surface == body)
                {
                    onBody++;
                    minN = Mathf.Min(minN, controller.LastHit.normal.y);
                    maxN = Mathf.Max(maxN, controller.LastHit.normal.y);
                    minD = Mathf.Min(minD, controller.LastDistance);
                    maxD = Mathf.Max(maxD, controller.LastDistance);
                    if (frames % 25 == 0 && nCheck < checkPoints.Length)
                    {
                        checkNormals[nCheck] = controller.LastHit.normal;
                        checkPoints[nCheck++] = controller.LastHit.point;
                    }
                }
            }
            sim.SetTrigger(0);
            yield return Frames(5);
            for (int i = 0; i < nCheck; i++)
                if (PaintReadback.AlphaAtWorld(body, checkPoints[i], checkNormals[i]) > 0.4f) painted++;
            Check("G1 nozzle rays hit the curved body geometry", frames > 30 && onBody > frames * 0.8f, $"{onBody}/{frames} frames on Body");
            Check("G2 surface normals vary along the stroke (curved geometry)", maxN - minN > 0.15f, $"normal.y range {minN:F2}..{maxN:F2}, distance {minD * 100f:F0}..{maxD * 100f:F0} cm");
            Check("G3 paint exists at the 3D hit points (geometry-attached)", nCheck > 3 && painted == nCheck, $"{painted}/{nCheck} sampled hit points painted");

            float before = PaintReadback.RegionChecksum(body);
            var orbit = FindAnyObjectByType<OrbitCameraController>();
            if (orbit != null)
            {
                orbit.yaw += 120f;
                orbit.pitch = 35f;
            }
            yield return Seconds(0.6f);
            float after = PaintReadback.RegionChecksum(body);
            Check("G4 moving the camera does not change the painting (paint lives on the mesh)", Mathf.Abs(before - after) < 1e-3f * Mathf.Max(1f, before),
                  $"paint checksum {before:F1} -> {after:F1}");
        }

        // ---------------------------------------------------------------------------------------------
        // H. Regression: V0.2 3DoF + mouse routing in the same scene, V0.1 sequence engine path
        // ---------------------------------------------------------------------------------------------
        IEnumerator TestRegression()
        {
            router.SetMode(SprayInputMode.PSMove);
            sim.SetPose(0f, 0f, 0f);
            yield return Frames(3);
            if (provider3DoF != null) provider3DoF.Recenter();
            yield return Frames(2);
            bool centred = controller.HasAim && Mathf.Abs(controller.LastHit.uv.x - 0.5f) < 0.03f && Mathf.Abs(controller.LastHit.uv.y - 0.5f) < 0.03f;
            long s0 = manager.Engine.TotalStamps;
            yield return Spray(0.3f);
            long s3 = manager.Engine.TotalStamps - s0;
            Check("H1 V0.2 3DoF mode still aims (recenter -> canvas centre) and paints", centred && s3 > 0 && !controller.PhysicalMode,
                  $"uv {controller.LastHit.uv}, {s3} stamps, physical mode {controller.PhysicalMode}");

            router.SetMode(SprayInputMode.Mouse);
            yield return Frames(2);
            Check("H2 mouse mode selectable", router.ActiveSourceName == "Mouse", router.ActiveSourceName);

            if (v01Sequence != null)
            {
                v01Sequence.screenshotPath = "";
                long before = manager.Engine.TotalStamps;
                v01Sequence.Run();
                yield return null;
                while (v01Sequence.Running) yield return null;
                long stamps = manager.Engine.TotalStamps - before;
                Check("H3 V0.1 diagnostic painting sequence runs on the same engine", stamps > 5000, $"{stamps} stamps; {v01Sequence.LastReport}");
            }
            router.SetMode(SprayInputMode.PSMove6DoF);
            yield return Frames(2);
        }
    }

    /// <summary>Test-only GPU readback of a surface's paint buffer (synchronous; never used while painting normally).</summary>
    public static class PaintReadback
    {
        public struct Footprint
        {
            public int coveredTexels;
            public float area;
            public float meanAlpha;
            public float aspect;
            public float majorAxisAngleDeg;
            public float EquivalentRadius => Mathf.Sqrt(area / Mathf.PI);
        }

        static Texture2D scratch;

        static Color[] Read(PaintableSurface s, RectInt r)
        {
            var rt = s.Buffers.Paint;
            if (scratch == null || scratch.width != r.width || scratch.height != r.height)
            {
                if (scratch != null) UnityEngine.Object.Destroy(scratch);
                scratch = new Texture2D(r.width, r.height, TextureFormat.RGBAFloat, false, true);
            }
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            scratch.ReadPixels(new Rect(r.x, r.y, r.width, r.height), 0, 0);
            scratch.Apply();
            RenderTexture.active = prev;
            return scratch.GetPixels();
        }

        /// <summary>Paint texel under a world point: raycast back onto the surface collider along the given normal.</summary>
        static bool WorldToTexel(PaintableSurface s, Vector3 world, Vector3 normal, out Vector2Int texel)
        {
            texel = default;
            int res = s.Buffers.resolution;
            if (s.paintCollider == null || !s.paintCollider.Raycast(new Ray(world + normal * 0.05f, -normal), out var hit, 0.2f)) return false;
            texel = new Vector2Int(Mathf.Clamp((int)(hit.textureCoord.x * res), 0, res - 1), Mathf.Clamp((int)(hit.textureCoord.y * res), 0, res - 1));
            return true;
        }

        /// <summary>Visible-side normal of the flat test wall (the wall mesh faces -Z of its transform).</summary>
        public static Vector3 WallNormal(PaintableSurface s) => -s.transform.forward;

        public static float AlphaAtWorld(PaintableSurface s, Vector3 world) => s == null ? 0f : AlphaAtWorld(s, world, WallNormal(s));

        public static float AlphaAtWorld(PaintableSurface s, Vector3 world, Vector3 normal)
        {
            if (s == null || !s.HasBuffers || !WorldToTexel(s, world, normal, out var t)) return 0f;
            int res = s.Buffers.resolution;
            var r = new RectInt(Mathf.Clamp(t.x - 1, 0, res - 3), Mathf.Clamp(t.y - 1, 0, res - 3), 3, 3);
            var px = Read(s, r);
            float a = 0f;
            foreach (var p in px) a = Mathf.Max(a, p.a);
            return a;
        }

        /// <summary>Second-moment footprint analysis in metres on the flat wall (texel size from its bounds).</summary>
        public static Footprint Measure(PaintableSurface s, Vector3 centreWorld, float halfSizeMetres, float alphaThreshold)
        {
            var f = new Footprint { aspect = 1f };
            if (s == null || !s.HasBuffers || !WorldToTexel(s, centreWorld, WallNormal(s), out var c)) return f;
            int res = s.Buffers.resolution;
            var b = s.GetComponent<Renderer>().bounds;
            float mx = b.size.x / res, my = b.size.y / res;   // wall UV spans its bounds in X and Y
            int hx = Mathf.CeilToInt(halfSizeMetres / mx), hy = Mathf.CeilToInt(halfSizeMetres / my);
            var r = new RectInt(Mathf.Clamp(c.x - hx, 0, res - 1), Mathf.Clamp(c.y - hy, 0, res - 1), 0, 0);
            r.width = Mathf.Min(2 * hx, res - r.x);
            r.height = Mathf.Min(2 * hy, res - r.y);
            var px = Read(s, r);
            double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0, sa = 0;
            int n = 0;
            for (int y = 0; y < r.height; y++)
            for (int x = 0; x < r.width; x++)
            {
                float a = px[y * r.width + x].a;
                if (a < alphaThreshold) continue;
                double wx = x * mx, wy = y * my;
                sx += wx; sy += wy; sxx += wx * wx; syy += wy * wy; sxy += wx * wy; sa += a;
                n++;
            }
            f.coveredTexels = n;
            f.area = n * mx * my;
            if (n < 10) return f;
            f.meanAlpha = (float)(sa / n);
            double cx = sx / n, cy = sy / n;
            double vxx = sxx / n - cx * cx, vyy = syy / n - cy * cy, vxy = sxy / n - cx * cy;
            double tr = vxx + vyy, det = vxx * vyy - vxy * vxy;
            double disc = Math.Sqrt(Math.Max(tr * tr / 4 - det, 0));
            double l1 = tr / 2 + disc, l2 = Math.Max(tr / 2 - disc, 1e-12);
            f.aspect = (float)Math.Sqrt(l1 / l2);
            f.majorAxisAngleDeg = (float)(0.5 * Math.Atan2(2 * vxy, vxx - vyy) * Mathf.Rad2Deg);
            return f;
        }

        /// <summary>Mean alpha of all texels within <paramref name="radius"/> metres of the centre (flat wall).</summary>
        public static float MeanAlphaInDisk(PaintableSurface s, Vector3 centreWorld, float radius)
        {
            if (s == null || !s.HasBuffers || !WorldToTexel(s, centreWorld, WallNormal(s), out var c)) return 0f;
            int res = s.Buffers.resolution;
            var b = s.GetComponent<Renderer>().bounds;
            float mx = b.size.x / res, my = b.size.y / res;
            int hx = Mathf.Max(1, Mathf.CeilToInt(radius / mx)), hy = Mathf.Max(1, Mathf.CeilToInt(radius / my));
            var r = new RectInt(Mathf.Clamp(c.x - hx, 0, res - 1), Mathf.Clamp(c.y - hy, 0, res - 1), 0, 0);
            r.width = Mathf.Min(2 * hx, res - r.x);
            r.height = Mathf.Min(2 * hy, res - r.y);
            var px = Read(s, r);
            double sum = 0;
            int n = 0;
            for (int y = 0; y < r.height; y++)
            for (int x = 0; x < r.width; x++)
            {
                float dx = (x + r.x - c.x) * mx, dy = (y + r.y - c.y) * my;
                if (dx * dx + dy * dy > radius * radius) continue;
                sum += px[y * r.width + x].a;
                n++;
            }
            return n > 0 ? (float)(sum / n) : 0f;
        }

        /// <summary>Sum of alpha over the whole paint buffer (downsampled read), to prove the paint is camera independent.</summary>
        public static float RegionChecksum(PaintableSurface s)
        {
            if (s == null || !s.HasBuffers) return 0f;
            int res = s.Buffers.resolution;
            var px = Read(s, new RectInt(0, 0, res, res));
            double sum = 0;
            for (int i = 0; i < px.Length; i += 7) sum += px[i].a;
            return (float)sum;
        }
    }
}
