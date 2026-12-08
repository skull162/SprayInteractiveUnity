using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Graffiti.Tracking;

namespace Graffiti.Targets
{
    /// <summary>
    /// Play Mode test of the multi-target system (Tools > Graffiti > Run Target Switching Tests). Drives the real spray
    /// pipeline through a scripted input provider: paints every target, runs all six transition pairs, verifies that
    /// painting is blocked during switches, that each target keeps its own artwork, and that clears are scoped.
    /// </summary>
    public class MultiTargetDiagnosticSequence : MonoBehaviour
    {
        public TargetSwitchManager switcher;
        public GraffitiManager manager;
        public SprayController controller;

        public bool Running { get; private set; }
        public int Passed { get; private set; }
        public int Failed { get; private set; }
        public string Report { get; private set; } = "";

        readonly StringBuilder log = new StringBuilder();
        ScriptedSprayInputProvider scripted;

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

        static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        static IEnumerator Seconds(float s)
        {
            float end = Time.realtimeSinceStartup + s;
            while (Time.realtimeSinceStartup < end) yield return null;
        }

        float Checksum(PaintTarget t)
        {
            float sum = 0f;
            foreach (var s in t.Surfaces)
                if (s != null && s.HasBuffers) sum += PaintReadback.RegionChecksum(s);
            return sum;
        }

        int VisibleTargets()
        {
            int n = 0;
            foreach (var t in switcher.targets)
            {
                bool any = false;
                foreach (var s in t.Surfaces)
                {
                    var r = s.GetComponent<Renderer>();
                    var c = s.paintCollider;
                    if (r != null && r.enabled && c != null && c.enabled) any = true;
                }
                if (any) n++;
            }
            return n;
        }

        IEnumerator Stroke(float seconds, Vector2 centre, float span)
        {
            controller.SetOverrideProvider(scripted);
            manager.ApplyPreset(0);
            scripted.sprayDistance = 0.25f;
            scripted.trigger = false;
            scripted.viewportPosition = centre - new Vector2(span * 0.5f, 0f);
            yield return Frames(3);
            scripted.trigger = true;
            scripted.Play(t => centre + new Vector2((t - 0.5f) * span, 0.06f * Mathf.Sin(t * 12f)), seconds);
            while (scripted.IsPlaying) yield return null;
            scripted.trigger = false;
            yield return Frames(3);
        }

        IEnumerator SwitchTo(TargetKind k, string label)
        {
            var from = switcher.Active != null ? switcher.Active.kind : TargetKind.Wall;
            // Trigger held from before the switch: must never paint during or right after the transition.
            controller.SetOverrideProvider(scripted);
            scripted.viewportPosition = new Vector2(0.5f, 0.5f);
            scripted.trigger = true;
            yield return Frames(2);
            long stamps0 = manager.Engine.TotalStamps;
            bool requested = switcher.RequestTarget(k);
            yield return null;
            bool spam = switcher.RequestTarget(k == TargetKind.Wall ? TargetKind.Plane : TargetKind.Wall);
            bool sprayed = false;
            float t0 = Time.realtimeSinceStartup;
            while (switcher.IsSwitching && Time.realtimeSinceStartup - t0 < 6f)
            {
                sprayed |= controller.IsSpraying;
                yield return null;
            }
            float took = Time.realtimeSinceStartup - t0;
            long during = manager.Engine.TotalStamps - stamps0;
            yield return Frames(15);                          // trigger still held after the switch
            long afterHeld = manager.Engine.TotalStamps - stamps0 - during;
            scripted.trigger = false;
            controller.SetOverrideProvider(null);
            yield return Frames(2);

            var tt = switcher.transition;
            float expected = tt != null ? tt.TotalDuration : 0f;
            Check($"{label} {PaintTarget.Label(from)} -> {PaintTarget.Label(k)}: transition, one target visible, painting blocked",
                  requested && !spam && switcher.Active != null && switcher.Active.kind == k && VisibleTargets() == 1 &&
                  during == 0 && !sprayed && afterHeld == 0 && !controller.paintingSuspended && took >= expected * 0.9f,
                  $"took {took:F2}s (curtain {expected:F2}s), stamps during {during}, held after {afterHeld}, spam refused {!spam}, visible {VisibleTargets()}");
        }

        IEnumerator PaintActive(string label)
        {
            var t = switcher.Active;
            long s0 = manager.Engine.TotalStamps;
            yield return Stroke(0.7f, new Vector2(0.5f, 0.5f), 0.4f);
            bool onTarget = controller.LastHit.surface != null && t.Owns(controller.LastHit.surface);
            yield return Frames(4);
            float sum = Checksum(t);
            Check($"{label} {t.displayName} is paintable; spray hits the active target",
                  manager.Engine.TotalStamps > s0 && onTarget && sum > 1f,
                  $"+{manager.Engine.TotalStamps - s0} stamps, hit {controller.LastHit.surface?.name}, paint checksum {sum:F0}");
        }

