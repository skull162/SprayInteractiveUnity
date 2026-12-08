using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using Graffiti.Calibration;
using Graffiti.Tracking;

namespace Graffiti.Tests
{
    /// <summary>
    /// Deterministic V0.4 calibration tests with SIMULATED measurements (seeded noise). They verify the software;
    /// physical accuracy requires the hardware procedure in V04_Physical_Calibration.md.
    /// </summary>
    public class CalibrationTests
    {
        static readonly List<Vector2> Targets = CalibrationManager.DefaultCalibrationTargets(0.08f);

        static CanvasPose TruePose() => new CanvasPose(new Vector3(0.12f, 1.35f, 2.4f), Quaternion.Euler(3f, -12f, 1.5f));

        static float Gauss(System.Random r)
        {
            double u1 = 1.0 - r.NextDouble(), u2 = r.NextDouble();
            return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }

        static List<CalibrationObservation> Points(CanvasPose pose, float w, float h, float noiseMm, int seed, float standoff = 0f, List<Vector2> targets = null)
        {
            var r = new System.Random(seed);
            var list = new List<CalibrationObservation>();
            targets = targets ?? Targets;
            for (int i = 0; i < targets.Count; i++)
            {
                Vector3 p = pose.CanvasToFrame(CanvasCalibrationSolver.ModelPoint(targets[i], w, h, -standoff));
                p += new Vector3(Gauss(r), Gauss(r), Gauss(r)) * noiseMm / 1000f;
                Vector3 dir = pose.CanvasDirToFrame(Vector3.forward);
                list.Add(new CalibrationObservation
                {
                    kind = ObservationKind.Point.ToString(),
                    targetIndex = i,
                    targetName = "T" + i,
                    targetUv = targets[i],
                    position = p,
                    direction = dir,
                    controllerPosition = p - dir * 0.15f,
                    positionStdMm = Mathf.Max(noiseMm, 0.5f),
                    sampleCount = 30
                });
            }
            return list;
        }

        static List<CalibrationObservation> Rays(CanvasPose pose, float w, float h, float noiseMm, float noiseDeg, int seed, Vector3[] stations)
        {
            var r = new System.Random(seed);
            var list = new List<CalibrationObservation>();
            for (int i = 0; i < Targets.Count; i++)
            {
                foreach (var st in stations)
                {
                    Vector3 p = pose.CanvasToFrame(CanvasCalibrationSolver.ModelPoint(Targets[i], w, h));
                    Vector3 o = pose.CanvasToFrame(st) + new Vector3(Gauss(r), Gauss(r), Gauss(r)) * noiseMm / 1000f;
                    Vector3 d = Quaternion.Euler(Gauss(r) * noiseDeg, Gauss(r) * noiseDeg, 0f) * (p - o).normalized;
                    list.Add(new CalibrationObservation { kind = ObservationKind.Ray.ToString(), targetIndex = i, targetName = "T" + i, targetUv = Targets[i], position = o, direction = d });
                }
            }
            return list;
        }

        static float CornerError(CanvasPose a, CanvasPose b, float w, float h)
        {
            float m = 0f;
            for (int i = 0; i < 4; i++)
            {
                var q = CanvasCalibrationSolver.ModelPoint(new Vector2(i == 1 || i == 2 ? 1 : 0, i >= 2 ? 1 : 0), w, h);
                m = Mathf.Max(m, Vector3.Distance(a.CanvasToFrame(q), b.CanvasToFrame(q)));
            }
            return m;
        }

        // ------------------------------------------------------------------ coordinate transforms

        [Test]
        public void Coordinates_CanvasPoseRoundTripAndUvLayout()
        {
            var pose = TruePose();
            var q = new Vector3(0.7f, -0.3f, 0.05f);
            Assert.That(Vector3.Distance(pose.FrameToCanvas(pose.CanvasToFrame(q)), q), Is.LessThan(1e-5f));
            // UV (0,0) = bottom-left, (1,1) = top-right; +X right, +Y up.
            Assert.AreEqual(new Vector3(-2f, -1.125f, 0f), CanvasCalibrationSolver.ModelPoint(Vector2.zero, 4f, 2.25f));
            Assert.AreEqual(new Vector3(2f, 1.125f, 0f), CanvasCalibrationSolver.ModelPoint(Vector2.one, 4f, 2.25f));
            // Front normal faces the viewer (-Z of canvas space).
            Assert.That(Vector3.Distance(CanvasPose.Identity.FrontNormal, Vector3.back), Is.LessThan(1e-6f));
        }

