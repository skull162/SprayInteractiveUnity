using System.IO;
using NUnit.Framework;
using UnityEngine;
using Graffiti.PSMove;
using Graffiti.Tracking;

namespace Graffiti.Tests
{
    public class TrackingTests
    {
        const float Eps = 1e-4f;

        static Vector3 RotateSource(float w, float x, float y, float z, Vector3 v)
        {
            // Standard quaternion rotation in the (right-handed) source frame.
            var q = new Quaternion(x, y, z, w); // component math is handedness-agnostic
            return q * v;
        }

        [Test]
        public void TrackingSpace_PositionAndOrientationUseTheSameBasis()
        {
            // For any source rotation q and source vector v: convert(rotate_src(q, v)) == convert(q) * convert(v).
            var rng = new System.Random(3);
            for (int i = 0; i < 50; i++)
            {
                var src = Random.rotationUniform;
                float w = src.w, x = src.x, y = src.y, z = src.z;
                var v = new Vector3((float)rng.NextDouble() * 200f - 100f, (float)rng.NextDouble() * 200f - 100f, (float)rng.NextDouble() * 200f - 100f);
                Vector3 rotatedSrc = RotateSource(w, x, y, z, v);
                Vector3 a = TrackingSpace.SourceToLocalPosition(rotatedSrc.x, rotatedSrc.y, rotatedSrc.z, 0.01f, TrackingAxisConvention.PSMoveServiceRightHanded);
                Quaternion qu = TrackingSpace.SourceToLocalRotation(w, x, y, z, TrackingAxisConvention.PSMoveServiceRightHanded);
                Vector3 b = qu * TrackingSpace.SourceToLocalPosition(v.x, v.y, v.z, 0.01f, TrackingAxisConvention.PSMoveServiceRightHanded);
                Assert.Less((a - b).magnitude, 1e-4f, $"sample {i}");
            }
        }

