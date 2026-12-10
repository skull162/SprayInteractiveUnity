using System;
using UnityEngine;

namespace Graffiti
{
    /// <summary>
    /// V0.5 wet paint interaction (GraffitiManager › Wet Paint, edited in the WET PAINT &amp; DRIP SETTINGS panel).
    /// The existing liquid parameters (wetness, viscosity, drips, drying, gravity) stay in <see cref="BrushSettings"/>
    /// so presets and serialized values are unchanged; this class only adds the new behaviour.
    ///
    /// Drying model (no silent overrides):
    ///   - Drying Speed (BrushSettings) lowers each texel's wetness continuously (per second).
    ///   - Wet Paint Lifetime is a hard upper bound on wet age: paint older than the lifetime counts as dry even when
    ///     Drying Speed would keep it wet. Whichever happens first ends mixing and flowing. Only active with mixing on.
    /// </summary>
    public enum DripMode
    {
        /// <summary>Any spot holding more liquid than the Drip Threshold may start a drip (original behaviour).</summary>
        Classic,
        /// <summary>Only spots with stacked coats (paint sprayed over earlier paint) may start a drip.</summary>
        Layered
    }

    [Serializable]
    public class WetPaintSettings
    {
        [Header("A · Colour mixing")]
        [Tooltip("Off = legacy behaviour: new paint instantly covers, drips replace colour by volume.")]
        public bool enableColorMixing = true;
        [Tooltip("Share of the underlying wet pigment in the final mixed colour.")]
        [Range(0f, 1f)] public float mixingStrength = 0.65f;
        [Tooltip("Seconds for the displayed colour to (~95 %) reach the mixed colour. A real time-dependent process.")]
        [Range(0.1f, 10f)] public float mixingDuration = 3f;
        [Tooltip("Maximum time paint stays wet (seconds). Hard upper bound alongside Drying Speed.")]
        [Range(1f, 60f)] public float wetPaintLifetime = 12f;
        [Tooltip("Pigment diffusion between neighbouring wet texels (soft blending at wet colour boundaries).")]
        [Range(0f, 1f)] public float colorDiffusion = 0.35f;
        [Tooltip("Sideways attraction between neighbouring liquid streams and pigment merging of colliding liquid.")]
        [Range(0f, 1f)] public float dripMergeStrength = 0.75f;
        [Tooltip("How strongly partially dried paint resists mixing (1 = dry paint is simply covered).")]
        [Range(0f, 1f)] public float dryPaintResistance = 1f;

        [Tooltip("Editing a setting in the panel re-liquefies the paint already on the active target (wetness from Paint " +
                 "Wetness, drip and wet clocks restarted) so the change is visible on existing paint immediately. " +
                 "Off = settings apply to new paint only.")]
        public bool livePreviewOnExistingPaint = true;

        [Header("B · Drip mode")]
        [Tooltip("Classic = any spot over the Drip Threshold may drip. Layered = paint is hard to drip: only spots where " +
                 "coats are stacked on top of each other can start a drip (a single coat never drips, however long it is sprayed).")]
        public DripMode dripMode = DripMode.Classic;
        [Tooltip("Layered: number of coats on a spot before it may start a drip (2 = paint over paint).")]
        [Range(1, 5)] public int coatsToDrip = 2;
        [Tooltip("Layered: seconds a spot must go without paint before new paint on it counts as a new coat. " +
                 "Shorter = quick back-and-forth passes already stack.")]
        [Range(0.1f, 5f)] public float coatGap = 0.5f;
        [Tooltip("Layered: liquid a pass must leave on a spot to count as a coat (light overspray / dusting never counts).")]
        [Range(0.05f, 3f)] public float minCoatThickness = 0.4f;
        [Tooltip("Layered: extra multiplier on the Drip Threshold for stacked paint. Higher = stacked paint needs more volume to drip.")]
        [Range(1f, 4f)] public float layeredDripResistance = 1.3f;

        [Header("C · Advanced drip shape")]
        [Tooltip("Maximum distance a drip travels (metres).")]
        [Range(0.05f, 2f)] public float dripMaxLength = 0.5f;
        [Tooltip("Drip head volume multiplier: bigger, glossier heads and lighter trails.")]
        [Range(0.5f, 3f)] public float dripHeadSize = 1.2f;
        [Tooltip("How much the trail thins along the drip.")]
        [Range(0f, 1f)] public float dripTaper = 0.65f;
        [Tooltip("Lateral variation of the drip path.")]
        [Range(0f, 1f)] public float dripWaviness = 0.15f;
        [Tooltip("Stream holds together: smoother path and less residue left behind.")]
        [Range(0f, 1f)] public float dripCohesion = 0.7f;

        public void ResetMixing()
        {
            var d = new WetPaintSettings();
            enableColorMixing = d.enableColorMixing;
            mixingStrength = d.mixingStrength;
            mixingDuration = d.mixingDuration;
            wetPaintLifetime = d.wetPaintLifetime;
            colorDiffusion = d.colorDiffusion;
            dripMergeStrength = d.dripMergeStrength;
            dryPaintResistance = d.dryPaintResistance;
        }

        public void ResetDripShape()
        {
            var d = new WetPaintSettings();
            dripMaxLength = d.dripMaxLength;
            dripHeadSize = d.dripHeadSize;
            dripTaper = d.dripTaper;
            dripWaviness = d.dripWaviness;
            dripCohesion = d.dripCohesion;
            coatsToDrip = d.coatsToDrip;              // the mode itself is kept: a reset restores its parameters only
            coatGap = d.coatGap;
            minCoatThickness = d.minCoatThickness;
            layeredDripResistance = d.layeredDripResistance;
        }

        public void Validate()
        {
            mixingStrength = Mathf.Clamp01(mixingStrength);
            mixingDuration = Mathf.Clamp(mixingDuration, 0.1f, 10f);
            wetPaintLifetime = Mathf.Clamp(wetPaintLifetime, 1f, 60f);
            colorDiffusion = Mathf.Clamp01(colorDiffusion);
            dripMergeStrength = Mathf.Clamp01(dripMergeStrength);
            dryPaintResistance = Mathf.Clamp01(dryPaintResistance);
            dripMaxLength = Mathf.Clamp(dripMaxLength, 0.05f, 2f);
            dripHeadSize = Mathf.Clamp(dripHeadSize, 0.5f, 3f);
            dripTaper = Mathf.Clamp01(dripTaper);
            dripWaviness = Mathf.Clamp01(dripWaviness);
            dripCohesion = Mathf.Clamp01(dripCohesion);
            coatsToDrip = Mathf.Clamp(coatsToDrip, 1, 5);
            coatGap = Mathf.Clamp(coatGap, 0.1f, 5f);
            minCoatThickness = Mathf.Clamp(minCoatThickness, 0.05f, 3f);
            layeredDripResistance = Mathf.Clamp(layeredDripResistance, 1f, 4f);
        }
    }
}