        IEnumerator Sequence()
        {
            Running = true;
            Passed = Failed = 0;
            log.Clear();
            log.Append("Multi-target switching test — real spray pipeline, scripted input — ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append('\n');
            if (switcher == null) switcher = TargetSwitchManager.Instance;
            if (manager == null) manager = GraffitiManager.Instance;
            if (controller == null) controller = FindAnyObjectByType<SprayController>();
            scripted = controller.GetComponent<ScriptedSprayInputProvider>();
            if (scripted == null) scripted = controller.gameObject.AddComponent<ScriptedSprayInputProvider>();
            bool oldUi = manager.UIVisible;
            bool oldCursor = manager.showCursor;
            manager.SetUIVisible(false);

            // Start from the wall with a clean slate.
            if (switcher.Active == null || switcher.Active.kind != TargetKind.Wall)
            {
                switcher.RequestTarget(TargetKind.Wall);
                while (switcher.IsSwitching) yield return null;
            }
            manager.ClearAllTargets();
            yield return Frames(3);
            Check("T0 starts on the Wall with exactly one target visible", switcher.Active.kind == TargetKind.Wall && VisibleTargets() == 1, $"visible {VisibleTargets()}");

            var wall = switcher.Find(TargetKind.Wall);
            var train = switcher.Find(TargetKind.Train);
            var plane = switcher.Find(TargetKind.Plane);

            yield return PaintActive("P1");
            yield return SwitchTo(TargetKind.Train, "S1");
            yield return PaintActive("P2");
            yield return SwitchTo(TargetKind.Plane, "S2");
            yield return PaintActive("P3");
            float wallSum = Checksum(wall), trainSum = Checksum(train), planeSum = Checksum(plane);
            yield return SwitchTo(TargetKind.Wall, "S3");
            yield return SwitchTo(TargetKind.Plane, "S4");
            yield return SwitchTo(TargetKind.Train, "S5");
            yield return SwitchTo(TargetKind.Wall, "S6");
            Check("R1 every target keeps its own artwork across switches",
                  Checksum(wall) > 0.5f * wallSum && Checksum(train) > 0.5f * trainSum && Checksum(plane) > 0.5f * planeSum && wallSum > 1f && trainSum > 1f && planeSum > 1f,
                  $"wall {wallSum:F0}->{Checksum(wall):F0}, train {trainSum:F0}->{Checksum(train):F0}, plane {planeSum:F0}->{Checksum(plane):F0}");

            // Clear current target only (instant), then the melt clear on the train.
            manager.ClearCanvasInstant();
            yield return Frames(3);
            Check("C1 clear affects only the active target (wall cleared, train and plane kept)",
                  Checksum(wall) < 1e-3f && Checksum(train) > 1f && Checksum(plane) > 1f, $"wall {Checksum(wall):F1}, train {Checksum(train):F0}, plane {Checksum(plane):F0}");
            yield return SwitchTo(TargetKind.Train, "S7");
            manager.ClearCanvas();
            bool melting = manager.IsClearing;
            bool refused = !switcher.RequestTarget(TargetKind.Plane);
            while (manager.IsClearing) yield return null;
            yield return Frames(3);
            Check("C2 melt clear runs on the train only; switching is refused while it melts",
                  melting && refused && Checksum(train) < 1e-3f && Checksum(plane) > 1f, $"melting {melting}, switch refused {refused}, train {Checksum(train):F1}, plane {Checksum(plane):F0}");
            manager.ClearAllTargets();
            yield return Frames(3);
            Check("C3 operator CLEAR ALL TARGETS empties every target", Checksum(wall) + Checksum(train) + Checksum(plane) < 1e-3f, "all zero");

            // Painting resumes after transitions and hits the right target.
            yield return PaintActive("P4");

            // Repeated switching: no new GPU resources, no errors.
            int rts0 = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
            int count0 = switcher.SwitchCount;
            TargetKind[] cycle = { TargetKind.Plane, TargetKind.Wall, TargetKind.Train, TargetKind.Plane, TargetKind.Train, TargetKind.Wall };
            foreach (var k in cycle)
            {
                switcher.RequestTarget(k);
                while (switcher.IsSwitching) yield return null;
            }
            int rts1 = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
            Check("L1 repeated switching: no RenderTextures allocated or leaked", rts1 == rts0 && switcher.SwitchCount == count0 + cycle.Length,
                  $"RTs {rts0}->{rts1}, switches {switcher.SwitchCount - count0}");

            manager.ClearAllTargets();
            controller.SetOverrideProvider(null);
            manager.ApplyPreset(0);
            manager.showCursor = oldCursor;
            manager.SetUIVisible(oldUi);
            log.Append($"Result: {Passed} passed, {Failed} failed\n");
            Report = log.ToString();
            try
            {
                File.WriteAllText(Path.Combine(Application.dataPath, "Graffiti", "Documentation", "TargetSwitchingTestReport.txt"), Report);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Targets] could not write report: " + e.Message);
            }
            if (Failed > 0) Debug.LogError("[Targets] " + Report);
            else Debug.Log("[Targets] " + Report);
            Running = false;
        }
    }
}
