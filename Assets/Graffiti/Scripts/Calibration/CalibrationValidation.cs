using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Graffiti.Calibration
{
    [Serializable]
    public class AccuracyThresholds
    {
        [Tooltip("Proposed target, not a guaranteed hardware capability.")]
        [Range(1f, 200f)] public float maxRmsMm = 20f;
        [Range(1f, 500f)] public float maxErrorMm = 50f;

        public void Validate()
        {
            maxRmsMm = Mathf.Clamp(maxRmsMm, 1f, 200f);
            maxErrorMm = Mathf.Clamp(maxErrorMm, maxRmsMm, 500f);
        }
    }

    /// <summary>Error of one independent validation target.</summary>
    [Serializable]
    public class ValidationEntry
    {
        public int targetIndex;
        public string targetName = "";
        public Vector2 expectedUv;
        /// <summary>Expected / actual position in canvas coordinates (metres from the bottom-left corner).</summary>
        public Vector2 expectedMetres;
        public Vector2 actualMetres;
        public bool hit;
        public float horizontalErrorMm;
        public float verticalErrorMm;
        public float totalErrorMm;
        public float pixelErrorX;
        public float pixelErrorY;
        public float pixelError;
        public float sprayDistance;
        public bool usedInCalibration;
    }

    [Serializable]
    public class ValidationReport
    {
        public List<ValidationEntry> entries = new List<ValidationEntry>();
        public int measured;
        public int missed;
        public float meanErrorMm = -1f;
        public float rmsErrorMm = -1f;
        public float maxErrorMm = -1f;
        public float meanPixelError = -1f;
        public float maxPixelError = -1f;
        public float thresholdRmsMm;
        public float thresholdMaxMm;
        public bool passed;
        public bool simulated;
        public string timestamp = "";

        public string Summary()
        {
            if (measured == 0) return "no validation targets measured";
            var sb = new StringBuilder();
            sb.AppendFormat("{0}  {1} target(s): mean {2:F1} mm, RMS {3:F1} mm, max {4:F1} mm (limits RMS {5:F0} / max {6:F0} mm), max {7:F1} px",
                passed ? "PASS" : "FAIL", measured, meanErrorMm, rmsErrorMm, maxErrorMm, thresholdRmsMm, thresholdMaxMm, maxPixelError);
            if (missed > 0) sb.AppendFormat(", {0} missed the canvas", missed);
            if (simulated) sb.Append("  [SIMULATED]");
            return sb.ToString();
        }
    }

    public static class CalibrationValidation
    {
        /// <summary>
        /// Expected vs actual spray intersection for every validation ray. All maths in the normalized tracking space:
        /// the ray is intersected with the calibrated canvas plane (canvasInTracking), so the same function validates a
        /// fresh solution and a loaded profile.
        /// </summary>
        public static ValidationReport Evaluate(IList<CalibrationObservation> validationRays, CanvasPose canvasInTracking, float width, float height,
                                                Vector2Int pixels, AccuracyThresholds thresholds, bool simulated = false)
        {
            var rep = new ValidationReport
            {
                thresholdRmsMm = thresholds.maxRmsMm,
                thresholdMaxMm = thresholds.maxErrorMm,
                simulated = simulated,
                timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            };
            float pxPerMx = pixels.x / Mathf.Max(width, 1e-6f);
            float pxPerMy = pixels.y / Mathf.Max(height, 1e-6f);
            double sum = 0, ss = 0, max = 0, psum = 0, pmax = 0;
            foreach (var o in validationRays)
            {
                if (o == null) continue;
                var e = new ValidationEntry
                {
                    targetIndex = o.targetIndex,
                    targetName = o.targetName,
                    expectedUv = o.targetUv,
                    expectedMetres = new Vector2(o.targetUv.x * width, o.targetUv.y * height)
                };
                if (CalibrationMath.RayCanvasIntersection(canvasInTracking, o.position, o.direction, out var cp, out float dist))
                {
                    e.hit = true;
                    e.actualMetres = new Vector2(cp.x + 0.5f * width, cp.y + 0.5f * height);
                    e.sprayDistance = dist;
                    Vector2 d = e.actualMetres - e.expectedMetres;
                    e.horizontalErrorMm = d.x * 1000f;
                    e.verticalErrorMm = d.y * 1000f;
                    e.totalErrorMm = d.magnitude * 1000f;
                    e.pixelErrorX = d.x * pxPerMx;
                    e.pixelErrorY = d.y * pxPerMy;
                    e.pixelError = new Vector2(e.pixelErrorX, e.pixelErrorY).magnitude;
                    rep.measured++;
                    sum += e.totalErrorMm;
                    ss += e.totalErrorMm * (double)e.totalErrorMm;
                    max = Math.Max(max, e.totalErrorMm);
                    psum += e.pixelError;
                    pmax = Math.Max(pmax, e.pixelError);
                }
                else
                {
                    rep.missed++;
                }
                rep.entries.Add(e);
            }
            if (rep.measured > 0)
            {
                rep.meanErrorMm = (float)(sum / rep.measured);
                rep.rmsErrorMm = (float)Math.Sqrt(ss / rep.measured);
                rep.maxErrorMm = (float)max;
                rep.meanPixelError = (float)(psum / rep.measured);
                rep.maxPixelError = (float)pmax;
            }
            rep.passed = rep.measured > 0 && rep.missed == 0 && rep.rmsErrorMm <= thresholds.maxRmsMm && rep.maxErrorMm <= thresholds.maxErrorMm;
            return rep;
        }
    }

    // -------------------------------------------------------------------------------------------------
    // Stable measurement capture
    // -------------------------------------------------------------------------------------------------

    [Serializable]
    public class CaptureSettings
    {
        [Range(3, 500)] public int minSamples = 20;
        [Tooltip("The controller must be held still for this long (seconds).")]
        [Range(0.1f, 10f)] public float captureDuration = 0.8f;
        [Tooltip("Maximum positional standard deviation inside the capture window (mm).")]
        [Range(0.2f, 50f)] public float maxPositionStdMm = 4f;
        [Tooltip("Maximum angular standard deviation inside the capture window (degrees).")]
        [Range(0.05f, 20f)] public float maxAngularStdDeg = 0.8f;
        [Tooltip("Samples older than this are stale and reset the capture (ms).")]
        [Range(20f, 2000f)] public float staleTimeoutMs = 150f;
        [Tooltip("Above this speed the capture restarts (m/s): prevents accidental captures while moving.")]
        [Range(0.005f, 2f)] public float maxSpeed = 0.06f;
        [Tooltip("Give up after this long without a stable window (seconds, 0 = never).")]
        [Range(0f, 120f)] public float timeout = 20f;

        public void Validate()
        {
            minSamples = Mathf.Clamp(minSamples, 3, 500);
            captureDuration = Mathf.Clamp(captureDuration, 0.1f, 10f);
            maxPositionStdMm = Mathf.Clamp(maxPositionStdMm, 0.2f, 50f);
            maxAngularStdDeg = Mathf.Clamp(maxAngularStdDeg, 0.05f, 20f);
            staleTimeoutMs = Mathf.Clamp(staleTimeoutMs, 20f, 2000f);
            maxSpeed = Mathf.Clamp(maxSpeed, 0.005f, 2f);
            timeout = Mathf.Clamp(timeout, 0f, 120f);
        }
    }

    /// <summary>One tracking sample in the normalized tracking space.</summary>
    public struct TrackingSample
    {
        public bool valid;
        public float time;
        public float ageMs;
        public Vector3 nozzlePosition;
        public Vector3 nozzleDirection;
        public Vector3 controllerPosition;
    }

    public enum CaptureState
    {
        Idle,
        Collecting,
        Complete,
        Failed
    }

    /// <summary>
    /// Collects samples while the operator holds still and produces one robust measurement. Any invalid, stale or
    /// fast-moving sample restarts the window, so a capture can only complete over continuous, still, valid tracking.
    /// Pure C# (no Unity frame dependency) so it is unit tested deterministically.
    /// </summary>
    public class StableSampleCapture
    {
        public CaptureSettings settings;
        readonly List<TrackingSample> window = new List<TrackingSample>(512);
        TrackingSample last;
        bool hasLast;
        readonly List<TrackingSample> motion = new List<TrackingSample>(64);
        /// <summary>Speed is measured over this baseline so sensor noise between consecutive samples is not mistaken for motion.</summary>
        public const float SpeedBaseline = 0.15f;
        /// <summary>A single step larger than this is a jump (re-acquisition): restart.</summary>
        public const float MaxStep = 0.03f;
        float startTime;

        public CaptureState State { get; private set; } = CaptureState.Idle;
        /// <summary>0..1 fraction of the required still window collected.</summary>
        public float Progress { get; private set; }
        /// <summary>1 = perfectly still, 0 = at the limit or worse.</summary>
        public float Stability { get; private set; }
        public string LastRejection { get; private set; } = "";
        public int Restarts { get; private set; }
        public int RejectedSamples { get; private set; }
        public float PositionStdMm { get; private set; }
        public float AngularStdDeg { get; private set; }
        public CalibrationObservation Result { get; private set; }

        public StableSampleCapture(CaptureSettings settings)
        {
            this.settings = settings ?? new CaptureSettings();
        }

        public void Begin(float time)
        {
            window.Clear();
            motion.Clear();
            hasLast = false;
            startTime = time;
            Progress = 0f;
            Stability = 0f;
            Restarts = 0;
            RejectedSamples = 0;
            LastRejection = "";
            Result = null;
            State = CaptureState.Collecting;
        }

        public void Cancel()
        {
            window.Clear();
            State = CaptureState.Idle;
            Progress = 0f;
        }

        void Restart(string why)
        {
            if (window.Count > 0) Restarts++;
            window.Clear();
            motion.Clear();
            hasLast = false;
            Progress = 0f;
            LastRejection = why;
        }

        /// <summary>Feeds one sample; returns true when the capture completed on this sample.</summary>
        public bool Feed(in TrackingSample s)
        {
            if (State != CaptureState.Collecting) return false;
            if (settings.timeout > 0f && s.time - startTime > settings.timeout)
            {
                State = CaptureState.Failed;
                LastRejection = "timed out: could not hold the controller still with valid tracking";
                return false;
            }
            if (!s.valid || !CalibrationMath.IsFinite(s.nozzlePosition) || !CalibrationMath.IsFinite(s.nozzleDirection))
            {
                RejectedSamples++;
                Restart("tracking lost - sample rejected");
                return false;
            }
            if (s.ageMs > settings.staleTimeoutMs)
            {
                RejectedSamples++;
                Restart("stale tracking data");
                return false;
            }
            if (hasLast && Vector3.Distance(s.nozzlePosition, last.nozzlePosition) > MaxStep)
            {
                RejectedSamples++;
                Restart($"moving too fast: position jump {Vector3.Distance(s.nozzlePosition, last.nozzlePosition) * 100f:F1} cm");
                last = s;
                hasLast = true;
                motion.Add(s);
                return false;
            }
            last = s;
            hasLast = true;
            motion.Add(s);
            while (motion.Count > 2 && s.time - motion[1].time >= SpeedBaseline) motion.RemoveAt(0);
            float baseline = s.time - motion[0].time;
            if (baseline >= SpeedBaseline * 0.66f)
            {
                float speed = Vector3.Distance(s.nozzlePosition, motion[0].nozzlePosition) / baseline;
                if (speed > settings.maxSpeed)
                {
                    RejectedSamples++;
                    Restart($"moving too fast ({speed * 100f:F0} cm/s)");
                    motion.Add(s);
                    return false;
                }
            }
            window.Add(s);
            // Keep only the trailing capture window.
            while (window.Count > settings.minSamples && s.time - window[0].time > settings.captureDuration)
                window.RemoveAt(0);

            ComputeSpread(window, out var meanPos, out var meanDir, out float posStd, out float angStd);
            PositionStdMm = posStd * 1000f;
            AngularStdDeg = angStd;
            float posQ = 1f - PositionStdMm / settings.maxPositionStdMm;
            float angQ = 1f - AngularStdDeg / settings.maxAngularStdDeg;
            Stability = Mathf.Clamp01(Mathf.Min(posQ, angQ));
            float span = window.Count > 1 ? window[window.Count - 1].time - window[0].time : 0f;
            Progress = Mathf.Clamp01(Mathf.Min(span / settings.captureDuration, window.Count / (float)settings.minSamples));

            if (PositionStdMm > settings.maxPositionStdMm || AngularStdDeg > settings.maxAngularStdDeg)
            {
                // Unsteady but not fast: keep the window sliding; the old samples drop out as the hand settles.
                LastRejection = PositionStdMm > settings.maxPositionStdMm ? $"position jitter {PositionStdMm:F1} mm" : $"angle jitter {AngularStdDeg:F2}°";
                Progress = Mathf.Min(Progress, 0.95f);
                return false;
            }
            if (span + 1e-4f < settings.captureDuration || window.Count < settings.minSamples) return false;

            Result = Robust(window);
            Result.rejectedSamples = RejectedSamples;
            Result.captureSeconds = s.time - startTime;
            State = CaptureState.Complete;
            Progress = 1f;
            LastRejection = "";
            return true;
        }

        static void ComputeSpread(List<TrackingSample> w, out Vector3 meanPos, out Vector3 meanDir, out float posStd, out float angStd)
        {
            meanPos = Vector3.zero;
            meanDir = Vector3.zero;
            foreach (var s in w)
            {
                meanPos += s.nozzlePosition;
                meanDir += s.nozzleDirection.normalized;
            }
            meanPos /= Mathf.Max(1, w.Count);
            meanDir = meanDir.sqrMagnitude > 1e-12f ? meanDir.normalized : Vector3.forward;
            double ps = 0, a = 0;
            foreach (var s in w)
            {
                ps += (s.nozzlePosition - meanPos).sqrMagnitude;
                float ang = Vector3.Angle(meanDir, s.nozzleDirection);
                a += ang * ang;
            }
            posStd = (float)Math.Sqrt(ps / Mathf.Max(1, w.Count));
            angStd = (float)Math.Sqrt(a / Mathf.Max(1, w.Count));
        }

        /// <summary>Median-based robust mean: samples further than 2.5 robust sigmas from the median are dropped.</summary>
        public static CalibrationObservation Robust(List<TrackingSample> w)
        {
            var xs = new List<double>();
            var ys = new List<double>();
            var zs = new List<double>();
            foreach (var s in w)
            {
                xs.Add(s.nozzlePosition.x);
                ys.Add(s.nozzlePosition.y);
                zs.Add(s.nozzlePosition.z);
            }
            var med = new Vector3((float)CalibrationMath.Median(xs), (float)CalibrationMath.Median(ys), (float)CalibrationMath.Median(zs));
            var dists = new List<double>();
            foreach (var s in w) dists.Add(Vector3.Distance(s.nozzlePosition, med));
            double mad = CalibrationMath.Median(dists);
            double limit = Math.Max(2.5 * 1.4826 * mad, 0.001);

            Vector3 p = Vector3.zero, d = Vector3.zero, c = Vector3.zero;
            var kept = new List<TrackingSample>();
            for (int i = 0; i < w.Count; i++)
            {
                if (dists[i] > limit) continue;
                kept.Add(w[i]);
                p += w[i].nozzlePosition;
                d += w[i].nozzleDirection.normalized;
                c += w[i].controllerPosition;
            }
            int n = Mathf.Max(1, kept.Count);
            ComputeSpread(kept, out _, out _, out float posStd, out float angStd);
            return new CalibrationObservation
            {
                position = p / n,
                direction = d.sqrMagnitude > 1e-12f ? d.normalized : Vector3.forward,
                controllerPosition = c / n,
                sampleCount = kept.Count,
                rejectedSamples = w.Count - kept.Count,
                positionStdMm = posStd * 1000f,
                angularStdDeg = angStd
            };
        }
    }
}
