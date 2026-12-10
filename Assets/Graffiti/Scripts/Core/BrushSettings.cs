using System;
using UnityEngine;

namespace Graffiti
{
    /// <summary>
    /// Every tunable parameter of the aerosol brush and of the wet-paint simulation.
    /// Presets store one of these; the runtime keeps an editable working copy.
    /// </summary>
    [Serializable]
    public class BrushSettings
    {
        [Header("Stroke")]
        [Tooltip("Spray radius (metres) at medium nozzle distance.")]
        [Range(0.01f, 0.6f)] public float brushSize = 0.09f;
        [Range(0f, 1f)] public float opacity = 1f;
        [Tooltip("Pigment brightness multiplier (values above 1 give a neon, projected look).")]
        [Range(0.2f, 3f)] public float intensity = 1.1f;
        [Tooltip("Spray intensity: paint emitted per second.")]
        [Range(0.1f, 4f)] public float flowRate = 1f;

        [Header("Aerosol")]
        [Range(0f, 0.98f)] public float hardness = 0.55f;
        [Range(0f, 3f)] public float coreDensity = 1f;
        [Tooltip("Aerosol falloff width as a fraction of the brush radius.")]
        [Range(0.3f, 2.5f)] public float aerosolSpread = 1f;
        [Range(0f, 1f)] public float noiseStrength = 0.6f;
        [Range(0f, 3f)] public float dropletDensity = 1f;
        [Range(0.1f, 4f)] public float dropletSize = 1f;
        [Range(0f, 3f)] public float oversprayIntensity = 1f;
        [Tooltip("Overspray reach as a multiple of the brush radius.")]
        [Range(1f, 5f)] public float oversprayRadius = 2.4f;
        [Tooltip("Overspray edge: 0 = tight mist, 1 = long gentle fade. The mist always fades to zero (no hard ring).")]
        [Range(0f, 1f)] public float oversprayFalloff = 0.5f;
        [Tooltip("0 = round, even mist. Higher = irregular edge and patchy clumps of speckles.")]
        [Range(0f, 1f)] public float oversprayRandomness = 0.4f;

        [Header("Wet paint & drips")]
        [Range(0f, 3f)] public float wetness = 1f;
        [Range(0f, 5f)] public float viscosity = 1f;
        public bool enableDrips = true;
        [Tooltip("Paint thickness needed before drips form.")]
        [Range(0.2f, 10f)] public float dripThreshold = 1.5f;
        [Tooltip("Drip speed in metres per second on a vertical wall (before viscosity).")]
        [Range(0.01f, 1f)] public float dripSpeed = 0.16f;
        [Tooltip("Wetness lost per second. 0.1 = paint dries in about 10 s.")]
        [Range(0.01f, 2f)] public float dryingSpeed = 0.1f;
        [Range(0f, 3f)] public float gravityStrength = 1f;
        [Tooltip("Maximum travel time of a drip (limits its length).")]
        [Range(0.5f, 20f)] public float maxDripLifetime = 7f;
        [Tooltip("Typical drip width in metres.")]
        [Range(0.003f, 0.06f)] public float dripWidth = 0.012f;
        [Range(0f, 1f)] public float dripVariation = 0.6f;

        [Header("Look")]
        [Range(0f, 1f)] public float surfaceGloss = 0.8f;
        [Range(0f, 1f)] public float emission = 0.06f;
        public bool particles = true;
        [Tooltip("Cycle the hue along the stroke (rainbow strokes like the reference installation).")]
        public bool hueCycle = false;

        public BrushSettings Clone()
        {
            return (BrushSettings)MemberwiseClone();
        }

        public void CopyFrom(BrushSettings other)
        {
            if (other == null) return;
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(other), this);
        }
    }

    /// <summary>
    /// Physical nozzle model: how the distance between nozzle and surface changes the spray.
    /// Values are given for the minimum (close), middle and maximum (far) distance.
    /// The same settings will drive real tracked distance (PS Move) later.
    /// </summary>
    [Serializable]
    public class SprayNozzleSettings
    {
        [Tooltip("Closest virtual nozzle distance in metres.")]
        [Range(0.01f, 1f)] public float minDistance = 0.05f;
        [Tooltip("Farthest virtual nozzle distance in metres.")]
        [Range(0.1f, 3f)] public float maxDistance = 0.55f;
        [Range(0.01f, 3f)] public float defaultDistance = 0.3f;

        [Header("Close / Far multipliers (middle distance = 1)")]
        public float closeRadius = 0.45f;
        public float farRadius = 2.3f;
        public float closeDensity = 1.7f;
        public float farDensity = 0.35f;
        public float closeOverspray = 0.3f;
        public float farOverspray = 1.8f;
        public float closeSpread = 0.75f;
        public float farSpread = 1.25f;

        [Header("Core fraction of radius")]
        public float closeCore = 0.74f;
        public float midCore = 0.6f;
        public float farCore = 0.32f;

        public float Normalized(float distance)
        {
            return Mathf.InverseLerp(minDistance, maxDistance, distance);
        }

        public float ClampDistance(float distance)
        {
            return Mathf.Clamp(distance, minDistance, maxDistance);
        }

        /// <summary>Piecewise-linear close → mid → far.</summary>
        public static float Tri(float t, float close, float mid, float far)
        {
            return t < 0.5f ? Mathf.Lerp(close, mid, t * 2f) : Mathf.Lerp(mid, far, (t - 0.5f) * 2f);
        }
    }

    public enum GraffitiQualityLevel
    {
        Low,
        Medium,
        High
    }

    public readonly struct QualityProfile
    {
        public readonly int resolution;
        public readonly float simulationRate;
        public readonly int maxDropletsPerStamp;
        public readonly float particleScale;

        public QualityProfile(int resolution, float simulationRate, int maxDropletsPerStamp, float particleScale)
        {
            this.resolution = resolution;
            this.simulationRate = simulationRate;
            this.maxDropletsPerStamp = maxDropletsPerStamp;
            this.particleScale = particleScale;
        }

        public static QualityProfile For(GraffitiQualityLevel level)
        {
            switch (level)
            {
                case GraffitiQualityLevel.Low: return new QualityProfile(1024, 20f, 16, 0.5f);
                case GraffitiQualityLevel.High: return new QualityProfile(4096, 60f, 48, 1.25f);
                default: return new QualityProfile(2048, 30f, 32, 1f);
            }
        }
    }
}
