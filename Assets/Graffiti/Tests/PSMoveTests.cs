using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEngine;
using Graffiti.PSMove;

namespace Graffiti.Tests
{
    public class PSMoveTests
    {
        const float Eps = 1e-4f;

        static Vector3 Forward(PSMoveOrientationProcessor p, float w, float x, float y, float z)
        {
            Assert.IsTrue(p.TryConvert(w, x, y, z, out var q));
            p.Filter(q, 0.016f);
            return p.Forward;
        }

        [Test]
        public void Conversion_RoundTripAndIdentity()
        {
            var u = Quaternion.Euler(12f, -40f, 75f);
            var src = PSMoveOrientationProcessor.UnityToSource(u);
            var back = PSMoveOrientationProcessor.SourceToUnity(src.w, src.x, src.y, src.z);
            Assert.Greater(Mathf.Abs(Quaternion.Dot(u, back)), 1f - Eps);
            Assert.AreEqual(Quaternion.identity, PSMoveOrientationProcessor.SourceToUnity(1, 0, 0, 0));
            Assert.AreEqual(Vector3.forward, PSMoveOrientationProcessor.SourceAxisToUnity(PSMoveSourceAxis.NegZ));
        }

        [Test]
        public void Conversion_YawRightInSourceFrameIsYawRightInUnity()
        {
            // Right-handed source: pointing -Z, turning right (towards +X) is a rotation of -30 deg about +Y.
            float h = -15f * Mathf.Deg2Rad;
            var p = new PSMoveOrientationProcessor { smoothing = PSMoveSmoothingMode.Raw };
            var f = Forward(p, Mathf.Cos(h), 0f, Mathf.Sin(h), 0f);
            Assert.AreEqual(Mathf.Sin(30f * Mathf.Deg2Rad), f.x, 1e-3f, "forward should swing to +X (right)");
            Assert.AreEqual(Mathf.Cos(30f * Mathf.Deg2Rad), f.z, 1e-3f);
        }

        [Test]
        public void Conversion_PitchUpInSourceFrameIsPitchUpInUnity()
        {
            // Pointing -Z, pitching the bulb up is +30 deg about +X in the right-handed source frame.
            float h = 15f * Mathf.Deg2Rad;
            var p = new PSMoveOrientationProcessor { smoothing = PSMoveSmoothingMode.Raw };
            var f = Forward(p, Mathf.Cos(h), Mathf.Sin(h), 0f, 0f);
            Assert.AreEqual(Mathf.Sin(30f * Mathf.Deg2Rad), f.y, 1e-3f, "forward should rise");
        }

        [Test]
        public void Conversion_RejectsInvalidAndKeepsSignContinuity()
        {
            var p = new PSMoveOrientationProcessor();
            Assert.IsFalse(p.TryConvert(float.NaN, 0, 0, 0, out _));
            Assert.IsFalse(p.TryConvert(0, 0, 0, 0, out _));
            Assert.IsFalse(p.TryConvert(float.PositiveInfinity, 0, 0, 1, out _));
            Assert.IsTrue(p.TryConvert(0.9f, 0.1f, 0.3f, 0.2f, out var a));
            Assert.IsTrue(p.TryConvert(-0.9f, -0.1f, -0.3f, -0.2f, out var b));
            Assert.Greater(Quaternion.Dot(a, b), 0.99f, "q and -q must map to the same hemisphere");
            Assert.AreEqual(1f, new Vector4(b.x, b.y, b.z, b.w).magnitude, Eps);
        }

        [Test]
        public void Aim_RecenterYawPitchAndRollIndependence()
        {
            var sim = new SimulatedPSMoveBackend();
            sim.Start();
            var p = new PSMoveOrientationProcessor { smoothing = PSMoveSmoothingMode.Raw, aimRangeX = 28f, aimRangeY = 18f };
            var s = new PSMoveControllerState();

            void Feed(float yaw, float pitch, float roll)
            {
                sim.SetPose(yaw, pitch, roll);
                Assert.IsTrue(sim.TryGetLatest(ref s));
                Assert.IsTrue(s.simulated);
                Assert.IsTrue(p.TryConvert(s.rawW, s.rawX, s.rawY, s.rawZ, out var q));
                p.Filter(q, 0.016f);
                p.ComputeAimDirection(Quaternion.identity, 1f, 1f);
            }

            Feed(50f, -10f, 0f); // arbitrary drifted heading
            p.Recenter();
            Feed(50f, -10f, 0f);
            Assert.AreEqual(0f, p.NormalizedAim.x, 1e-3f);
            Assert.AreEqual(0f, p.NormalizedAim.y, 1e-3f);

            Feed(50f + 28f, -10f, 0f);
            Assert.AreEqual(1f, p.NormalizedAim.x, 0.01f, "28 deg yaw right reaches the right edge");
            Feed(50f, -10f + 18f, 0f);
            Assert.AreEqual(1f, p.NormalizedAim.y, 0.01f, "18 deg pitch up reaches the top edge");

            Feed(50f + 10f, -10f + 5f, 0f);
            var noRoll = p.NormalizedAim;
            Feed(50f + 10f, -10f + 5f, 70f);
            Assert.AreEqual(noRoll.x, p.NormalizedAim.x, 0.01f, "roll must not move the cursor");
            Assert.AreEqual(noRoll.y, p.NormalizedAim.y, 0.01f);

            p.invertX = true;
            Feed(50f + 14f, -10f, 0f);
            Assert.AreEqual(-0.5f, p.NormalizedAim.x, 0.01f);
        }

