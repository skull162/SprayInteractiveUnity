using UnityEngine;

namespace Graffiti
{
    /// <summary>
    /// Procedural aerosol nozzle model. Converts a surface hit + nozzle distance + brush settings into a
    /// <see cref="PaintStamp"/>. The GPU kernel renders the four layers (dense core, noisy aerosol falloff,
    /// micro droplets, overspray) from these parameters with seeded noise, so no two stamps repeat.
    /// </summary>
    public class AerosolBrush
    {
        uint seedCounter = 1;
        uint rng = 0x9E3779B9u;

        /// <summary>Droplets emitted per second of spraying at droplet density 1.</summary>
        public float dropletRate = 420f;
        /// <summary>Base droplet radius in metres at medium distance and droplet size 1.</summary>
        public float baseDropletSize = 0.0026f;

        public void ResetSeed(uint seed = 1)
        {
            seedCounter = seed;
            rng = 0x9E3779B9u ^ (seed * 0x85EBCA6Bu);
        }

        float NextRandom()
        {
            // xorshift32: deterministic, allocation free.
            rng ^= rng << 13;
            rng ^= rng >> 17;
            rng ^= rng << 5;
            return (rng & 0xFFFFFF) / 16777216f;
        }

        /// <summary>World-space spray radius for the given distance.</summary>
        public static float RadiusAt(BrushSettings b, SprayNozzleSettings nozzle, float distance)
        {
            float t = nozzle.Normalized(distance);
            return b.brushSize * SprayNozzleSettings.Tri(t, nozzle.closeRadius, 1f, nozzle.farRadius);
        }

        public PaintStamp Build(Vector3 point, Vector3 sprayDirection, float distance, float emitSeconds,
                                Color color, BrushSettings b, SprayNozzleSettings nozzle, int maxDroplets)
        {
            float t = nozzle.Normalized(distance);
            return BuildCore(point, sprayDirection, t, RadiusAt(b, nozzle, distance), emitSeconds, 1f, color, b, nozzle, maxDroplets);
        }

        /// <summary>
        /// Stamp for a physically tracked nozzle: radius and the close/mid/far position <paramref name="t"/> come
        /// from <see cref="PhysicalSprayModel"/>; the V0.1 density / overspray / core / spread curves are reused.
        /// </summary>
        public PaintStamp BuildPhysical(Vector3 point, Vector3 sprayAxis, float t, float radius, float emitSeconds, float reachScale,
                                        float depthScale, Color color, BrushSettings b, SprayNozzleSettings nozzle, int maxDroplets)
        {
            var stamp = BuildCore(point, sprayAxis, t, radius, emitSeconds, reachScale, color, b, nozzle, maxDroplets);
            stamp.depthScale = Mathf.Max(depthScale, 1f);
            return stamp;
        }

        PaintStamp BuildCore(Vector3 point, Vector3 sprayDirection, float t, float radius, float emitSeconds, float reachScale,
                             Color color, BrushSettings b, SprayNozzleSettings nozzle, int maxDroplets)
        {
            // Narrow caps concentrate the same paint on a smaller area.
            float capConcentration = Mathf.Clamp(Mathf.Pow(0.075f / Mathf.Max(b.brushSize, 1e-3f), 0.6f), 0.6f, 2f);
            float density = SprayNozzleSettings.Tri(t, nozzle.closeDensity, 1f, nozzle.farDensity) * capConcentration;
            float overspray = b.oversprayIntensity * SprayNozzleSettings.Tri(t, nozzle.closeOverspray, 1f, nozzle.farOverspray);
            float core = SprayNozzleSettings.Tri(t, nozzle.closeCore, nozzle.midCore, nozzle.farCore);
            float spread = b.aerosolSpread * SprayNozzleSettings.Tri(t, nozzle.closeSpread, 1f, nozzle.farSpread);

            // Droplet count follows emission time (Poisson-like stochastic rounding) -> frame-rate independent.
            float expected = dropletRate * b.dropletDensity * emitSeconds * Mathf.Lerp(0.6f, 1.4f, t);
            int droplets = Mathf.FloorToInt(expected);
            if (NextRandom() < expected - droplets) droplets++;
            droplets = Mathf.Min(droplets, maxDroplets);

            float dropletSize = baseDropletSize * b.dropletSize * Mathf.Sqrt(radius / Mathf.Max(b.brushSize, 1e-4f));

            // Palette colours are authored in sRGB; paint buffers are linear.
            Color lin = color.linear;
            Vector3 c = new Vector3(lin.r, lin.g, lin.b) * b.intensity;
            seedCounter = (seedCounter + 1) & 0xFFFFFF;
            if (seedCounter == 0) seedCounter = 1;

            return new PaintStamp
            {
                position = point,
                radius = radius,
                axis = sprayDirection.normalized,
                amount = emitSeconds,
                color = new Vector4(c.x, c.y, c.z, b.opacity),
                seed = seedCounter,
                density = density,
                overspray = overspray,
                coreFraction = core,
                dropletCount = droplets,
                dropletSize = dropletSize,
                wetness = b.wetness,
                spread = spread,
                reachScale = Mathf.Max(reachScale, 1f)
            };
        }
    }
}
