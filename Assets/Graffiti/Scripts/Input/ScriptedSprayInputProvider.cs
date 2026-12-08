using System;
using UnityEngine;

namespace Graffiti
{
    /// <summary>
    /// Input provider driven by code (diagnostic sequence, automated tests, attract mode).
    /// Aim is given in viewport coordinates so the same script works in every scene.
    /// <see cref="Play"/> animates a path every frame so tests see the same per-frame motion as a real device.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class ScriptedSprayInputProvider : MonoBehaviour, ISprayInputProvider, IVirtualDistanceProvider
    {
        public Vector2 viewportPosition = new Vector2(0.5f, 0.5f);
        public bool trigger;
        [Range(0f, 1f)] public float pressure = 1f;
        public float sprayDistance = 0.3f;
        public bool valid = true;

        Func<float, Vector2> path;
        float pathDuration;
        float pathTime;
        int startFrame;

        public string ProviderName => "Scripted";
        public bool IsAvailable => true;
        public bool IsPlaying => path != null;

        public float VirtualDistance
        {
            get => sprayDistance;
            set => sprayDistance = value;
        }

        /// <summary>Sprays along <paramref name="viewportPath"/> (t = 0..1) for <paramref name="duration"/> seconds.</summary>
        public void Play(Func<float, Vector2> viewportPath, float duration)
        {
            path = viewportPath;
            pathDuration = Mathf.Max(duration, 1e-3f);
            pathTime = 0f;
            startFrame = Time.frameCount;
            viewportPosition = path(0f);
            trigger = false;
        }

        public void PlayLine(Vector2 from, Vector2 to, float duration)
        {
            Play(t => Vector2.Lerp(from, to, t), duration);
        }

        void Update()
        {
            if (path == null) return;
            // First frame only aims (no spray), so strokes never bridge from a previous position.
            if (Time.frameCount == startFrame) return;
            trigger = true;
            pathTime += Time.deltaTime;
            float t = Mathf.Clamp01(pathTime / pathDuration);
            viewportPosition = path(t);
            if (t >= 1f)
            {
                path = null;
                trigger = false;
            }
        }

        public SprayInputState ReadState(Camera camera, SprayNozzleSettings nozzle)
        {
            if (camera == null) return SprayInputState.Invalid;
            Ray ray = camera.ViewportPointToRay(new Vector3(viewportPosition.x, viewportPosition.y, 0f));
            return new SprayInputState
            {
                valid = valid,
                hasScreenPosition = true,
                screenPosition = camera.ViewportToScreenPoint(viewportPosition),
                aimRay = ray,
                nozzlePosition = ray.origin,
                nozzleRotation = Quaternion.LookRotation(ray.direction),
                virtualNozzle = true,
                trigger = trigger,
                pressure = trigger ? pressure : 0f,
                sprayDistance = nozzle.ClampDistance(sprayDistance)
            };
        }
    }
}
