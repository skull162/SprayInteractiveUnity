using System;
using UnityEngine;

namespace Graffiti
{
    /// <summary>
    /// Physical spray model for a tracked nozzle (6DoF). Maps the measured nozzle-to-surface distance and the
    /// incidence angle onto the existing V0.1 brush:
    ///
    ///   radius(d) = brushSize * (r0 + d * tan(halfAngle)) / (r0 + dRef * tan(halfAngle))   (cone, equals brushSize at dRef)
    ///   t(d)      = 0..0.5 for minDistance..referenceDistance, 0.5..1 for referenceDistance..maxDistance
    ///               (drives the V0.1 close/mid/far density, overspray, core and spread curves)
    ///   amount   *= distance fade (smooth to 0 over fadeDistance beyond maxDistance)
    ///            *= cos(theta)^angleFalloff * grazing fade
    ///
    /// The stamp shader measures distance in the plane perpendicular to the spray axis, so an oblique axis
    /// already yields an ellipse stretched by 1/cos(theta) along the projected spray direction. Elongation is
    /// capped by tilting the effective stamp axis towards the surface normal to at most acos(1/maxElongation).
    /// All lengths are world metres; the engine converts them to each surface's object space, so UV layout,
    /// texture resolution and canvas size never change the physical footprint.
    /// </summary>
    [Serializable]
    public class PhysicalSprayModel
    {
        [Header("Distance (metres)")]
        [Range(0.01f, 0.5f)] public float minDistance = 0.05f;
        [Range(0.3f, 5f)] public float maxDistance = 1.5f;
        [Tooltip("Distance at which the radius equals the brush size of the active preset.")]
        [Range(0.05f, 1f)] public float referenceDistance = 0.25f;
        [Tooltip("Paint fades to zero over this distance beyond Max Distance.")]
        [Range(0f, 1f)] public float fadeDistance = 0.2f;

        [Header("Spray cone")]
        [Tooltip("Spray radius at the nozzle tip (metres).")]
        [Range(0f, 0.05f)] public float baseNozzleRadius = 0.004f;
        [Range(2f, 45f)] public float coneHalfAngleDegrees = 14f;
        [Range(0.002f, 0.1f)] public float minRadius = 0.008f;
        [Range(0.05f, 1f)] public float maxRadius = 0.45f;

        [Header("Angle")]
        [Tooltip("Paint concentration scales with cos(incidence)^falloff (the footprint area grows as 1/cos).")]
        [Range(0f, 2f)] public float angleFalloff = 0.6f;
        [Tooltip("Maximum footprint elongation (1 = always circular).")]
        [Range(1f, 6f)] public float maxElongation = 3.5f;
        [Tooltip("Incidence angle (degrees from the surface normal) where paint starts to fade.")]
        [Range(30f, 89f)] public float grazingFadeStart = 72f;
        [Tooltip("Incidence angle where no paint is deposited.")]
        [Range(31f, 90f)] public float grazingFadeEnd = 84f;

        public struct Result
        {
            public float distance;
            public float radius;
            /// <summary>Close (0) / mid (0.5) / far (1) position for the V0.1 curves.</summary>
            public float t;
            /// <summary>Multiplier on emitted paint (0 = deposit nothing).</summary>
            public float amountScale;
            /// <summary>Stamp axis after the elongation cap (unit, points into the surface).</summary>
            public Vector3 axis;
            public float incidenceDegrees;
            public float elongation;
        }

        public float RadiusAt(float distance, float brushSize)
        {
            float tan = Mathf.Tan(coneHalfAngleDegrees * Mathf.Deg2Rad);
            float d = Mathf.Max(distance, minDistance);
            float reference = baseNozzleRadius + referenceDistance * tan;
            float r = brushSize * (baseNozzleRadius + d * tan) / Mathf.Max(reference, 1e-5f);
            return Mathf.Clamp(r, minRadius, maxRadius);
        }

        public float DistanceT(float distance)
        {
            return distance <= referenceDistance
                ? 0.5f * Mathf.InverseLerp(minDistance, referenceDistance, distance)
                : 0.5f + 0.5f * Mathf.InverseLerp(referenceDistance, maxDistance, distance);
        }

        public float DistanceFade(float distance)
        {
            if (distance <= maxDistance) return 1f;
            if (fadeDistance <= 0f) return 0f;
            return 1f - Smooth(maxDistance, maxDistance + fadeDistance, distance);
        }

        public Result Evaluate(float distance, Vector3 sprayDirection, Vector3 surfaceNormal, float brushSize)
        {
            var r = new Result { distance = distance };
            Vector3 dir = sprayDirection.normalized;
            Vector3 n = surfaceNormal.normalized;
            float cos = Vector3.Dot(-dir, n);
            r.incidenceDegrees = Mathf.Acos(Mathf.Clamp(cos, -1f, 1f)) * Mathf.Rad2Deg;
            r.radius = RadiusAt(distance, brushSize);
            r.t = DistanceT(distance);

            if (cos <= 1e-4f)
            {
                r.amountScale = 0f;
                r.axis = -n;
                r.elongation = maxElongation;
                return r;
            }

            float grazing = 1f - Smooth(grazingFadeStart, Mathf.Max(grazingFadeEnd, grazingFadeStart + 0.01f), r.incidenceDegrees);
            r.amountScale = DistanceFade(distance) * Mathf.Pow(cos, angleFalloff) * grazing;

            // Cap the elongation 1/cos(theta) at maxElongation by limiting the effective incidence angle.
            float maxTheta = Mathf.Acos(1f / Mathf.Max(maxElongation, 1f));
            float theta = r.incidenceDegrees * Mathf.Deg2Rad;
            if (theta > maxTheta)
            {
                Vector3 tangent = dir - n * Vector3.Dot(dir, n);
                tangent = tangent.sqrMagnitude > 1e-10f ? tangent.normalized : Vector3.zero;
                r.axis = (-n * Mathf.Cos(maxTheta) + tangent * Mathf.Sin(maxTheta)).normalized;
                r.elongation = maxElongation;
            }
            else
            {
                r.axis = dir;
                r.elongation = 1f / cos;
            }
            return r;
        }

        public void Validate()
        {
            minDistance = Mathf.Clamp(minDistance, 0.01f, 0.5f);
            maxDistance = Mathf.Clamp(maxDistance, minDistance + 0.05f, 5f);
            referenceDistance = Mathf.Clamp(referenceDistance, minDistance, maxDistance);
            fadeDistance = Mathf.Clamp(fadeDistance, 0f, 1f);
            baseNozzleRadius = Mathf.Clamp(baseNozzleRadius, 0f, 0.05f);
            coneHalfAngleDegrees = Mathf.Clamp(coneHalfAngleDegrees, 2f, 45f);
            minRadius = Mathf.Clamp(minRadius, 0.002f, 0.1f);
            maxRadius = Mathf.Clamp(maxRadius, minRadius, 1f);
            angleFalloff = Mathf.Clamp(angleFalloff, 0f, 2f);
            maxElongation = Mathf.Clamp(maxElongation, 1f, 6f);
            grazingFadeStart = Mathf.Clamp(grazingFadeStart, 30f, 89f);
            grazingFadeEnd = Mathf.Clamp(grazingFadeEnd, grazingFadeStart + 0.5f, 90f);
        }

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }
    }
}
