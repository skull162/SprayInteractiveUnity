using NUnit.Framework;
using UnityEngine;

namespace Graffiti.Tests
{
    public class GraffitiCoreTests
    {
        [Test]
        public void StrokeInterpolator_EmissionIsFrameRateIndependent()
        {
            var samples = new StrokeInterpolator.Sample[96];
            var surface = new GameObject("S").AddComponent<MeshFilter>().gameObject.AddComponent<MeshRenderer>().gameObject.AddComponent<PaintableSurface>();
            try
            {
                float Total(int frames)
                {
                    var interp = new StrokeInterpolator();
                    float sum = 0f;
                    float dt = 1f / frames;
                    for (int f = 0; f < frames; f++)
                    {
                        float x = f / (float)frames * 2f;
                        var ray = new Ray(new Vector3(x, 0, -5), Vector3.forward);
                        int n = interp.Build(ray, new Vector3(x, 0, 0), surface, 0.3f, dt, 0.02f, samples);
                        for (int i = 0; i < n; i++) sum += samples[i].amount;
                    }
                    return sum;
                }
                Assert.AreEqual(1f, Total(30), 1e-4f);
                Assert.AreEqual(1f, Total(144), 1e-4f);
            }
            finally
            {
                Object.DestroyImmediate(surface.gameObject);
            }
        }

        [Test]
        public void StrokeInterpolator_FastStrokeHasNoGaps()
        {
            var samples = new StrokeInterpolator.Sample[96];
            var go = new GameObject("S");
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>();
            var surface = go.AddComponent<PaintableSurface>();
            try
            {
                var interp = new StrokeInterpolator();
                interp.Build(new Ray(new Vector3(0, 0, -5), Vector3.forward), Vector3.zero, surface, 0.3f, 0.016f, 0.02f, samples);
                int n = interp.Build(new Ray(new Vector3(1, 0, -5), Vector3.forward), new Vector3(1, 0, 0), surface, 0.3f, 0.016f, 0.02f, samples);
                Assert.GreaterOrEqual(n, 50, "1 m at 2 cm spacing needs >= 50 samples");
                interp.Reset();
                n = interp.Build(new Ray(new Vector3(3, 0, -5), Vector3.forward), new Vector3(3, 0, 0), surface, 0.3f, 0.016f, 0.02f, samples);
                Assert.AreEqual(1, n, "After reset strokes must not be bridged");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Nozzle_FartherDistanceIsWiderAndThinner()
        {
            var nozzle = new SprayNozzleSettings();
            var b = new BrushSettings();
            var brush = new AerosolBrush();
            var close = brush.Build(Vector3.zero, Vector3.forward, nozzle.minDistance, 0.016f, Color.red, b, nozzle, 64);
            var far = brush.Build(Vector3.zero, Vector3.forward, nozzle.maxDistance, 0.016f, Color.red, b, nozzle, 64);
            Assert.Greater(far.radius, close.radius);
            Assert.Less(far.density, close.density);
            Assert.Greater(far.overspray, close.overspray);
            Assert.Less(far.coreFraction, close.coreFraction);
        }

        [Test]
        public void AerosolBrush_IsDeterministicPerSeed()
        {
            var nozzle = new SprayNozzleSettings();
            var b = new BrushSettings();
            var a1 = new AerosolBrush();
            var a2 = new AerosolBrush();
            a1.ResetSeed(7);
            a2.ResetSeed(7);
            for (int i = 0; i < 20; i++)
            {
                var s1 = a1.Build(Vector3.zero, Vector3.forward, 0.3f, 0.01f, Color.red, b, nozzle, 64);
                var s2 = a2.Build(Vector3.zero, Vector3.forward, 0.3f, 0.01f, Color.red, b, nozzle, 64);
                Assert.AreEqual(s1.seed, s2.seed);
                Assert.AreEqual(s1.dropletCount, s2.dropletCount);
            }
        }

        [Test]
        public void PaintStamp_StrideMatchesCompute()
        {
            Assert.AreEqual(PaintStamp.Stride, System.Runtime.InteropServices.Marshal.SizeOf<PaintStamp>());
        }
    }
}
