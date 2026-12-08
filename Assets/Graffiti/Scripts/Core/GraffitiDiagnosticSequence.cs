using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Graffiti
{
    /// <summary>
    /// Deterministic visual test (F5): drives the real spray pipeline through a scripted input provider and
    /// paints thin/thick/fast/slow/handwriting strokes, a burst, overlapping colours, splatter and a heavy
    /// area that must drip. Records performance during the run and optionally saves a screenshot.
    /// </summary>
    public class GraffitiDiagnosticSequence : MonoBehaviour
    {
        public GraffitiManager manager;
        public SprayController controller;
        public ScriptedSprayInputProvider scripted;
        public PerformanceMonitor performance;
        [Tooltip("Seconds to wait after the last stroke so drips can develop.")]
        public float dripWait = 7f;
        [Tooltip("Screenshot path relative to the project folder (Editor) or persistentDataPath (Player). Empty = none.")]
        public string screenshotPath = "Assets/Graffiti/Documentation/Screenshots/diagnostic_result.png";

        public bool Running { get; private set; }
        public string LastReport { get; private set; } = "";
        public int Phase { get; private set; }

        Coroutine routine;

        void Awake()
        {
            if (manager == null) manager = GetComponent<GraffitiManager>();
            if (controller == null) controller = GetComponent<SprayController>();
            if (scripted == null) scripted = GetComponent<ScriptedSprayInputProvider>();
            if (scripted == null) scripted = gameObject.AddComponent<ScriptedSprayInputProvider>();
            if (performance == null) performance = GetComponent<PerformanceMonitor>();
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f5Key.wasPressedThisFrame)
            {
                if (Running) Stop();
                else Run();
            }
        }

        public void Run()
        {
            if (Running || manager == null || controller == null || !manager.IsReady) return;
            routine = StartCoroutine(Sequence());
        }

        public void Stop()
        {
            if (routine != null) StopCoroutine(routine);
            Finish();
        }

        void Finish()
        {
            scripted.trigger = false;
            controller.SetOverrideProvider(null);
            Running = false;
            routine = null;
        }

        int PresetIndex(string name)
        {
            for (int i = 0; i < manager.presets.Length; i++)
                if (manager.presets[i] != null && manager.presets[i].displayName.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                    return i;
            return 0;
        }

        void Use(string preset, int colour, float distance)
        {
            manager.ApplyPreset(PresetIndex(preset));
            manager.SelectPaletteColor(colour);
            scripted.sprayDistance = distance;
        }

        IEnumerator Stroke(Func<float, Vector2> path, float duration)
        {
            scripted.Play(path, duration);
            while (scripted.IsPlaying) yield return null;
            yield return null;
        }

        static Func<float, Vector2> Line(Vector2 a, Vector2 b) => t => Vector2.Lerp(a, b, t);

        IEnumerator Sequence()
        {
            Running = true;
            int startPreset = manager.activePreset;
            Color startColor = manager.CurrentColor;
            float startDistance = controller.VirtualDistance;

            manager.ClearCanvasInstant();
            controller.Brush.ResetSeed(1);
            controller.SetOverrideProvider(scripted);
            performance?.BeginMeasure();
            yield return null;

            // 1. Thin horizontal stroke
            Phase = 1;
            Use("Fine", 2, 0.12f);
            yield return Stroke(Line(new Vector2(0.06f, 0.88f), new Vector2(0.44f, 0.88f)), 1.4f);

            // 2. Thick horizontal stroke
            Phase = 2;
            Use("Fat", 0, 0.32f);
            yield return Stroke(Line(new Vector2(0.06f, 0.74f), new Vector2(0.44f, 0.74f)), 2.0f);

            // 3. Fast diagonal stroke
            Phase = 3;
            Use("Neon", 4, 0.3f);
            yield return Stroke(Line(new Vector2(0.06f, 0.62f), new Vector2(0.42f, 0.36f)), 0.22f);

            // 4. Slow diagonal stroke
            Phase = 4;
            Use("Neon", 3, 0.3f);
            yield return Stroke(Line(new Vector2(0.50f, 0.9f), new Vector2(0.92f, 0.62f)), 3.2f);

            // 5. Curved handwriting-style stroke
            Phase = 5;
            Use("Fine", 1, 0.14f);
            yield return Stroke(t =>
            {
                float x = Mathf.Lerp(0.07f, 0.45f, t);
                float loop = t * Mathf.PI * 2f * 4.5f;
                return new Vector2(x + Mathf.Sin(loop) * 0.018f, 0.22f + Mathf.Cos(loop) * 0.06f + Mathf.Sin(t * 9f) * 0.015f);
            }, 3.4f);

            // 6. Stationary spray burst
            Phase = 6;
            Use("Neon", 5, 0.3f);
            yield return Stroke(t => new Vector2(0.56f, 0.46f), 0.55f);

            // 7. Overlapping colours
            Phase = 7;
            Use("Neon", 0, 0.28f);
            yield return Stroke(Line(new Vector2(0.64f, 0.5f), new Vector2(0.84f, 0.32f)), 1.0f);
            Use("Neon", 2, 0.28f);
            yield return Stroke(Line(new Vector2(0.64f, 0.32f), new Vector2(0.84f, 0.5f)), 1.0f);
            Use("Neon", 4, 0.28f);
            yield return Stroke(Line(new Vector2(0.62f, 0.41f), new Vector2(0.86f, 0.41f)), 1.0f);

            // 8. Splatter pattern
            Phase = 8;
            Use("Splatter", 7, 0.4f);
            yield return Stroke(t => new Vector2(Mathf.Lerp(0.52f, 0.9f, t), 0.17f + Mathf.Sin(t * Mathf.PI * 6f) * 0.04f), 1.6f);

            // 9. Heavily saturated area that must drip: slow, overlapping loops (~0.15 m/s)
            Phase = 9;
            Use("Neon", 6, 0.22f);
            yield return Stroke(t =>
            {
                float a = t * Mathf.PI * 2f * 2f;
                return new Vector2(0.17f + t * 0.05f + Mathf.Cos(a) * 0.014f, 0.5f + Mathf.Sin(a) * 0.02f);
            }, 4.5f);

            Phase = 10;
            float wait = 0f;
            while (wait < dripWait)
            {
                wait += Time.deltaTime;
                yield return null;
            }

            var report = performance != null ? performance.EndMeasure() : default;
            LastReport = $"Diagnostic sequence complete ({Time.frameCount} frames total). Performance during run: {report}";
            Debug.Log("[Graffiti] " + LastReport);

            if (!string.IsNullOrEmpty(screenshotPath))
            {
                string path = Application.isEditor ? screenshotPath : Path.Combine(Application.persistentDataPath, Path.GetFileName(screenshotPath));
                ScreenCapture.CaptureScreenshot(path);
                Debug.Log("[Graffiti] Screenshot requested: " + path);
            }

            // Restore the user's brush.
            manager.ApplyPreset(startPreset);
            manager.SetColor(startColor);
            controller.SetOverrideProvider(null);
            controller.VirtualDistance = startDistance;
            Phase = 0;
            Finish();
        }
    }
}
