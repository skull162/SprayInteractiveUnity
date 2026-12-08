using System;
using UnityEngine;

namespace Graffiti.Tracking
{
    public enum PoseFilterMode
    {
        Raw,
        /// <summary>One Euro filter (Casiez et al. 2012): low jitter at rest, low lag when moving.</summary>
        OneEuro
    }

    /// <summary>
    /// Low-latency 6DoF pose filter: One Euro on position and on orientation (quaternion slerp with an
    /// angular-speed driven cutoff), optional velocity-based prediction and jump rejection.
    /// PSMoveServiceEx already predicts poses (controller config prediction_time / ang_prediction_time,
    /// 25 ms on this machine), so local prediction defaults to 0 to avoid double prediction.
    /// </summary>
    [Serializable]
    public class PoseFilter
    {
        public PoseFilterMode mode = PoseFilterMode.OneEuro;
        [Tooltip("0 = no smoothing at rest (raw), 1 = strongest smoothing at rest.")]
        [Range(0f, 1f)] public float positionSmoothing = 0.4f;
        [Range(0f, 1f)] public float rotationSmoothing = 0.4f;
        [Tooltip("How quickly smoothing is released as speed increases (One Euro beta).")]
        [Range(0f, 1f)] public float responsiveness = 0.5f;
        [Tooltip("Extra local prediction (ms). The service already predicts; keep 0 unless lag is measured.")]
        [Range(0f, 100f)] public float predictionMs;
        [Tooltip("A sample further than this from the previous one (metres) is a tracking glitch: the stroke is broken and the filter restarts.")]
        [Range(0.01f, 2f)] public float maxPositionJump = 0.25f;
        [Range(5f, 180f)] public float maxRotationJumpDegrees = 60f;

        Vector3 pos, posVel, lastRawPos;
        Quaternion rot = Quaternion.identity, lastRawRot = Quaternion.identity;
        float angSpeed;
        bool initialized;

        public Vector3 Position => pos;
        public Quaternion Rotation => rot;
        public Vector3 Velocity => posVel;
        public float AngularSpeed => angSpeed;
        public bool Initialized => initialized;

        public void Reset()
        {
            initialized = false;
            posVel = Vector3.zero;
            angSpeed = 0f;
        }

        static float Alpha(float cutoffHz, float dt)
        {
            float tau = 1f / (2f * Mathf.PI * Mathf.Max(cutoffHz, 1e-3f));
            return 1f / (1f + tau / Mathf.Max(dt, 1e-5f));
        }

        /// <summary>Filters one sample. Returns false when the sample was a jump (caller breaks the stroke).</summary>
        public bool Step(Vector3 rawPos, Quaternion rawRot, float dt, out Vector3 outPos, out Quaternion outRot)
        {
            bool jumped = false;
            if (initialized)
            {
                if ((rawPos - lastRawPos).magnitude > maxPositionJump || Quaternion.Angle(rawRot, lastRawRot) > maxRotationJumpDegrees)
                {
                    jumped = true;
                    initialized = false;
                }
            }
            lastRawPos = rawPos;
            lastRawRot = rawRot;

            if (!initialized || mode == PoseFilterMode.Raw)
            {
                if (initialized && dt > 0f)
                {
                    posVel = (rawPos - pos) / dt;
                    angSpeed = Quaternion.Angle(rot, rawRot) / dt;
                }
                else
                {
                    posVel = Vector3.zero;
                    angSpeed = 0f;
                }
                pos = rawPos;
                rot = rawRot;
                initialized = true;
            }
            else
            {
                dt = Mathf.Max(dt, 1e-4f);
                // Position: One Euro. minCutoff 30 Hz (smoothing 0) .. 0.8 Hz (smoothing 1); beta in 1/m.
                float minCutoffP = Mathf.Lerp(30f, 0.8f, positionSmoothing);
                float betaP = Mathf.Lerp(0f, 60f, responsiveness);
                Vector3 rawVel = (rawPos - pos) / dt;
                posVel = Vector3.Lerp(posVel, rawVel, Alpha(1f, dt));
                float cutoffP = minCutoffP + betaP * posVel.magnitude;
                pos = Vector3.Lerp(pos, rawPos, Alpha(cutoffP, dt));

                // Orientation: same idea with angular speed (deg/s), beta per 100 deg/s.
                float minCutoffR = Mathf.Lerp(30f, 0.8f, rotationSmoothing);
                float betaR = Mathf.Lerp(0f, 0.6f, responsiveness);
                float rawAng = Quaternion.Angle(rot, rawRot) / dt;
                angSpeed = Mathf.Lerp(angSpeed, rawAng, Alpha(1f, dt));
                float cutoffR = minCutoffR + betaR * angSpeed;
                rot = Quaternion.Slerp(rot, rawRot, Alpha(cutoffR, dt));
            }

            outPos = pos;
            outRot = rot;
            if (predictionMs > 0f && initialized)
                outPos += posVel * (predictionMs * 0.001f);
            return !jumped;
        }

        public void Validate()
        {
            positionSmoothing = Mathf.Clamp01(positionSmoothing);
            rotationSmoothing = Mathf.Clamp01(rotationSmoothing);
            responsiveness = Mathf.Clamp01(responsiveness);
            predictionMs = Mathf.Clamp(predictionMs, 0f, 100f);
            maxPositionJump = Mathf.Clamp(maxPositionJump, 0.01f, 2f);
            maxRotationJumpDegrees = Mathf.Clamp(maxRotationJumpDegrees, 5f, 180f);
        }
    }
}
