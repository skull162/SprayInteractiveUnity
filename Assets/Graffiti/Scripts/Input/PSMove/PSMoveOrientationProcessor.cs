using System;
using UnityEngine;

namespace Graffiti.PSMove
{
    public enum PSMoveSmoothingMode
    {
        Raw,
        Smoothed,
        Adaptive
    }

    /// <summary>Controller-local pointing axis, expressed in the PSMoveService (source) frame.</summary>
    public enum PSMoveSourceAxis
    {
        NegZ,
        PosZ,
        PosY,
        NegY,
        PosX,
        NegX
    }

    /// <summary>
    /// Converts PSMoveService orientations to Unity, filters them and turns them into a 3DoF aim ray.
    ///
    /// Coordinate conversion (documented, not tuned by trial and error):
    ///   PSMoveService reports orientation as quaternion components (w, x, y, z) in a right-handed
    ///   frame: +X right, +Y up (gravity aligned by the IMU filter), +Z towards the user.
    ///   Unity is left-handed: +X right, +Y up, +Z forward. The two frames differ by the mirror
    ///   S = diag(1, 1, -1). A rotation R in the source frame becomes R' = S R S in Unity. For a
    ///   quaternion this mirrors the rotation axis (x, y, -z) and reverses the rotation sense, giving
    ///       unity = Quaternion(x: -x, y: -y, z: +z, w: w).
    ///   Vectors convert with S as well: source forward (0, 0, -1) -> Unity (0, 0, 1).
    ///   The controller's pointing (bulb) axis is local -Z in the source frame by default, as
    ///   measured by the previously working AirPaint V0.3 axis calibration on this setup;
    ///   it is configurable via <see cref="forwardAxis"/>.
    ///
    /// Aiming: the orientation is reduced to yaw (about world up) and pitch relative to a recentered
    /// reference direction, scaled by sensitivity / aim range, and mapped linearly to the tangent
    /// space of a view frustum (screen-linear cursor motion). Roll never moves the cursor.
    /// Nothing is accumulated over time: every frame is computed from the current quaternion.
    /// </summary>
    [Serializable]
    public class PSMoveOrientationProcessor
    {
        [Header("Axes")]
        [Tooltip("Pointing axis of the controller in the PSMoveService frame (bulb direction). Default -Z.")]
        public PSMoveSourceAxis forwardAxis = PSMoveSourceAxis.NegZ;
        [Tooltip("Extra controller-local rotation (degrees) applied after conversion, for unusual mounts.")]
        public Vector3 rotationOffsetEuler = Vector3.zero;

        [Header("Aim mapping")]
        [Tooltip("Physical yaw (degrees, either side of the recentered direction) that reaches the left/right canvas edge.")]
        [Range(5f, 90f)] public float aimRangeX = 28f;
        [Tooltip("Physical pitch (degrees, either side) that reaches the top/bottom canvas edge.")]
        [Range(5f, 90f)] public float aimRangeY = 18f;
        [Range(0.1f, 4f)] public float sensitivityX = 1f;
        [Range(0.1f, 4f)] public float sensitivityY = 1f;
        public bool invertX;
        public bool invertY;
        [Tooltip("Optional dead zone around the recentered direction (degrees). 0 = off.")]
        [Range(0f, 5f)] public float deadZoneDegrees;

        [Header("Smoothing")]
        public PSMoveSmoothingMode smoothing = PSMoveSmoothingMode.Adaptive;
        [Tooltip("0 = no smoothing, 1 = strongest (about 120 ms time constant at rest).")]
        [Range(0f, 1f)] public float smoothingStrength = 0.35f;
        [Tooltip("Adaptive mode: angular speed (deg/s) at which smoothing is halved.")]
        [Range(10f, 720f)] public float adaptiveSpeed = 90f;

        // Runtime state
        Quaternion lastConverted = Quaternion.identity;
        bool hasLast;
        Quaternion smoothed = Quaternion.identity;
        bool hasSmoothed;
        Vector3 referenceForward = Vector3.forward;
        bool hasReference;

        public Quaternion RawConverted { get; private set; } = Quaternion.identity;
        public Quaternion Filtered => smoothed;
        public Vector3 Forward { get; private set; } = Vector3.forward;
        public Vector3 Up { get; private set; } = Vector3.up;
        public bool HasReference => hasReference;
        public Vector3 ReferenceForward => referenceForward;
        /// <summary>Last yaw / pitch relative to the reference (degrees, before sensitivity).</summary>
        public Vector2 RelativeYawPitch { get; private set; }
        /// <summary>Last normalized aim (-1..1 spans the target view; may exceed 1 when pointing past the canvas).</summary>
        public Vector2 NormalizedAim { get; private set; }
        public float AngularSpeed { get; private set; }

        public static Quaternion SourceToUnity(float w, float x, float y, float z)
        {
            return new Quaternion(-x, -y, z, w);
        }

        /// <summary>Inverse of <see cref="SourceToUnity"/> (used by the simulator); returns (w, x, y, z) packed in a Quaternion's w/x/y/z.</summary>
        public static Quaternion UnityToSource(Quaternion u)
        {
            return new Quaternion(-u.x, -u.y, u.z, u.w);
        }

