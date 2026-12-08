using System;
using UnityEngine;

namespace Graffiti.PSMove
{
    /// <summary>Lifecycle of the controller link (service connection + controller stream).</summary>
    public enum PSMoveLinkState
    {
        Disconnected,
        Connecting,
        /// <summary>Connected to PSMoveServiceEx, but no PS Move controller is streaming.</summary>
        Connected,
        Streaming,
        /// <summary>Stream open but no new sample within the stale timeout.</summary>
        DataStale,
        Reconnecting,
        Error
    }

    [Flags]
    public enum PSMoveButtons
    {
        None = 0,
        Triangle = 1 << 0,
        Circle = 1 << 1,
        Cross = 1 << 2,
        Square = 1 << 3,
        Select = 1 << 4,
        Start = 1 << 5,
        PS = 1 << 6,
        Move = 1 << 7,
        Trigger = 1 << 8
    }

    public enum PSMoveConnectionType
    {
        Unknown = -1,
        Bluetooth = 0,
        Usb = 1
    }

    /// <summary>
    /// One controller sample as reported by the backend. Fields the backend cannot measure are
    /// flagged invalid (e.g. <see cref="positionValid"/> is always false in the V0.2 3DoF mode).
    /// Blittable value type: copying it allocates nothing.
    /// </summary>
    public struct PSMoveControllerState
    {
        public int controllerId;
        public bool connected;
        /// <summary>True when the data comes from a simulated / recorded backend, never from hardware.</summary>
        public bool simulated;
        /// <summary>Backend output sequence number (increments per data frame from the service).</summary>
        public int sequence;
        /// <summary>Stopwatch timestamp (ticks) when the current sequence was first seen.</summary>
        public long sampleTimestamp;
        /// <summary>Measured rate of new samples (Hz).</summary>
        public float sampleRate;

        /// <summary>Orientation as reported by the source (PSMoveService frame, components w,x,y,z).</summary>
        public float rawW, rawX, rawY, rawZ;
        public bool orientationValid;
        /// <summary>Optical position is valid: API bIsPositionValid AND PSM_GetControllerPosition succeeded.</summary>
        public bool positionValid;
        /// <summary>API bIsCurrentlyTracking: bulb seen by at least one tracking camera.</summary>
        public bool isTracking;
        /// <summary>API bIsTrackingEnabled: optical tracking is enabled for this controller.</summary>
        public bool trackingEnabled;
        /// <summary>The backend requested the position stream (PSMStreamFlags_includePositionData).</summary>
        public bool positionRequested;

        /// <summary>Position in source units and frame (PSMoveService world space, centimetres per the CAPI header).</summary>
        public float posX, posY, posZ;

        /// <summary>Service physics state (only when requested and the API call succeeds): cm/s and rad/s, source frame.</summary>
        public bool physicsValid;
        public float velX, velY, velZ;
        public float angVelX, angVelY, angVelZ;

        public byte triggerRaw;
        /// <summary>Buttons currently held.</summary>
        public PSMoveButtons buttons;
        /// <summary>Buttons that went down since the previous consumed sample (latched by the backend thread).</summary>
        public PSMoveButtons pressedSinceLastRead;

        /// <summary>PSMBatteryState value (0..5 = 0..100 %, 0xEE charging, 0xEF charged), -1 unknown.</summary>
        public int battery;
        public PSMoveConnectionType connectionType;

        public float TriggerNormalized => triggerRaw / 255f;

        public bool HasOrientation => orientationValid && IsFinite(rawW) && IsFinite(rawX) && IsFinite(rawY) && IsFinite(rawZ) &&
                                      rawW * rawW + rawX * rawX + rawY * rawY + rawZ * rawZ > 1e-6f;

        static bool IsFinite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);

