using UnityEngine;

namespace Graffiti
{
    /// <summary>
    /// Splits the movement between two frames into evenly spaced sub-samples (gap-free fast strokes).
    /// The aim ray itself is interpolated and re-cast, so samples land on curved geometry instead of
    /// cutting through it. Emission is time based: the frame's spray time is divided between the
    /// samples, so total paint per second is independent of frame rate and of the sample count.
    /// </summary>
    public class StrokeInterpolator
    {
        public struct Sample
        {
            public Ray ray;
            public float distance;
            public float amount;
        }

        bool active;
        Ray lastRay;
        Vector3 lastPoint;
        float lastDistance;
        PaintableSurface lastSurface;

        public bool Active => active;
        public float StrokeLength { get; private set; }

        public void Reset()
        {
            active = false;
            lastSurface = null;
        }

        /// <summary>
        /// Fills <paramref name="samples"/> for this frame and returns the count.
        /// </summary>
        public int Build(Ray ray, Vector3 hitPoint, PaintableSurface surface, float sprayDistance, float emitSeconds,
                         float spacing, Sample[] samples)
        {
            int count;
            if (!active || surface != lastSurface)
            {
                samples[0] = new Sample { ray = ray, distance = sprayDistance, amount = emitSeconds };
                count = 1;
                StrokeLength = 0f;
            }
            else
            {
                float travelled = Vector3.Distance(lastPoint, hitPoint);
                count = Mathf.Clamp(Mathf.CeilToInt(travelled / Mathf.Max(spacing, 1e-4f)), 1, samples.Length);
                float amount = emitSeconds / count;
                for (int i = 0; i < count; i++)
                {
                    float t = (i + 1f) / count;
                    var r = new Ray(Vector3.Lerp(lastRay.origin, ray.origin, t),
                                    Vector3.Slerp(lastRay.direction, ray.direction, t));
                    samples[i] = new Sample { ray = r, distance = Mathf.Lerp(lastDistance, sprayDistance, t), amount = amount };
                }
                StrokeLength += travelled;
            }

            active = true;
            lastRay = ray;
            lastPoint = hitPoint;
            lastDistance = sprayDistance;
            lastSurface = surface;
            return count;
        }
    }
}