        [Test]
        public void TrackingSpace_UnitsAxesAndOrigin()
        {
            var go = new GameObject("ts");
            try
            {
                var ts = go.AddComponent<TrackingSpace>();
                // 100 cm to the right, 50 cm up, 30 cm towards the user (+Z source) -> metres, user side = -Z Unity.
                var local = ts.SourceToLocalPosition(100f, 50f, 30f);
                Assert.Less((local - new Vector3(1f, 0.5f, -0.3f)).magnitude, Eps, "cm -> m, source +Z (towards the user) -> Unity -Z");
                ts.OriginPosition = new Vector3(0f, 0f, -2f);
                ts.OriginEuler = new Vector3(0f, 90f, 0f);
                var world = ts.LocalToWorldPoint(new Vector3(0f, 0f, 1f));
                Assert.Less((world - new Vector3(1f, 0f, -2f)).magnitude, Eps, "origin rotation 90 deg maps local +Z to world +X");
                Assert.Less((ts.WorldToLocalPoint(world) - new Vector3(0f, 0f, 1f)).magnitude, Eps);
                Assert.IsTrue(ts.IsRigid);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Nozzle_OffsetRotatesWithController()
        {
            var n = new NozzleCalibration { localOffset = new Vector3(0f, 0.05f, 0.1f), localEuler = new Vector3(0f, 90f, 0f) };
            n.Compute(new Vector3(1f, 2f, 3f), Quaternion.Euler(0f, 90f, 0f), out var pos, out var rot, out var dir);
            Assert.Less((pos - new Vector3(1.1f, 2.05f, 3f)).magnitude, Eps, "offset rotated by the controller");
            Assert.Less((dir - Vector3.back).magnitude, Eps, "controller yaw 90 + nozzle yaw 90 -> -Z");
            Assert.AreEqual(1f, dir.magnitude, Eps);
        }

        [Test]
        public void PhysicalSpray_RadiusFollowsConeAndClamps()
        {
            var m = new PhysicalSprayModel();
            float brush = 0.09f;
            Assert.AreEqual(brush, m.RadiusAt(m.referenceDistance, brush), 1e-5f, "radius = brush size at the reference distance");
            float r1 = m.RadiusAt(0.5f, brush), r2 = m.RadiusAt(1.0f, brush);
            float tan = Mathf.Tan(m.coneHalfAngleDegrees * Mathf.Deg2Rad);
            Assert.AreEqual(0.5f * tan * brush / (m.baseNozzleRadius + m.referenceDistance * tan), r2 - r1, 1e-4f, "linear in distance with slope tan(halfAngle)");
            Assert.AreEqual(m.maxRadius, m.RadiusAt(100f, brush), Eps);
            Assert.AreEqual(m.minRadius, m.RadiusAt(0.0f, 0.01f), Eps);
            Assert.AreEqual(0f, m.DistanceT(m.minDistance), Eps);
            Assert.AreEqual(0.5f, m.DistanceT(m.referenceDistance), Eps);
            Assert.AreEqual(1f, m.DistanceT(m.maxDistance), Eps);
            Assert.AreEqual(1f, m.DistanceFade(m.maxDistance), Eps);
            Assert.AreEqual(0f, m.DistanceFade(m.maxDistance + m.fadeDistance + 0.01f), Eps);
        }

        [Test]
        public void PhysicalSpray_AngleElongationCapAndGrazing()
        {
            var m = new PhysicalSprayModel();
            var n = Vector3.back; // wall facing -Z
            var perp = m.Evaluate(0.3f, Vector3.forward, n, 0.09f);
            Assert.AreEqual(0f, perp.incidenceDegrees, 0.01f);
            Assert.AreEqual(1f, perp.elongation, Eps);

            var d60 = Quaternion.Euler(0f, 60f, 0f) * Vector3.forward;
            var r60 = m.Evaluate(0.3f, d60, n, 0.09f);
            Assert.AreEqual(60f, r60.incidenceDegrees, 0.01f);
            Assert.AreEqual(2f, r60.elongation, 1e-3f, "1/cos(60)");
            Assert.Less(r60.amountScale, perp.amountScale);

            var d80 = Quaternion.Euler(0f, 80f, 0f) * Vector3.forward;
            var r80 = m.Evaluate(0.3f, d80, n, 0.09f);
            Assert.AreEqual(m.maxElongation, r80.elongation, Eps, "capped");
            float effective = Mathf.Acos(Vector3.Dot(-r80.axis, n)) * Mathf.Rad2Deg;
            Assert.AreEqual(Mathf.Acos(1f / m.maxElongation) * Mathf.Rad2Deg, effective, 0.01f, "axis tilted to the capped angle");
            Assert.Greater(r80.axis.x, 0f, "elongation keeps the projected spray direction");

            var d88 = Quaternion.Euler(0f, 88f, 0f) * Vector3.forward;
            Assert.AreEqual(0f, m.Evaluate(0.3f, d88, n, 0.09f).amountScale, Eps, "grazing: no paint");
            Assert.AreEqual(0f, m.Evaluate(0.3f, Vector3.back, n, 0.09f).amountScale, Eps, "pointing away: no paint");
        }

        [Test]
        public void PoseFilter_RawPassThroughOneEuroConvergesJumpRejected()
        {
            var f = new PoseFilter { mode = PoseFilterMode.Raw };
            f.Step(new Vector3(1, 2, 3), Quaternion.identity, 0.01f, out var p, out _);
            Assert.AreEqual(new Vector3(1, 2, 3), p);

            f = new PoseFilter { mode = PoseFilterMode.OneEuro, positionSmoothing = 0.8f };
            f.Step(Vector3.zero, Quaternion.identity, 0.01f, out p, out _);
            f.Step(new Vector3(0.01f, 0f, 0f), Quaternion.identity, 0.01f, out p, out _);
            Assert.Greater(p.x, 0f);
            Assert.Less(p.x, 0.01f, "smoothed at low speed");
            for (int i = 0; i < 300; i++) f.Step(new Vector3(0.01f, 0f, 0f), Quaternion.identity, 0.01f, out p, out _);
            Assert.AreEqual(0.01f, p.x, 1e-5f, "converges");

            bool ok = f.Step(new Vector3(1f, 0f, 0f), Quaternion.identity, 0.01f, out p, out _);
            Assert.IsFalse(ok, "1 m jump in one sample is rejected");
            Assert.AreEqual(1f, p.x, Eps, "filter restarts at the new pose (no smeared transition)");
        }

        [Test]
        public void PoseFilter_AdaptiveLagIsSmallWhenMovingFast()
        {
            var slow = new PoseFilter { positionSmoothing = 0.6f, responsiveness = 0f };
            var fast = new PoseFilter { positionSmoothing = 0.6f, responsiveness = 1f };
            Vector3 ps = Vector3.zero, pf = Vector3.zero;
            for (int i = 0; i < 60; i++)
            {
                var target = new Vector3(i * 0.02f, 0f, 0f); // 2 m/s at 100 Hz
                slow.Step(target, Quaternion.identity, 0.01f, out ps, out _);
                fast.Step(target, Quaternion.identity, 0.01f, out pf, out _);
            }
            float truth = 59 * 0.02f;
            Assert.Less(truth - pf.x, truth - ps.x, "responsiveness reduces lag during fast motion");
            Assert.Less(truth - pf.x, 0.03f, "lag under 3 cm at 2 m/s");
        }

        [Test]
        public void Config_ValidationClampsAndRoundTrips()
        {
            var c = new TrackingConfig { servicePort = 99999, unitScale = -1f, inputMode = "Bogus", serviceHost = " " };
            c.spray.maxDistance = 0.01f;
            c.nozzle.localOffset = new Vector3(float.NaN, 0, 0);
            string notes = c.Validate();
            Assert.IsNotEmpty(notes);
            Assert.AreEqual(9512, c.servicePort);
            Assert.AreEqual(0.01f, c.unitScale, Eps);
            Assert.AreEqual(SprayInputMode.PSMove6DoF.ToString(), c.inputMode);
            Assert.AreEqual("127.0.0.1", c.serviceHost);
            Assert.Greater(c.spray.maxDistance, c.spray.minDistance);
            Assert.IsFalse(float.IsNaN(c.nozzle.localOffset.x));

            string dir = Path.Combine(Path.GetTempPath(), "graffiti_cfg_test_" + System.Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir, "tracking_config.json");
            try
            {
                c.trackingOriginPosition = new Vector3(1, 2, 3);
                TrackingConfigStore.Save(path, c);
                Assert.IsTrue(TrackingConfigStore.TryLoad(path, out var loaded, out _));
                Assert.AreEqual(new Vector3(1, 2, 3), loaded.trackingOriginPosition);
                TrackingConfigStore.Save(path, loaded);
                Assert.IsTrue(File.Exists(path + ".bak"), "previous profile kept as .bak");

                File.WriteAllText(path, "{ not json");
                Assert.IsFalse(TrackingConfigStore.TryLoad(path, out _, out var msg));
                Assert.IsFalse(File.Exists(path), "invalid file moved aside, not overwritten");
                StringAssert.Contains("invalid", msg);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void Simulator_EncodesSourceConvention()
        {
            var sim = new SimulatedPSMoveBackend();
            sim.Start();
            sim.SetTrackedPose(new Vector3(0.5f, 1.2f, 0.8f), Quaternion.Euler(0f, 30f, 0f));
            var s = new PSMoveControllerState();
            Assert.IsTrue(sim.TryGetLatest(ref s));
            Assert.IsTrue(s.simulated && s.positionValid);
            Assert.AreEqual(50f, s.posX, Eps, "metres -> centimetres");
            Assert.AreEqual(-80f, s.posZ, Eps, "Unity +Z -> source -Z");
            var local = TrackingSpace.SourceToLocalPosition(s.posX, s.posY, s.posZ, 0.01f, TrackingAxisConvention.PSMoveServiceRightHanded);
            Assert.Less((local - new Vector3(0.5f, 1.2f, 0.8f)).magnitude, Eps);
            var q = TrackingSpace.SourceToLocalRotation(s.rawW, s.rawX, s.rawY, s.rawZ, TrackingAxisConvention.PSMoveServiceRightHanded);
            Assert.Less(Quaternion.Angle(q, Quaternion.Euler(0f, 30f, 0f)), 0.01f);
            sim.SetOpticalTracking(false);
            sim.TryGetLatest(ref s);
            Assert.IsFalse(s.positionValid);
            Assert.IsTrue(s.orientationValid);
        }

        [Test]
        public void Native_V03StructLayouts()
        {
            Assert.AreEqual(56, System.Runtime.InteropServices.Marshal.SizeOf<PSMoveNative.PSMPhysicsData>());
            Assert.AreEqual(2344, System.Runtime.InteropServices.Marshal.SizeOf<PSMoveNative.PSMTrackerList>());
            Assert.AreEqual(2336, System.Runtime.InteropServices.Marshal.OffsetOf<PSMoveNative.PSMTrackerList>("count").ToInt32());
            Assert.AreEqual(96, System.Runtime.InteropServices.Marshal.SizeOf<PaintStamp>());
        }
    }
}
