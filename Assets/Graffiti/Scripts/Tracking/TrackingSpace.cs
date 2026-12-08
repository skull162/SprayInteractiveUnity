using UnityEngine;
using Graffiti.PSMove;

namespace Graffiti.Tracking
{
    public enum TrackingAxisConvention
    {
        /// <summary>
        /// PSMoveService world space: right-handed, +X right, +Y up, +Z towards the user.
        /// Converted with the mirror S = diag(1, 1, -1) (same convention as the V0.2 orientation path).
        /// </summary>
        PSMoveServiceRightHanded,
        /// <summary>Source already uses Unity's left-handed axes (no mirror). For other trackers / recordings.</summary>
        UnityLeftHanded
    }

    /// <summary>
    /// Converts tracker-space poses into Unity world space with ONE rigid transform:
    ///
    ///   local  = S * (sourcePosition * unitScale)            (S = axis mirror, unitScale = metres per source unit)
    ///   qLocal = S q S  (quaternion: x,y negated, z kept)     (same S, so rotation and position axes agree)
    ///   world  = this.transform (origin position + rotation, scale must be 1) applied to local
    ///
    /// The GameObject's transform IS the tracking origin (the PSMoveService calibration mat). Its pose can be
    /// set in the Inspector, from the Tracking panel or from the persisted configuration. Full physical screen
    /// registration is V0.4; V0.3 uses this manual origin.
    /// </summary>
    [DisallowMultipleComponent]
    public class TrackingSpace : MonoBehaviour
    {
        [Tooltip("Metres per source unit. PSMoveServiceEx CAPI positions are centimetres (header: MulticamPositionCm, " +
                 "LinearVelocityCmPerSec, PSM_CENTIMETERS_TO_METERS) -> 0.01.")]
        public float unitScale = 0.01f;
        public TrackingAxisConvention axisConvention = TrackingAxisConvention.PSMoveServiceRightHanded;
        [Tooltip("Controller-local rotation applied after conversion (degrees), e.g. if the reported orientation " +
                 "reference differs from the physical controller model.")]
        public Vector3 controllerModelOffsetEuler = Vector3.zero;

        public Vector3 OriginPosition
        {
            get => transform.position;
            set => transform.position = value;
        }

        public Vector3 OriginEuler
        {
            get => transform.eulerAngles;
            set => transform.eulerAngles = value;
        }

        /// <summary>True when the transform is rigid (unit scale); a scaled origin would distort distances.</summary>
        public bool IsRigid
        {
            get
            {
                Vector3 s = transform.lossyScale;
                return Mathf.Abs(s.x - 1f) < 1e-3f && Mathf.Abs(s.y - 1f) < 1e-3f && Mathf.Abs(s.z - 1f) < 1e-3f;
            }
        }

        // -------------------------------------------------------------------------------------------------
        // Source -> tracking-local (Unity axes, metres)
        // -------------------------------------------------------------------------------------------------

        public static Vector3 SourceToLocalPosition(float x, float y, float z, float unitScale, TrackingAxisConvention convention)
        {
            return convention == TrackingAxisConvention.PSMoveServiceRightHanded
                ? new Vector3(x, y, -z) * unitScale
                : new Vector3(x, y, z) * unitScale;
        }

        public static Quaternion SourceToLocalRotation(float w, float x, float y, float z, TrackingAxisConvention convention)
        {
            return convention == TrackingAxisConvention.PSMoveServiceRightHanded
                ? PSMoveOrientationProcessor.SourceToUnity(w, x, y, z)
                : new Quaternion(x, y, z, w);
        }

        public Vector3 SourceToLocalPosition(float x, float y, float z) => SourceToLocalPosition(x, y, z, unitScale, axisConvention);

        public Quaternion SourceToLocalRotation(Quaternion normalizedUnity)
        {
            return controllerModelOffsetEuler == Vector3.zero ? normalizedUnity : normalizedUnity * Quaternion.Euler(controllerModelOffsetEuler);
        }

        /// <summary>Source velocity (units/s) to tracking-local metres/s.</summary>
        public Vector3 SourceToLocalVector(float x, float y, float z) => SourceToLocalPosition(x, y, z, unitScale, axisConvention);

        // -------------------------------------------------------------------------------------------------
        // Tracking-local <-> world (rigid)
        // -------------------------------------------------------------------------------------------------

        public Vector3 LocalToWorldPoint(Vector3 local) => transform.position + transform.rotation * local;
        public Quaternion LocalToWorldRotation(Quaternion local) => transform.rotation * local;
        public Vector3 WorldToLocalPoint(Vector3 world) => Quaternion.Inverse(transform.rotation) * (world - transform.position);
        public Quaternion WorldToLocalRotation(Quaternion world) => Quaternion.Inverse(transform.rotation) * world;

        void OnValidate()
        {
            unitScale = Mathf.Clamp(unitScale, 1e-5f, 1000f);
        }
    }
}
