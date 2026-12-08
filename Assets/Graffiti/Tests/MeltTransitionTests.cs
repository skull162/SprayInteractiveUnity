using NUnit.Framework;
using UnityEngine;

namespace Graffiti.Tests
{
    /// <summary>Melt clear transition: timing curves and settings validation (GPU behaviour is verified in Play Mode).</summary>
    public class MeltTransitionTests
    {
        [Test]
        public void Displacement_IsMonotonicAndStaged()
        {
            float prev = -1f;
            for (int i = 0; i <= 100; i++)
            {
                float d = MeltTransitionSettings.Displacement(i / 100f);
                Assert.That(d, Is.GreaterThanOrEqualTo(prev), "paint never moves back up");
                prev = d;
            }
            // Stage 1 (0-0.4 s of 3 s) barely moves; stage 2 visibly melts; by the end paint has left the canvas.
            Assert.That(MeltTransitionSettings.Displacement(0.4f / 3f), Is.LessThan(0.02f));
            Assert.That(MeltTransitionSettings.Displacement(1.8f / 3f), Is.InRange(0.3f, 0.8f));
            Assert.That(MeltTransitionSettings.Displacement(1f), Is.GreaterThan(2f));
        }

        [Test]
        public void Drain_KeepsPigmentUntilStage3AndEndsAtZero()
        {
            Assert.AreEqual(1f, MeltTransitionSettings.Drain(0f));
            Assert.AreEqual(1f, MeltTransitionSettings.Drain(1.8f / 3f), "no fade-out during the melt itself");
            Assert.That(MeltTransitionSettings.Drain(0.9f), Is.InRange(0.05f, 0.95f));
            Assert.That(MeltTransitionSettings.Drain(1f), Is.LessThan(1e-4f));
            float prev = 2f;
            for (int i = 0; i <= 100; i++)
            {
                float d = MeltTransitionSettings.Drain(i / 100f);
                Assert.That(d, Is.LessThanOrEqualTo(prev));
                prev = d;
            }
        }

        [Test]
        public void Settings_DefaultsAndValidation()
        {
            var s = new MeltTransitionSettings();
            Assert.IsTrue(s.enableMeltTransition, "animated clear is the default");
            Assert.AreEqual(3f, s.transitionDuration);
            s.transitionDuration = -5f;
            s.meltSpeed = 99f;
            s.dropletDensity = 4f;
            s.liquidThickness = 0f;
            s.Validate();
            Assert.AreEqual(0.5f, s.transitionDuration);
            Assert.AreEqual(3f, s.meltSpeed);
            Assert.AreEqual(1f, s.dropletDensity);
            Assert.AreEqual(0.2f, s.liquidThickness);
        }
    }
}
