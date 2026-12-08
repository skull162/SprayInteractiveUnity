using UnityEngine;

namespace Graffiti
{
    /// <summary>
    /// Frame timing statistics (CPU frame time always, GPU time when FrameTimingManager provides it).
    /// Also records a measurement window for the diagnostics report.
    /// </summary>
    public class PerformanceMonitor : MonoBehaviour
    {
        public float SmoothedFps { get; private set; }
        public float SmoothedMs { get; private set; }
        public float GpuMs { get; private set; }

        readonly FrameTiming[] timings = new FrameTiming[1];

        // Measurement window
        bool measuring;
        int frames;
        float totalTime;
        float worstFrame;
        float gpuTotal;
        int gpuFrames;

        public struct Report
        {
            public int frames;
            public float averageFps;
            public float averageMs;
            public float worstMs;
            public float averageGpuMs;
            public override string ToString()
            {
                string gpu = averageGpuMs > 0f ? $", GPU {averageGpuMs:F2} ms" : ", GPU n/a";
                return $"{frames} frames, avg {averageFps:F1} FPS ({averageMs:F2} ms), worst {worstMs:F2} ms{gpu}";
            }
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (dt <= 0f) return;
            float k = 1f - Mathf.Exp(-dt * 4f);
            SmoothedMs = Mathf.Lerp(SmoothedMs <= 0f ? dt * 1000f : SmoothedMs, dt * 1000f, k);
            SmoothedFps = 1000f / Mathf.Max(SmoothedMs, 0.01f);

            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, timings) > 0 && timings[0].gpuFrameTime > 0 && timings[0].gpuFrameTime < 1000)
                GpuMs = (float)timings[0].gpuFrameTime;

            if (measuring)
            {
                frames++;
                totalTime += dt;
                worstFrame = Mathf.Max(worstFrame, dt);
                if (GpuMs > 0f)
                {
                    gpuTotal += GpuMs;
                    gpuFrames++;
                }
            }
        }

        public void BeginMeasure()
        {
            measuring = true;
            frames = 0;
            totalTime = 0f;
            worstFrame = 0f;
            gpuTotal = 0f;
            gpuFrames = 0;
        }

        public Report EndMeasure()
        {
            measuring = false;
            return new Report
            {
                frames = frames,
                averageFps = frames > 0 ? frames / Mathf.Max(totalTime, 1e-5f) : 0f,
                averageMs = frames > 0 ? totalTime * 1000f / frames : 0f,
                worstMs = worstFrame * 1000f,
                averageGpuMs = gpuFrames > 0 ? gpuTotal / gpuFrames : 0f
            };
        }
    }
}