        public string BatteryText
        {
            get
            {
                if (battery < 0) return "n/a";
                if (battery == 0xEE) return "charging";
                if (battery == 0xEF) return "charged";
                if (battery >= 0 && battery <= 5) return (battery * 20) + " %";
                return "unknown (" + battery + ")";
            }
        }
    }

    /// <summary>Static information about the link, changes rarely (strings are allocated only on change).</summary>
    public sealed class PSMoveLinkInfo
    {
        public string serviceAddress = "";
        public string servicePort = "";
        public string serviceVersion = "";
        public string clientVersion = "";
        public string controllerModel = "";
        public string controllerSerial = "";
        public string lastError = "";
        public int availableControllers;
        public string controllerListText = "";
        /// <summary>Optical trackers reported by PSM_GetTrackerList (-1 = not queried / query failed).</summary>
        public int trackerCount = -1;
        public string trackerListText = "";
        public float globalForwardDegrees = float.NaN;
        /// <summary>Per-tracker info from the API (pose in source cm), for frustum display.</summary>
        public PSMoveTrackerInfo[] trackers = new PSMoveTrackerInfo[0];

        public PSMoveLinkInfo Clone() => (PSMoveLinkInfo)MemberwiseClone();
    }

    public enum PSMoveLedKind
    {
        /// <summary>No override: the service controls the bulb (its tracking colour).</summary>
        ServiceDefault,
        /// <summary>Exact RGB (PSM_SetControllerLEDOverrideColor). Suspends optical tracking while set.</summary>
        ExactColor,
        /// <summary>Nearest camera-trackable colour (PSM_SetControllerLEDTrackingColor). Keeps optical tracking.</summary>
        TrackingColor
    }

    /// <summary>PSMTrackingColorType values 0..5 (CAPI header).</summary>
    public enum PSMoveTrackingColor
    {
        Magenta = 0,
        Cyan = 1,
        Yellow = 2,
        Red = 3,
        Green = 4,
        Blue = 5
    }

    /// <summary>What the bulb should show. Value type; compared by value to avoid redundant device commands.</summary>
    public struct PSMoveLedRequest : System.IEquatable<PSMoveLedRequest>
    {
        public PSMoveLedKind kind;
        public byte r, g, b;
        public PSMoveTrackingColor trackingColor;

        public bool Equals(PSMoveLedRequest o) => kind == o.kind && r == o.r && g == o.g && b == o.b && trackingColor == o.trackingColor;
        public override bool Equals(object obj) => obj is PSMoveLedRequest o && Equals(o);
        public override int GetHashCode() => ((int)kind << 26) ^ (r << 16) ^ (g << 8) ^ b ^ ((int)trackingColor << 24);

        public override string ToString()
        {
            switch (kind)
            {
                case PSMoveLedKind.ExactColor: return $"exact RGB ({r}, {g}, {b})";
                case PSMoveLedKind.TrackingColor: return "tracking colour " + trackingColor;
                default: return "service default";
            }
        }
    }

    /// <summary>Static tracker properties exactly as reported by the API (no fabricated FOV / pose).</summary>
    [System.Serializable]
    public struct PSMoveTrackerInfo
    {
        public int id;
        public int type;
        public float hfovDegrees;
        public float vfovDegrees;
        public float zNearCm;
        public float zFarCm;
        public Vector3 sourcePositionCm;
        public float qw, qx, qy, qz;
    }

    /// <summary>
    /// A source of PS Move controller samples. Implementations must never block the caller:
    /// network / device work happens on their own thread.
    /// </summary>
    public interface IPSMoveBackend : IDisposable
    {
        string Name { get; }
        bool IsSimulated { get; }
        void Start();
        void Stop();
        /// <summary>Copies the latest sample. Returns false when no sample was ever received.</summary>
        bool TryGetLatest(ref PSMoveControllerState state);
        PSMoveLinkState State { get; }
        /// <summary>Copy of the static link info; only allocates when the info changed (version counter).</summary>
        int InfoVersion { get; }
        PSMoveLinkInfo GetInfo();
        /// <summary>Requests a bulb colour. Applied asynchronously by the backend thread; never blocks the caller.</summary>
        void SetLed(PSMoveLedRequest request);
    }
}