        [Test]
        public void Coordinates_TrackingSourceToCanvasChainHasNoExtraFlip()
        {
            // A PSMoveService point 1 m in front of the origin (source +Z towards the user = -Z Unity) must land
            // 1 m in front of an identity canvas at the tracking origin, i.e. on its viewer side.
            Vector3 local = TrackingSpace.SourceToLocalPosition(0f, 0f, 100f, 0.01f, TrackingAxisConvention.PSMoveServiceRightHanded);
            Assert.That(Vector3.Distance(local, new Vector3(0f, 0f, -1f)), Is.LessThan(1e-6f));
            Assert.Less(CanvasPose.Identity.FrameToCanvas(local).z, 0f);
        }

        [Test]
        public void Canvas_CornerMappingWithPhysicalCanvasDefinition()
        {
            var go = new GameObject("canvas");
            try
            {
                go.transform.SetPositionAndRotation(new Vector3(1f, 2f, 3f), Quaternion.Euler(0f, 30f, 0f));
                var c = go.AddComponent<PhysicalCanvasDefinition>();
                c.widthMeters = 3f;
                c.heightMeters = 2.4f; // 5:4, not 16:9
                Assert.That(Vector3.Distance(c.BottomLeft, go.transform.TransformPoint(new Vector3(-1.5f, -1.2f, 0f))), Is.LessThan(1e-5f));
                Assert.That(Vector3.Distance(c.TopRight, go.transform.TransformPoint(new Vector3(1.5f, 1.2f, 0f))), Is.LessThan(1e-5f));
                Assert.That(Vector3.Distance(c.BottomRight, go.transform.TransformPoint(new Vector3(1.5f, -1.2f, 0f))), Is.LessThan(1e-5f));
                Assert.That(c.AspectRatio, Is.EqualTo(1.25f).Within(1e-5f));
                Assert.That(Vector3.Dot(c.SurfaceNormal, -go.transform.forward), Is.EqualTo(1f).Within(1e-5f));
                Assert.That(Vector2.Distance(c.MetresToUv(c.UvToMetres(new Vector2(0.2f, 0.9f))), new Vector2(0.2f, 0.9f)), Is.LessThan(1e-6f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void RayPlane_IntersectionDistanceIncidenceAndRejections()
        {
            var go = new GameObject("canvas");
            try
            {
                go.transform.position = new Vector3(0f, 1f, 0f);
                var c = go.AddComponent<PhysicalCanvasDefinition>();
                c.widthMeters = 2f;
                c.heightMeters = 1.125f;
                // 45° ray from 1 m in front hitting the centre.
                Vector3 dir = Quaternion.Euler(0f, 45f, 0f) * Vector3.forward;
                Vector3 origin = c.Center - dir * Mathf.Sqrt(2f);
                Assert.IsTrue(c.IntersectRay(origin, dir, out var h));
                Assert.IsTrue(h.inside);
                Assert.That(Vector2.Distance(h.uv, new Vector2(0.5f, 0.5f)), Is.LessThan(1e-4f));
                Assert.That(h.distance, Is.EqualTo(Mathf.Sqrt(2f)).Within(1e-4f));
                Assert.That(h.incidenceDegrees, Is.EqualTo(45f).Within(0.01f));
                // Outside the canvas: valid plane hit but flagged outside.
                Assert.IsTrue(c.IntersectRay(new Vector3(1.5f, 1f, -1f), Vector3.forward, out var o));
                Assert.IsFalse(o.inside);
                // Pointing away, parallel, behind the canvas: rejected.
                Assert.IsFalse(c.IntersectRay(new Vector3(0f, 1f, -1f), Vector3.back, out _));
                Assert.IsFalse(c.IntersectRay(new Vector3(0f, 1f, -1f), Vector3.right, out _));
                Assert.IsFalse(c.IntersectRay(new Vector3(0f, 1f, 0.5f), Vector3.forward, out _));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ------------------------------------------------------------------ point registration

        [Test]
        public void Points_KnownTranslationOnly()
        {
            var pose = new CanvasPose(new Vector3(0.3f, 1.2f, 2f), Quaternion.identity);
            var r = CanvasCalibrationSolver.SolvePoints(Points(pose, 4f, 2.25f, 0f, 1), 4f, 2.25f, new SolverSettings());
            Assert.IsTrue(r.success, r.Summary());
            Assert.That(Vector3.Distance(r.canvasInTracking.position, pose.position), Is.LessThan(1e-4f));
            Assert.That(CanvasPose.AngleDifference(r.canvasInTracking, pose), Is.LessThan(0.01f));
        }

        [Test]
        public void Points_KnownRotationAndTranslation()
        {
            var pose = TruePose();
            var r = CanvasCalibrationSolver.SolvePoints(Points(pose, 4f, 2.25f, 0f, 1), 4f, 2.25f, new SolverSettings());
            Assert.IsTrue(r.success, r.Summary());
            Assert.That(CornerError(r.canvasInTracking, pose, 4f, 2.25f), Is.LessThan(1e-4f));
            // Axes orthonormal by construction.
            var R = r.canvasInTracking.rotation;
            Assert.That(Mathf.Abs(Vector3.Dot(R * Vector3.right, R * Vector3.up)), Is.LessThan(1e-5f));
        }

        [TestCase(0.5313f, 0.2989f)]   // desktop monitor
        [TestCase(2f, 1.125f)]
        [TestCase(8f, 4.5f)]
        [TestCase(3f, 2.4f)]           // 5:4
        [TestCase(1f, 1f)]             // square
        [TestCase(1.2f, 2f)]           // portrait
        public void Points_DifferentDimensionsAndAspectRatios(float w, float h)
        {
            var pose = TruePose();
            var r = CanvasCalibrationSolver.SolvePoints(Points(pose, w, h, 1f, 7), w, h, new SolverSettings { minPointSeparation = 0.02f });
            Assert.IsTrue(r.success, r.Summary());
            Assert.That(CornerError(r.canvasInTracking, pose, w, h), Is.LessThan(0.004f), r.Summary());
        }

        [Test]
        public void Points_ProbeStandoffIsModelled()
        {
            var pose = TruePose();
            var s = new SolverSettings { probeStandoff = 0.03f };
            var r = CanvasCalibrationSolver.SolvePoints(Points(pose, 2f, 1.125f, 0f, 3, 0.03f), 2f, 1.125f, s);
            Assert.IsTrue(r.success, r.Summary());
            Assert.That(CornerError(r.canvasInTracking, pose, 2f, 1.125f), Is.LessThan(1e-4f));
        }

        [Test]
        public void Points_NoisyMeasurements()
        {
            var pose = TruePose();
            var r = CanvasCalibrationSolver.SolvePoints(Points(pose, 4f, 2.25f, 3f, 11), 4f, 2.25f, new SolverSettings());
            Assert.IsTrue(r.success, r.Summary());
            Assert.That(CornerError(r.canvasInTracking, pose, 4f, 2.25f), Is.LessThan(0.01f));
            Assert.That(r.rmsResidualMm, Is.GreaterThan(0.5f).And.LessThan(8f));
        }

        [Test]
        public void Points_OutlierIsRejected()
        {
            var pose = TruePose();
            var targets = new List<Vector2>(Targets) { new Vector2(0.3f, 0.7f), new Vector2(0.7f, 0.3f) };
            var obs = Points(pose, 4f, 2.25f, 1f, 5, 0f, targets);
            obs[2].position += new Vector3(0.12f, -0.05f, 0.04f); // one bad capture (13.5 cm)
            var r = CanvasCalibrationSolver.SolvePoints(obs, 4f, 2.25f, new SolverSettings());
            Assert.IsTrue(r.success, r.Summary());
            Assert.IsTrue(obs[2].rejectedAsOutlier);
            Assert.AreEqual(1, r.rejectedObservations);
            Assert.That(CornerError(r.canvasInTracking, pose, 4f, 2.25f), Is.LessThan(0.005f));
        }

        [Test]
        public void Points_MirroredCoordinatesDetected()
        {
            var obs = Points(TruePose(), 4f, 2.25f, 0.5f, 2);
            // Operator swapped left and right: BL<->BR, TL<->TR measured positions.
            (obs[0].position, obs[1].position) = (obs[1].position, obs[0].position);
            (obs[2].position, obs[3].position) = (obs[3].position, obs[2].position);
            var r = CanvasCalibrationSolver.SolvePoints(obs, 4f, 2.25f, new SolverSettings());
            Assert.IsFalse(r.success);
            Assert.AreEqual(CalibrationIssue.MirroredCoordinates, r.issue, r.Summary());
        }

        [Test]
        public void Points_IncorrectCornerOrderDetected()
        {
            var obs = Points(TruePose(), 4f, 2.25f, 0.5f, 2);
            // Rotated by one corner (BL measured at BR's place, ...).
            var p = new[] { obs[0].position, obs[1].position, obs[2].position, obs[3].position };
            for (int i = 0; i < 4; i++) obs[i].position = p[(i + 1) % 4];
            var r = CanvasCalibrationSolver.SolvePoints(obs, 4f, 2.25f, new SolverSettings());
            Assert.IsFalse(r.success);
            Assert.AreEqual(CalibrationIssue.IncorrectCornerOrder, r.issue, r.Summary());
        }

        [Test]
        public void Points_UpsideDownOrderDetected()
        {
            var obs = Points(TruePose(), 4f, 2.25f, 0.5f, 2);
            var p = new[] { obs[0].position, obs[1].position, obs[2].position, obs[3].position };
            for (int i = 0; i < 4; i++) obs[i].position = p[(i + 2) % 4]; // 180°: fits perfectly but upside down
            var r = CanvasCalibrationSolver.SolvePoints(obs, 4f, 2.25f, new SolverSettings());
            Assert.IsFalse(r.success);
            Assert.AreEqual(CalibrationIssue.IncorrectCornerOrder, r.issue, r.Summary());
        }

        [Test]
        public void Points_ReversedNormalDetected()
        {
            var pose = TruePose();
            var obs = Points(pose, 4f, 2.25f, 0f, 2);
            foreach (var o in obs) o.direction = -o.direction; // operator in front, but the nozzle points away from the screen
            var r = CanvasCalibrationSolver.SolvePoints(obs, 4f, 2.25f, new SolverSettings());
            Assert.IsFalse(r.success);
            Assert.AreEqual(CalibrationIssue.ReversedNormal, r.issue, r.Summary());
        }

        [Test]
        public void Points_InvalidInputsRejected()
        {
            var s = new SolverSettings();
            var obs = Points(TruePose(), 4f, 2.25f, 0f, 2);
            Assert.AreEqual(CalibrationIssue.InvalidDimensions, CanvasCalibrationSolver.SolvePoints(obs, 0f, 2f, s).issue);
            Assert.AreEqual(CalibrationIssue.InsufficientObservations, CanvasCalibrationSolver.SolvePoints(obs.GetRange(0, 2), 4f, 2.25f, s).issue);

            var dup = Points(TruePose(), 4f, 2.25f, 0f, 2);
            dup[1].position = dup[0].position + Vector3.one * 0.001f;
            Assert.AreEqual(CalibrationIssue.DuplicatePoints, CanvasCalibrationSolver.SolvePoints(dup, 4f, 2.25f, s).issue);

            var twice = Points(TruePose(), 4f, 2.25f, 0f, 2);
            twice[4].targetIndex = 0;
            Assert.AreEqual(CalibrationIssue.DuplicatePoints, CanvasCalibrationSolver.SolvePoints(twice, 4f, 2.25f, s).issue);

            var line = new List<Vector2> { new Vector2(0.1f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.9f, 0.5f) };
            Assert.AreEqual(CalibrationIssue.CollinearTargets, CanvasCalibrationSolver.SolvePoints(Points(TruePose(), 4f, 2.25f, 0f, 2, 0f, line), 4f, 2.25f, s).issue);

            // Configured 4 m but the real screen is 3.6 m wide (10 % off).
            var wrongSize = Points(TruePose(), 3.6f, 2.025f, 0f, 2);
            Assert.AreEqual(CalibrationIssue.DimensionMismatch, CanvasCalibrationSolver.SolvePoints(wrongSize, 4f, 2.25f, s).issue);

            // Frozen tracking: every capture at nearly the same place.
            var frozen = Points(TruePose(), 4f, 2.25f, 0f, 2);
            for (int i = 0; i < frozen.Count; i++) frozen[i].position = frozen[0].position + new Vector3(i * 0.06f, 0f, 0f);
            Assert.IsFalse(CanvasCalibrationSolver.SolvePoints(frozen, 4f, 2.25f, s).success);
        }

        [Test]
        public void Points_ExcessiveResidualRejected()
        {
            var r = CanvasCalibrationSolver.SolvePoints(Points(TruePose(), 4f, 2.25f, 25f, 9), 4f, 2.25f, new SolverSettings { maxResidualRmsMm = 10f, outlierThresholdMm = 500f });
            Assert.IsFalse(r.success);
            Assert.AreEqual(CalibrationIssue.ExcessiveResidual, r.issue, r.Summary());
        }

        // ------------------------------------------------------------------ ray-based

        static readonly Vector3[] TwoStations = { new Vector3(-1.2f, 0.2f, -1.5f), new Vector3(1.1f, -0.3f, -1.2f) };

        [Test]
        public void Rays_RecoversPoseFromTwoPositions()
        {
            var pose = TruePose();
            var r = CanvasCalibrationSolver.SolveRays(Rays(pose, 4f, 2.25f, 1f, 0.05f, 21, TwoStations), 4f, 2.25f, new SolverSettings());
            Assert.IsTrue(r.success, r.Summary());
            Assert.That(CornerError(r.canvasInTracking, pose, 4f, 2.25f), Is.LessThan(0.008f), r.Summary());
            Assert.That(r.uncertaintyMm, Is.GreaterThan(0f).And.LessThan(25f));
            Assert.That(r.uncertaintyDeg, Is.GreaterThan(0f));
        }

        [Test]
        public void Rays_NoiseFreeIsExact()
        {
            var pose = TruePose();
            var r = CanvasCalibrationSolver.SolveRays(Rays(pose, 2f, 1.125f, 0f, 0f, 1, TwoStations), 2f, 1.125f, new SolverSettings());
            Assert.IsTrue(r.success, r.Summary());
            Assert.That(CornerError(r.canvasInTracking, pose, 2f, 1.125f), Is.LessThan(5e-4f));
        }

        [Test]
        public void Rays_DegenerateConfigurationsRejected()
        {
            var pose = TruePose();
            var s = new SolverSettings();
            // Single viewpoint: all rays from one place.
            var single = Rays(pose, 4f, 2.25f, 0f, 0f, 1, new[] { new Vector3(0f, 0f, -1.5f), new Vector3(0.05f, 0f, -1.5f) });
            var r1 = CanvasCalibrationSolver.SolveRays(single, 4f, 2.25f, s);
            Assert.IsFalse(r1.success);
            Assert.AreEqual(CalibrationIssue.DegenerateConfiguration, r1.issue, r1.Summary());
            // Too few rays.
            var few = Rays(pose, 4f, 2.25f, 0f, 0f, 1, TwoStations).GetRange(0, 4);
            Assert.AreEqual(CalibrationIssue.InsufficientObservations, CanvasCalibrationSolver.SolveRays(few, 4f, 2.25f, s).issue);
            // All rays at one target.
            var one = Rays(pose, 4f, 2.25f, 0f, 0f, 1, new[] { new Vector3(-1f, 0f, -1.5f), new Vector3(1f, 0f, -1.5f), new Vector3(0f, 1f, -1.5f), new Vector3(0f, -1f, -2f) });
            one.RemoveAll(o => o.targetIndex > 1);
            foreach (var o in one) o.targetIndex = 0;
            Assert.IsFalse(CanvasCalibrationSolver.SolveRays(one, 4f, 2.25f, s).success);
        }

        [Test]
        public void Rays_WeakGeometryReportsHighUncertainty()
        {
            var pose = TruePose();
            // Two stations only 30 cm apart, 6 m away: depth poorly constrained.
            var far = Rays(pose, 4f, 2.25f, 2f, 0.3f, 4, new[] { new Vector3(-0.15f, 0f, -6f), new Vector3(0.15f, 0f, -6f) });
            var r = CanvasCalibrationSolver.SolveRays(far, 4f, 2.25f, new SolverSettings { maxUncertaintyMm = 10f });
            Assert.IsFalse(r.success, r.Summary());
            Assert.That(r.issue == CalibrationIssue.HighUncertainty || r.issue == CalibrationIssue.AmbiguousSolution || r.issue == CalibrationIssue.DegenerateConfiguration, r.Summary());
        }

        // ------------------------------------------------------------------ validation statistics

        [Test]
        public void Validation_StatisticsComputedFromIndependentTargets()
        {
            var pose = new CanvasPose(new Vector3(0f, 0f, 2f), Quaternion.identity);
            float w = 4f, h = 2.25f;
            var targets = CalibrationManager.DefaultValidationTargets(0.08f);
            var errorsMm = new[] { new Vector2(3f, 4f), new Vector2(0f, 0f), new Vector2(-6f, 8f), new Vector2(0f, -2f) };
            var obs = new List<CalibrationObservation>();
            for (int i = 0; i < errorsMm.Length; i++)
            {
                Vector3 hit = pose.CanvasToFrame(CanvasCalibrationSolver.ModelPoint(targets[i], w, h) + (Vector3)(errorsMm[i] / 1000f));
                Vector3 o = hit + new Vector3(0.2f, 0.1f, -1f);
                obs.Add(new CalibrationObservation { kind = "Validation", targetIndex = i, targetUv = targets[i], position = o, direction = (hit - o).normalized });
            }
            var rep = CalibrationValidation.Evaluate(obs, pose, w, h, new Vector2Int(1920, 1080), new AccuracyThresholds { maxRmsMm = 20f, maxErrorMm = 50f });
            Assert.AreEqual(4, rep.measured);
            Assert.That(rep.entries[0].horizontalErrorMm, Is.EqualTo(3f).Within(0.05f));
            Assert.That(rep.entries[0].verticalErrorMm, Is.EqualTo(4f).Within(0.05f));
            Assert.That(rep.entries[0].totalErrorMm, Is.EqualTo(5f).Within(0.05f));
            Assert.That(rep.maxErrorMm, Is.EqualTo(10f).Within(0.05f));
            Assert.That(rep.meanErrorMm, Is.EqualTo((5f + 0f + 10f + 2f) / 4f).Within(0.05f));
            Assert.That(rep.rmsErrorMm, Is.EqualTo(Mathf.Sqrt((25f + 0f + 100f + 4f) / 4f)).Within(0.05f));
            Assert.That(rep.entries[0].pixelErrorX, Is.EqualTo(0.003f * 1920f / 4f).Within(0.01f));
            Assert.IsTrue(rep.passed);
            var strict = CalibrationValidation.Evaluate(obs, pose, w, h, new Vector2Int(1920, 1080), new AccuracyThresholds { maxRmsMm = 5f, maxErrorMm = 8f });
            Assert.IsFalse(strict.passed);
        }

        // ------------------------------------------------------------------ stable capture

        static TrackingSample S(float t, Vector3 p, bool valid = true, float age = 5f) =>
            new TrackingSample { valid = valid, time = t, ageMs = age, nozzlePosition = p, nozzleDirection = Vector3.forward, controllerPosition = p };

        [Test]
        public void Capture_StillSamplesCompleteWithRobustMean()
        {
            var c = new StableSampleCapture(new CaptureSettings { minSamples = 20, captureDuration = 0.5f });
            var r = new System.Random(3);
            c.Begin(0f);
            bool done = false;
            for (int i = 0; i < 200 && !done; i++)
            {
                var p = new Vector3(1f, 2f, 3f) + new Vector3(Gauss(r), Gauss(r), Gauss(r)) * 0.001f;
                if (i == 30) p += Vector3.right * 0.004f; // single spike: removed by the robust mean
                done = c.Feed(S(i / 60f, p));
            }
            Assert.IsTrue(done);
            Assert.That(Vector3.Distance(c.Result.position, new Vector3(1f, 2f, 3f)), Is.LessThan(0.0008f));
            Assert.That(c.Result.positionStdMm, Is.LessThan(2.5f));
        }

        [Test]
        public void Capture_TrackingLossRestartsWindow()
        {
            var c = new StableSampleCapture(new CaptureSettings { minSamples = 20, captureDuration = 0.5f });
            c.Begin(0f);
            for (int i = 0; i < 25; i++) c.Feed(S(i / 60f, Vector3.one));
            Assert.That(c.Progress, Is.GreaterThan(0.6f));
            c.Feed(S(26 / 60f, Vector3.one, valid: false));
            Assert.AreEqual(CaptureState.Collecting, c.State);
            Assert.That(c.Progress, Is.EqualTo(0f));
            Assert.AreEqual(1, c.RejectedSamples);
            c.Feed(S(27 / 60f, Vector3.one, age: 500f)); // stale
            Assert.That(c.Progress, Is.EqualTo(0f));
            bool done = false;
            for (int i = 28; i < 120 && !done; i++) done = c.Feed(S(i / 60f, Vector3.one));
            Assert.IsTrue(done);
        }

        [Test]
        public void Capture_FastMovementNeverCompletes()
        {
            var c = new StableSampleCapture(new CaptureSettings { minSamples = 10, captureDuration = 0.3f, maxSpeed = 0.05f, timeout = 2f });
            c.Begin(0f);
            bool done = false;
            for (int i = 0; i < 100 && !done; i++) done = c.Feed(S(i / 60f, new Vector3(0.2f * i / 60f, 0f, 0f))); // steady 20 cm/s sweep
            Assert.IsFalse(done);
            StringAssert.Contains("fast", c.LastRejection);
        }

        // ------------------------------------------------------------------ coverage

        [Test]
        public void Coverage_ClassifiesGoodUnstableLostUntested()
        {
            var g = new CoverageGrid(9, 5);
            var t = new CoverageThresholds();
            var r = new System.Random(1);
            for (int i = 0; i < 40; i++) g.AddValid(new Vector2(0.05f, 0.05f), new Vector3(0.001f * i, 0f, 0f), Quaternion.identity, 10f, 1f);      // smooth
            for (int i = 0; i < 40; i++) g.AddValid(new Vector2(0.5f, 0.5f), new Vector3(Gauss(r), Gauss(r), Gauss(r)) * 0.006f, Quaternion.identity, 10f, 1f); // jittery
            for (int i = 0; i < 20; i++) g.AddValid(new Vector2(0.95f, 0.95f), Vector3.zero, Quaternion.identity, 10f, 1f);
            for (int i = 0; i < 10; i++) { g.AddInvalid(); g.AddValid(new Vector2(0.95f, 0.95f), Vector3.zero, Quaternion.identity, 10f, 1f); }
            Assert.AreEqual(CoverageClass.Good, g.Classify(g.CellAt(new Vector2(0.05f, 0.05f)), t));
            Assert.AreEqual(CoverageClass.Unstable, g.Classify(g.CellAt(new Vector2(0.5f, 0.5f)), t));
            Assert.AreEqual(CoverageClass.Lost, g.Classify(g.CellAt(new Vector2(0.95f, 0.95f)), t));
            Assert.AreEqual(CoverageClass.Untested, g.Classify(g.CellAt(new Vector2(0.3f, 0.8f)), t));
            Assert.That(g.cells[g.CellAt(new Vector2(0.05f, 0.05f))].PositionJitterMm, Is.LessThan(0.01f)); // steady motion is not jitter
        }

        // ------------------------------------------------------------------ display mapping (mouse mode)

        [Test]
        public void Display_MappingPreservesAspectAndRoundTrips()
        {
            var m = DisplayMapping.Compute(new Vector2Int(1920, 1080), new Rect(0, 0, 1, 1), 3f, 2.4f, true); // 5:4 canvas on 16:9 output
            Assert.That(m.canvasPixelRect.height, Is.EqualTo(1080f).Within(0.01f));
            Assert.That(m.canvasPixelRect.width, Is.EqualTo(1350f).Within(0.01f));
            Assert.That(m.canvasPixelRect.x, Is.EqualTo(285f).Within(0.01f)); // pillar-boxed
            Assert.That(m.pixelsPerMetreX, Is.EqualTo(m.pixelsPerMetreY).Within(1e-3f));
            Vector2 uv = new Vector2(0.25f, 0.8f);
            Assert.That(Vector2.Distance(m.PixelToUv(m.UvToPixel(uv)), uv), Is.LessThan(1e-5f));
            Assert.That(m.UvToPixelTopLeft(new Vector2(0f, 1f)).y, Is.EqualTo(0f).Within(0.01f));

            // Mouse-adjusted viewport (projector overscan): still no stretch.
            var v = DisplayMapping.Compute(new Vector2Int(1920, 1080), new Rect(0.05f, 0.1f, 0.9f, 0.8f), 8f, 4.5f, true);
            Assert.That(v.pixelsPerMetreX, Is.EqualTo(v.pixelsPerMetreY).Within(1e-3f));
            Assert.That(v.canvasPixelRect.xMin, Is.GreaterThanOrEqualTo(0.05f * 1920f - 0.01f));
        }

        // ------------------------------------------------------------------ profiles

        static string TempDir() => Path.Combine(Path.GetTempPath(), "GraffitiCalibTests_" + Guid.NewGuid().ToString("N"));

        static CalibrationProfile SampleProfile(string name)
        {
            var p = new CalibrationProfile
            {
                profileName = name,
                installationName = "Test hall",
                canvasWidth = 3f,
                canvasHeight = 2.4f,
                canvasInTrackingPosition = new Vector3(0.1f, 1.2f, 2f),
                canvasInTrackingRotation = Quaternion.Euler(2f, 10f, 0f),
                hasPhysicalRegistration = true,
                calibrationMethod = CalibrationMethod.RayBased.ToString(),
                validationStatus = "Passed",
                displayIndex = 1,
                viewportRect = new Rect(0.05f, 0.05f, 0.9f, 0.9f)
            };
            p.observations.Add(new CalibrationObservation { kind = "Ray", targetIndex = 2, targetName = "Top-right", targetUv = new Vector2(0.92f, 0.92f), position = Vector3.one, direction = Vector3.forward });
            p.validation.rmsErrorMm = 7.5f;
            return p;
        }

        [Test]
        public void Profiles_SerializationRoundTrip()
        {
            string dir = TempDir();
            try
            {
                var store = new CalibrationProfileStore(dir);
                Assert.IsTrue(store.Save(SampleProfile("Hall A"), false, out string m), m);
                Assert.IsTrue(store.TryLoad("Hall A", out var p, out m), m);
                Assert.AreEqual(3f, p.canvasWidth);
                Assert.AreEqual(2.4f, p.canvasHeight);
                Assert.That(CanvasPose.AngleBetween(p.canvasInTrackingRotation, Quaternion.Euler(2f, 10f, 0f)), Is.LessThan(0.01f));
                Assert.AreEqual(CalibrationMethod.RayBased, p.Method);
                Assert.AreEqual(1, p.observations.Count);
                Assert.AreEqual("Top-right", p.observations[0].targetName);
                Assert.AreEqual(7.5f, p.validation.rmsErrorMm);
                Assert.AreEqual(1, p.displayIndex);
                Assert.AreEqual(CalibrationProfile.CurrentVersion, p.configVersion);
                Assert.IsFalse(string.IsNullOrEmpty(p.createdUtc));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void Profiles_NoSilentOverwriteRenameDeleteExportImport()
        {
            string dir = TempDir();
            try
            {
                var store = new CalibrationProfileStore(dir);
                Assert.IsTrue(store.Save(SampleProfile("A"), false, out _));
                Assert.IsFalse(store.Save(SampleProfile("A"), false, out string refused));
                StringAssert.Contains("already exists", refused);
                Assert.IsTrue(store.Save(SampleProfile("A"), true, out _));
                Assert.IsTrue(File.Exists(store.PathFor("A") + ".bak"));
                Assert.IsTrue(store.SaveAsNew(SampleProfile("A"), out _));
                CollectionAssert.Contains(store.List(), "A (2)");

                Assert.IsFalse(store.Rename("A", "A (2)", out _));           // target exists
                Assert.IsTrue(store.Rename("A", "Hall B", out _));
                Assert.IsFalse(store.Exists("A"));
                Assert.IsTrue(store.Exists("Hall B"));

                Assert.IsFalse(store.Delete("Hall B", false, out _));         // needs confirmation
                Assert.IsTrue(store.Exists("Hall B"));

                string export = Path.Combine(dir, "out", "b.json");
                Assert.IsTrue(store.Export("Hall B", export, out _));
                Assert.IsTrue(store.Import(export, out string imported, out _));
                Assert.AreEqual("Hall B (2)", imported);                      // import never overwrites

                Assert.IsTrue(store.Delete("Hall B", true, out _));
                Assert.IsFalse(store.Exists("Hall B"));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void Profiles_InvalidValuesRejectedOrCorrected()
        {
            string dir = TempDir();
            try
            {
                Directory.CreateDirectory(dir);
                var bad = SampleProfile("Bad");
                bad.canvasWidth = -2f;
                File.WriteAllText(Path.Combine(dir, "Bad.json"), JsonUtility.ToJson(bad));
                File.WriteAllText(Path.Combine(dir, "Garbage.json"), "{ not json");
                var fix = SampleProfile("Fix");
                fix.displayIndex = 42;
                fix.viewportRect = new Rect(0.5f, 0.5f, 2f, 2f);
                File.WriteAllText(Path.Combine(dir, "Fix.json"), JsonUtility.ToJson(fix));
                var future = SampleProfile("Future");
                future.configVersion = 99;
                File.WriteAllText(Path.Combine(dir, "Future.json"), JsonUtility.ToJson(future));

                var store = new CalibrationProfileStore(dir);
                Assert.IsFalse(store.TryLoad("Bad", out _, out string m1));
                StringAssert.Contains("outside", m1);
                Assert.IsFalse(store.TryLoad("Garbage", out _, out _));
                Assert.IsTrue(File.Exists(Path.Combine(dir, "Garbage.json")), "unreadable files are never deleted");
                Assert.IsFalse(store.TryLoad("Future", out _, out _));
                Assert.IsTrue(store.TryLoad("Fix", out var p, out string m3), m3);
                Assert.AreEqual(0, p.displayIndex);
                Assert.AreEqual(new Rect(0, 0, 1, 1), p.viewportRect);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        // ------------------------------------------------------------------ apply to TrackingSpace

        [Test]
        public void Apply_TrackingSpaceMapsMeasuredCanvasOntoVirtualCanvas()
        {
            var canvasGo = new GameObject("canvas");
            var spaceGo = new GameObject("space");
            var calGo = new GameObject("cal");
            try
            {
                canvasGo.transform.SetPositionAndRotation(new Vector3(0f, 2.5f, 0f), Quaternion.Euler(0f, 20f, 0f));
                var canvas = canvasGo.AddComponent<PhysicalCanvasDefinition>();
                canvas.widthMeters = 4f;
                canvas.heightMeters = 2.25f;
                var space = spaceGo.AddComponent<TrackingSpace>();
                var cal = calGo.AddComponent<CalibrationManager>();
                cal.canvas = canvas;
                cal.trackingSpace = space;
                var measured = TruePose();
                cal.ApplyCanvasInTracking(measured);
                Assert.IsTrue(cal.HasPhysicalRegistration);
                // Every measured canvas point (tracking space) lands on the same point of the virtual canvas (world).
                foreach (var uv in Targets)
                {
                    Vector3 local = measured.CanvasToFrame(CanvasCalibrationSolver.ModelPoint(uv, 4f, 2.25f));
                    Assert.That(Vector3.Distance(space.LocalToWorldPoint(local), canvas.UvToWorld(uv)), Is.LessThan(1e-4f));
                }
                Assert.IsTrue(space.IsRigid);
                var back = cal.CurrentCanvasInTracking();
                Assert.That(CornerError(back, measured, 4f, 2.25f), Is.LessThan(1e-4f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(canvasGo);
                UnityEngine.Object.DestroyImmediate(spaceGo);
                UnityEngine.Object.DestroyImmediate(calGo);
            }
        }
    }
}
