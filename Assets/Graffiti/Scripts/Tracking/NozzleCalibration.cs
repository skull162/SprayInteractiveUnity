using System;
using UnityEngine;

namespace Graffiti.Tracking
{
    public enum LocalAxis
    {
        PosZ,
        NegZ,
        PosY,
        NegY,
        PosX,
        NegX
    }

    /// <summary>
    /// Where the physical spray nozzle sits relative to the tracked controller (the bulb centre). In Unity
    /// controller-local axes: +Z = bulb / pointing direction, +Y = button face. Designed for a future spray-can
    /// enclosure around the PS Move:
    ///
    ///   NozzleWorldPosition  = ControllerWorldPosition + ControllerWorldRotation * localOffset
    ///   NozzleWorldRotation  = ControllerWorldRotation * Quaternion.Euler(localEuler)
    ///   NozzleWorldDirection = NozzleWorldRotation * forwardAxis
    /// </summary>
    [Serializable]
    public class NozzleCalibration
    {
        [Tooltip("Nozzle position in controller-local metres. Default: 2.5 cm in front of the bulb centre (bulb surface).")]
        public Vector3 localOffset = new Vector3(0f, 0f, 0.025f);
        [Tooltip("Nozzle rotation relative to the controller (degrees).")]
        public Vector3 localEuler = Vector3.zero;
        public LocalAxis forwardAxis = LocalAxis.PosZ;

        public static Vector3 AxisVector(LocalAxis a)
        {
            switch (a)
            {
                case LocalAxis.NegZ: return Vector3.back;
                case LocalAxis.PosY: return Vector3.up;
                case LocalAxis.NegY: return Vector3.down;
                case LocalAxis.PosX: return Vector3.right;
                case LocalAxis.NegX: return Vector3.left;
                default: return Vector3.forward;
            }
        }

        public Quaternion LocalRotation => Quaternion.Euler(localEuler);

        public void Compute(Vector3 controllerPos, Quaternion controllerRot, out Vector3 nozzlePos, out Quaternion nozzleRot, out Vector3 nozzleDir)
        {
            nozzlePos = controllerPos + controllerRot * localOffset;
            nozzleRot = controllerRot * LocalRotation;
            nozzleDir = (nozzleRot * AxisVector(forwardAxis)).normalized;
        }

        public void Validate()
        {
            localOffset = Vector3.ClampMagnitude(localOffset, 0.5f);
        }
    }
}