        [Test]
        public void Smoothing_ConvergesAndRawIsImmediate()
        {
            var p = new PSMoveOrientationProcessor { smoothing = PSMoveSmoothingMode.Smoothed, smoothingStrength = 1f };
            p.TryConvert(1, 0, 0, 0, out var a);
            p.Filter(a, 0.016f);
            var target = PSMoveOrientationProcessor.UnityToSource(Quaternion.Euler(0, 40, 0));
            p.TryConvert(target.w, target.x, target.y, target.z, out var b);
            p.Filter(b, 0.016f);
            Assert.Greater(Quaternion.Angle(p.Filtered, b), 1f, "smoothed output lags one frame");
            for (int i = 0; i < 120; i++) p.Filter(b, 0.016f);
            Assert.Less(Quaternion.Angle(p.Filtered, b), 0.1f);

            p.smoothing = PSMoveSmoothingMode.Raw;
            p.Filter(a, 0.016f);
            Assert.Less(Quaternion.Angle(p.Filtered, a), 0.01f);
        }

        [Test]
        public void Trigger_HysteresisPressureAndFreshPress()
        {
            var t = new PSMoveTriggerProcessor();
            t.Process(0, true);
            Assert.IsFalse(t.Active);
            t.Process(30, true);   // 0.118 raw -> below activation after dead zone
            Assert.IsFalse(t.Active);
            t.Process(45, true);
            Assert.IsTrue(t.Active);
            float light = t.Pressure;
            t.Process(28, true);   // between release and activation: stays on (hysteresis)
            Assert.IsTrue(t.Active);
            t.Process(255, true);
            Assert.AreEqual(1f, t.Pressure, Eps);
            Assert.Less(light, t.Pressure);
            t.Process(15, true);
            Assert.IsFalse(t.Active, "below release threshold turns off");

            t.Process(255, true);
            t.RequireRelease();
            t.Process(255, true);
            Assert.IsFalse(t.Active, "held trigger after reconnect must not spray");
            t.Process(0, true);
            t.Process(255, true);
            Assert.IsTrue(t.Active, "fresh press sprays");

            t.binaryMode = true;
            t.Process(60, true);
            Assert.AreEqual(1f, t.Pressure, Eps);
            t.Process(200, false);
            Assert.IsFalse(t.Active, "unavailable data never sprays");
        }

        [Test]
        public void Buttons_DispatchOnlyOnPressEdges()
        {
            var m = new PSMoveButtonMapper();
            int recenter = 0, next = 0, other = 0;
            void H(PSMoveAction a)
            {
                if (a == PSMoveAction.Recenter) recenter++;
                else if (a == PSMoveAction.NextColor) next++;
                else other++;
            }
            m.Dispatch(PSMoveButtons.None, H);
            m.Dispatch(PSMoveButtons.Move | PSMoveButtons.Triangle, H);
            m.Dispatch(PSMoveButtons.Trigger, H);
            Assert.AreEqual(1, recenter);
            Assert.AreEqual(1, next);
            Assert.AreEqual(0, other, "trigger is never a discrete action");
        }

        [Test]
        public void Native_StructLayoutsMatchHeader()
        {
            Assert.AreEqual(592, Marshal.SizeOf<PSMoveNative.PSMPSMoveEx>());
            Assert.AreEqual(48, Marshal.SizeOf<PSMoveNative.PSMControllerEx>());
            Assert.AreEqual(484, Marshal.SizeOf<PSMoveNative.PSMControllerList>());
            Assert.AreEqual(16, Marshal.SizeOf<PSMoveNative.PSMQuatf>());
            Assert.AreEqual(568, Marshal.OffsetOf<PSMoveNative.PSMPSMoveEx>("TriggerValue").ToInt32());
            Assert.AreEqual(520, Marshal.OffsetOf<PSMoveNative.PSMPSMoveEx>("ConnectionType").ToInt32());
        }