        public static Vector3 SourceAxisToUnity(PSMoveSourceAxis axis)
        {
            Vector3 src;
            switch (axis)
            {
                case PSMoveSourceAxis.PosZ: src = new Vector3(0, 0, 1); break;
                case PSMoveSourceAxis.PosY: src = new Vector3(0, 1, 0); break;
                case PSMoveSourceAxis.NegY: src = new Vector3(0, -1, 0); break;
                case PSMoveSourceAxis.PosX: src = new Vector3(1, 0, 0); break;
                case PSMoveSourceAxis.NegX: src = new Vector3(-1, 0, 0); break;
                default: src = new Vector3(0, 0, -1); break;
            }
            return new Vector3(src.x, src.y, -src.z); // mirror S = diag(1, 1, -1)
        }

        /// <summary>Local "up" used for roll display: the source axis orthogonal to forward that is closest to +Y (or -Z).</summary>
        Vector3 LocalUp()
        {
            Vector3 f = SourceAxisToUnity(forwardAxis);
            Vector3 candidate = Mathf.Abs(Vector3.Dot(f, Vector3.up)) > 0.9f ? Vector3.back : Vector3.up;
            return Vector3.Normalize(candidate - f * Vector3.Dot(candidate, f));
        }

        /// <summary>Validates, normalizes and converts a source quaternion, keeping sign continuity.</summary>
        public bool TryConvert(float w, float x, float y, float z, out Quaternion unity)
        {
            unity = Quaternion.identity;
            if (!IsFinite(w) || !IsFinite(x) || !IsFinite(y) || !IsFinite(z)) return false;
            float n2 = w * w + x * x + y * y + z * z;
            if (n2 < 1e-6f || n2 > 1e6f) return false;
            float inv = 1f / Mathf.Sqrt(n2);
            unity = SourceToUnity(w * inv, x * inv, y * inv, z * inv);
            if (hasLast && Quaternion.Dot(unity, lastConverted) < 0f)
                unity = new Quaternion(-unity.x, -unity.y, -unity.z, -unity.w);
            if (rotationOffsetEuler != Vector3.zero)
                unity = unity * Quaternion.Euler(rotationOffsetEuler);
            lastConverted = unity;
            hasLast = true;
            return true;
        }

        static bool IsFinite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);

        /// <summary>Feeds one converted orientation; returns the filtered orientation.</summary>
        public Quaternion Filter(Quaternion converted, float deltaTime)
        {
            RawConverted = converted;
            if (!hasSmoothed || smoothing == PSMoveSmoothingMode.Raw || smoothingStrength <= 0f)
            {
                AngularSpeed = hasSmoothed && deltaTime > 0f ? Quaternion.Angle(smoothed, converted) / deltaTime : 0f;
                smoothed = converted;
                hasSmoothed = true;
            }
            else
            {
                float dt = Mathf.Max(deltaTime, 1e-4f);
                AngularSpeed = Quaternion.Angle(smoothed, converted) / dt;
                float tau = smoothingStrength * 0.12f;
                if (smoothing == PSMoveSmoothingMode.Adaptive)
                    tau /= 1f + AngularSpeed / Mathf.Max(adaptiveSpeed, 1f);
                float k = 1f - Mathf.Exp(-dt / Mathf.Max(tau, 1e-4f));
                smoothed = Quaternion.Slerp(smoothed, converted, k);
            }

            Forward = smoothed * SourceAxisToUnity(forwardAxis);
            Up = smoothed * LocalUp();
            if (!hasReference) Recenter();
            return smoothed;
        }

        /// <summary>Makes the current pointing direction the canvas centre. Painting and brush settings are untouched.</summary>
        public void Recenter()
        {
            referenceForward = Forward;
            hasReference = true;
        }

        /// <summary>Forget history (after reconnect / source switch); the next sample recenters if no reference exists.</summary>
        public void ResetFilter(bool clearReference = false)
        {
            hasLast = false;
            hasSmoothed = false;
            if (clearReference) hasReference = false;
        }

        /// <summary>
        /// Aim direction in world space for a target view: <paramref name="anchor"/> is the view orientation
        /// (its forward = canvas centre), <paramref name="tanHalfX"/>/<paramref name="tanHalfY"/> the tangents
        /// of its half field of view.
        /// </summary>
        public Vector3 ComputeAimDirection(Quaternion anchor, float tanHalfX, float tanHalfY)
        {
            Vector3 f = Forward;
            Vector3 r = referenceForward;
            float yaw = Mathf.DeltaAngle(Mathf.Atan2(r.x, r.z) * Mathf.Rad2Deg, Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg);
            float pitch = Mathf.Asin(Mathf.Clamp(f.y, -1f, 1f)) * Mathf.Rad2Deg - Mathf.Asin(Mathf.Clamp(r.y, -1f, 1f)) * Mathf.Rad2Deg;
            RelativeYawPitch = new Vector2(yaw, pitch);

            if (deadZoneDegrees > 0f)
            {
                float m = Mathf.Sqrt(yaw * yaw + pitch * pitch);
                float s = m <= deadZoneDegrees ? 0f : (m - deadZoneDegrees) / m;
                yaw *= s;
                pitch *= s;
            }

            float nx = yaw / Mathf.Max(aimRangeX, 0.1f) * sensitivityX * (invertX ? -1f : 1f);
            float ny = pitch / Mathf.Max(aimRangeY, 0.1f) * sensitivityY * (invertY ? -1f : 1f);
            NormalizedAim = new Vector2(nx, ny);

            var local = new Vector3(nx * tanHalfX, ny * tanHalfY, 1f);
            return anchor * local.normalized;
        }
    }
}
