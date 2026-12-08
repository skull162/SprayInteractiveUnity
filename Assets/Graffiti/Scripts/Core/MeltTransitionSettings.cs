using System;
using UnityEngine;

namespace Graffiti
{
    /// <summary>
    /// Liquid melt clear transition: the painted artwork is advected down the surface's baked gravity flow on the GPU
    /// (MeltKernel), with region-dependent speeds, viscous trails, droplet break-up and drainage, then all paint
    /// buffers are cleared. Defaults are tuned for a 3 s premium transition without further adjustment.
    /// </summary>
    [Serializable]
    public class MeltTransitionSettings
    {
        [Tooltip("Animated (melt) clear by default. Off = every clear is instant.")]
        public bool enableMeltTransition = true;
        [Range(0.5f, 10f)] public float transitionDuration = 3f;
        [Tooltip("Overall flow speed multiplier.")]
        [Range(0.2f, 3f)] public float meltSpeed = 1f;
        [Range(0f, 3f)] public float gravityStrength = 1f;
        [Tooltip("Thicker liquid moves slower and leaves longer, glossier trails.")]
        [Range(0f, 1f)] public float liquidViscosity = 0.45f;
        [Tooltip("How differently separate regions of the artwork melt (0 = uniform).")]
        [Range(0f, 1f)] public float flowVariation = 0.75f;
        [Tooltip("Length of the liquid trails left behind the flowing paint.")]
        [Range(0f, 3f)] public float dripLength = 1f;
        [Tooltip("How strongly trails break up into separate droplets.")]
        [Range(0f, 1f)] public float dropletDensity = 0.6f;
        [Tooltip("Sideways liquid wobble.")]
        [Range(0f, 1f)] public float horizontalDistortion = 0.35f;
        [Tooltip("Paint body / volume: thicker paint flows faster, bulges at drip heads and leaves longer streams.")]
        [Range(0.2f, 3f)] public float liquidThickness = 1f;

        /// <summary>
        /// Base downward displacement in canvas heights at normalized time s (before region / lane / thickness factors):
        /// a slow creep in stage 1, accelerating melt in stage 2, fast drainage in stage 3.
        /// </summary>
        public static float Displacement(float s)
        {
            s = Mathf.Clamp01(s);
            return 0.04f * s + 2.6f * Mathf.Pow(s, 3.2f);
        }

        /// <summary>Remaining-pigment multiplier: what has not run off the surface drains away during the last ~20 %.</summary>
        public static float Drain(float s)
        {
            float k = Smooth(0.78f, 1f, s);
            return 1f - k * k * (2f - k);
        }

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        public void Validate()
        {
            transitionDuration = Mathf.Clamp(transitionDuration, 0.5f, 10f);
            meltSpeed = Mathf.Clamp(meltSpeed, 0.2f, 3f);
            gravityStrength = Mathf.Clamp(gravityStrength, 0f, 3f);
            liquidViscosity = Mathf.Clamp01(liquidViscosity);
            flowVariation = Mathf.Clamp01(flowVariation);
            dripLength = Mathf.Clamp(dripLength, 0f, 3f);
            dropletDensity = Mathf.Clamp01(dropletDensity);
            horizontalDistortion = Mathf.Clamp01(horizontalDistortion);
            liquidThickness = Mathf.Clamp(liquidThickness, 0.2f, 3f);
        }
    }
}