        [Test]
        public void Simulator_FrozenStreamKeepsTimestamp()
        {
            var sim = new SimulatedPSMoveBackend();
            sim.Start();
            var s = new PSMoveControllerState();
            sim.TryGetLatest(ref s);
            sim.Frozen = true;
            long t0 = s.sampleTimestamp;
            int seq = s.sequence;
            System.Threading.Thread.Sleep(5);
            sim.TryGetLatest(ref s);
            Assert.AreEqual(t0, s.sampleTimestamp);
            Assert.AreEqual(seq, s.sequence);
            sim.Connected = false;
            Assert.IsFalse(sim.TryGetLatest(ref s));
        }

        [Test]
        public void PerSamplePath_AllocatesNothing()
        {
            var sim = new SimulatedPSMoveBackend();
            sim.Start();
            var p = new PSMoveOrientationProcessor();
            var trig = new PSMoveTriggerProcessor();
            var map = new PSMoveButtonMapper();
            int actions = 0;
            System.Action<PSMoveAction> handler = a => actions++;
            var s = new PSMoveControllerState();

            void Step(int i)
            {
                sim.SetRawQuaternion(0.9f, 0.1f * (i % 7), 0.2f, 0.3f);
                sim.TryGetLatest(ref s);
                if (p.TryConvert(s.rawW, s.rawX, s.rawY, s.rawZ, out var q)) p.Filter(q, 0.008f);
                p.ComputeAimDirection(Quaternion.identity, 0.5f, 0.3f);
                trig.Process((byte)(i & 255), true);
                map.Dispatch(s.pressedSinceLastRead, handler);
            }

            for (int i = 0; i < 100; i++) Step(i); // warm-up (JIT, first-use)
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) Step(i);
            long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(0, allocated, "controller sample -> aim/trigger/buttons must not allocate");
        }

        [Test]
        public void Buttons_ClearNeedsHoldModeAndPresetArePresses()
        {
            var m = new PSMoveButtonMapper();
            int clear = 0, mode = 0, preset = 0;
            void H(PSMoveAction a)
            {
                if (a == PSMoveAction.ClearCanvas) clear++;
                else if (a == PSMoveAction.CycleInputMode) mode++;
                else if (a == PSMoveAction.NextPreset) preset++;
            }
            m.Process(PSMoveButtons.Select | PSMoveButtons.Start, PSMoveButtons.Select | PSMoveButtons.Start, 0.016f, H);
            Assert.AreEqual(1, mode, "SELECT changes mode on press");
            Assert.AreEqual(1, preset, "START changes preset on press");

            // A short PS tap never clears.
            m.Process(PSMoveButtons.PS, PSMoveButtons.PS, 0.016f, H);
            for (int i = 0; i < 20; i++) m.Process(PSMoveButtons.PS, PSMoveButtons.None, 0.016f, H);
            m.Process(PSMoveButtons.None, PSMoveButtons.None, 0.016f, H);
            Assert.AreEqual(0, clear, "0.34 s tap must not clear");
            Assert.AreEqual(PSMoveAction.None, m.HoldingAction);

            // Holding for 1 s clears exactly once.
            m.Process(PSMoveButtons.PS, PSMoveButtons.PS, 0.016f, H);
            for (int i = 0; i < 100; i++) m.Process(PSMoveButtons.PS, PSMoveButtons.None, 0.016f, H);
            Assert.AreEqual(1, clear, "held 1.6 s: clears once");
            m.Process(PSMoveButtons.None, PSMoveButtons.None, 0.016f, H);
            Assert.AreEqual(1, clear);
        }

        [Test]
        public void Led_ExactColorIsLinearAndTrackingColorIsNearestHue()
        {
            var pink = PSMoveLedController.ExactRequest(new Color(1f, 0f, 0.549f), 1f);
            Assert.AreEqual(PSMoveLedKind.ExactColor, pink.kind);
            Assert.AreEqual(255, pink.r);
            Assert.AreEqual(0, pink.g);
            Assert.AreEqual(Mathf.RoundToInt(Mathf.GammaToLinearSpace(0.549f) * 255f), pink.b, "sRGB -> linear PWM");
            Assert.AreEqual(PSMoveTrackingColor.Magenta, PSMoveLedController.TrackingRequest(new Color(1f, 0f, 0.549f), 0.25f).trackingColor);
            Assert.AreEqual(PSMoveTrackingColor.Cyan, PSMoveLedController.TrackingRequest(new Color(0f, 0.94f, 1f), 0.25f).trackingColor);
            Assert.AreEqual(PSMoveTrackingColor.Yellow, PSMoveLedController.TrackingRequest(new Color(1f, 0.9f, 0f), 0.25f).trackingColor);
            Assert.AreEqual(PSMoveLedKind.ServiceDefault, PSMoveLedController.TrackingRequest(Color.white, 0.25f).kind, "white has no trackable hue");
        }
    }
}