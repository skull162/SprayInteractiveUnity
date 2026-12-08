using UnityEngine;

namespace Graffiti
{
    /// <summary>
    /// Lightweight visual of the aerosol jet: tiny, short-lived particles travelling from the nozzle to the
    /// surface inside the spray cone. Purely cosmetic; the GPU paint buffers are the authoritative result.
    /// </summary>
    [RequireComponent(typeof(ParticleSystem))]
    public class SprayParticleController : MonoBehaviour
    {
        public Material particleMaterial;
        [Tooltip("Particles per second at quality scale 1.")]
        public float emissionRate = 900f;
        public float particleSpeed = 4f;
        public Vector2 sizeRange = new Vector2(0.004f, 0.012f);
        [Range(0f, 1f)] public float alpha = 0.55f;
        public int maxParticles = 1500;

        ParticleSystem system;
        ParticleSystem.EmitParams emitParams;
        bool emitting;
        float carry;

        void Awake()
        {
            system = GetComponent<ParticleSystem>();
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = system.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxParticles;
            main.startSpeed = 0f;
            main.startLifetime = 0.1f;
            main.gravityModifier = 0f;
            var emission = system.emission;
            emission.enabled = false;
            var shape = system.shape;
            shape.enabled = false;
            var r = GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.maxParticleSize = 0.02f;
            if (particleMaterial != null) r.sharedMaterial = particleMaterial;
            system.Play();
        }

        public void SetEmitting(bool on)
        {
            emitting = on;
            if (!on) carry = 0f;
        }

        public void Emit(Vector3 nozzle, Vector3 target, float sprayRadius, Color color, float dt, float qualityScale)
        {
            if (!emitting || system == null) return;
            Vector3 axis = target - nozzle;
            float length = axis.magnitude;
            if (length < 1e-4f) return;
            axis /= length;

            carry += emissionRate * qualityScale * dt;
            int count = Mathf.FloorToInt(carry);
            carry -= count;
            if (count <= 0) return;

            Vector3 right = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.95f ? Vector3.up : Vector3.right).normalized;
            Vector3 up = Vector3.Cross(right, axis);
            float coneTan = sprayRadius / length;
            Color32 c = new Color(color.r, color.g, color.b, alpha);

            for (int i = 0; i < count; i++)
            {
                Vector2 disk = Random.insideUnitCircle * coneTan;
                Vector3 dir = (axis + right * disk.x + up * disk.y).normalized;
                float travel = Random.Range(0.08f, 1f) * length;
                emitParams.position = nozzle + dir * (length - travel);
                emitParams.velocity = dir * particleSpeed;
                emitParams.startLifetime = travel / particleSpeed;
                emitParams.startSize = Random.Range(sizeRange.x, sizeRange.y);
                emitParams.startColor = c;
                system.Emit(emitParams, 1);
            }
        }
    }
}
