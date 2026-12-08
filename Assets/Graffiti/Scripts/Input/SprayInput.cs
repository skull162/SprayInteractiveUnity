using UnityEngine;

namespace Graffiti
{
    /// <summary>
    /// Device-independent snapshot of a spray can. Mouse, scripted diagnostics and (later) PS Move
    /// tracking all produce this; the painting engine never sees the physical device.
    /// </summary>
    public struct SprayInputState
    {
        /// <summary>The device delivered usable data this frame (tracking OK, pointer inside the view…).</summary>
        public bool valid;
        /// <summary>Input is currently captured by UI; never paint.</summary>
        public bool blockedByUI;
        public bool hasScreenPosition;
        public Vector2 screenPosition;
        /// <summary>Spray direction ray used for surface detection.</summary>
        public Ray aimRay;
        /// <summary>World-space nozzle position (for virtual nozzles, derived from the hit and sprayDistance).</summary>
        public Vector3 nozzlePosition;
        public Quaternion nozzleRotation;
        /// <summary>True when the nozzle pose is virtual (mouse): the nozzle sits sprayDistance in front of the hit.</summary>
        public bool virtualNozzle;
        public bool trigger;
        [Range(0f, 1f)] public float pressure;
        /// <summary>Virtual nozzle-to-surface distance in metres (ignored for tracked devices).</summary>
        public float sprayDistance;
        /// <summary>Device-specific brush size gesture this frame (mouse wheel), in steps.</summary>
        public float brushSizeDelta;

        public static SprayInputState Invalid => new SprayInputState { valid = false, nozzleRotation = Quaternion.identity };
    }

    /// <summary>Source of spray input. Implement this for new devices (PS Move, tracked cans, network…).</summary>
    public interface ISprayInputProvider
    {
        string ProviderName { get; }
        bool IsAvailable { get; }
        SprayInputState ReadState(Camera camera, SprayNozzleSettings nozzle);
    }

    /// <summary>Optional: providers that can demand a fresh trigger press (after input switches / reconnects).</summary>
    public interface IFreshActivation
    {
        void RequireFreshActivation();
    }

    /// <summary>Optional: providers whose virtual spray distance can be set from UI / presets.</summary>
    public interface IVirtualDistanceProvider
    {
        float VirtualDistance { get; set; }
    }
}
