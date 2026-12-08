using System.Diagnostics;
using UnityEngine;

namespace Graffiti.PSMove
{
    /// <summary>
    /// Deterministic software stand-in for a PS Move (tests, demos, development without hardware).
    /// Every sample it produces is flagged <see cref="PSMoveControllerState.simulated"/> and the
    /// diagnostics UI labels it SIMULATED. Poses are given in Unity terms and encoded into the
    /// PSMoveService source convention, so the real conversion code path is exercised.
    /// </summary>
    public sealed class SimulatedPSMoveBackend : IPSMoveBackend
    {
        readonly PSMoveLinkInfo info = new PSMoveLinkInfo
        {
            serviceAddress = "simulated",
            servicePort = "-",
            serviceVersion = "SIMULATED",
            clientVersion = "SIMULATED",
            controllerModel = "Simulated PS Move",
            controllerSerial = "00:00:00:00:00:00"
        };

        PSMoveControllerState sample;
        System.Func<float, Pose> posePath;
        System.Func<float, float> triggerPath;
        float posePathDuration;
        long posePathStart;
        float sourceUnitsPerMetre = 100f;
        System.Func<float, Vector4> path;
        float pathDuration;
        long pathStart;
        PSMoveButtons pending;
        bool started;
        int infoVersion = 1;

        public string Name => "Simulated PS Move";
        public bool IsSimulated => true;
        public bool Connected { get; set; } = true;
        /// <summary>When true the sequence number stops advancing (simulates a frozen stream).</summary>
        public bool Frozen { get; set; }
        public PSMoveLinkState State => !started ? PSMoveLinkState.Disconnected : Connected ? PSMoveLinkState.Streaming : PSMoveLinkState.Connected;
        public int InfoVersion => infoVersion;

        public void Start()
        {
            started = true;
            info.trackerCount = 0;
            info.trackerListText = "SIMULATED optical tracking (no cameras)";
            info.globalForwardDegrees = 0f;
            sample.positionRequested = true;
            sample.trackingEnabled = true;
            sample.positionValid = true;
            sample.isTracking = true;
            sample.controllerId = 0;
            sample.simulated = true;
            sample.battery = 4;
            sample.connectionType = PSMoveConnectionType.Bluetooth;
            SetPose(Quaternion.identity);
        }

        public void Stop() => started = false;
        public void Dispose() => Stop();

        public PSMoveLinkInfo GetInfo() => info.Clone();

        /// <summary>Last LED request (the simulator has no bulb; tests and the UI read this).</summary>
        public PSMoveLedRequest Led { get; private set; }

        public void SetLed(PSMoveLedRequest request) => Led = request;

        /// <summary>Unity-frame controller orientation (controller points along +Z, top along +Y).</summary>
        public void SetPose(Quaternion unityOrientation)
        {
            var src = PSMoveOrientationProcessor.UnityToSource(unityOrientation);
            sample.rawW = src.w;
            sample.rawX = src.x;
            sample.rawY = src.y;
            sample.rawZ = src.z;
            sample.orientationValid = true;
            Advance();
        }

        /// <summary>Yaw (right +), pitch (up +), roll in degrees relative to pointing along +Z.</summary>
        public void SetPose(float yawDeg, float pitchDeg, float rollDeg = 0f)
        {
            SetPose(Quaternion.Euler(-pitchDeg, yawDeg, -rollDeg));
        }

        /// <summary>
        /// Plays a recorded / scripted gesture: <paramref name="gesture"/>(t) returns (yaw, pitch, roll, trigger 0..1)
        /// for t in seconds; it is sampled every time the stream is read, like a real 60+ Hz controller.
        /// </summary>
        public void PlayPath(System.Func<float, Vector4> gesture, float duration)
        {
            path = gesture;
            pathDuration = duration;
            pathStart = Stopwatch.GetTimestamp();
        }

        public bool IsPlayingPath => path != null;

        // ---------------------------------------------------------------------------------------------
        // 6DoF simulation. Poses are given in TRACKING-SPACE Unity coordinates (metres, left-handed) and are
        // encoded back into the PSMoveService source convention (right-handed, centimetres), so the real
        // TrackingSpace conversion is exercised end to end.
        // ---------------------------------------------------------------------------------------------

        /// <summary>Source units per metre used when encoding simulated positions (CAPI: centimetres = 100).</summary>
        public float SourceUnitsPerMetre
        {
            get => sourceUnitsPerMetre;
            set => sourceUnitsPerMetre = Mathf.Max(1e-3f, value);
        }

        /// <summary>Sets a full 6DoF pose in tracking-space Unity coordinates (metres).</summary>
        public void SetTrackedPose(Vector3 trackingLocalPosition, Quaternion trackingLocalRotation, bool positionValid = true)
        {
            var src = PSMoveOrientationProcessor.UnityToSource(trackingLocalRotation);
            sample.rawW = src.w;
            sample.rawX = src.x;
            sample.rawY = src.y;
            sample.rawZ = src.z;
            sample.orientationValid = true;
            sample.posX = trackingLocalPosition.x * sourceUnitsPerMetre;
            sample.posY = trackingLocalPosition.y * sourceUnitsPerMetre;
            sample.posZ = -trackingLocalPosition.z * sourceUnitsPerMetre;   // mirror S = diag(1, 1, -1)
            sample.positionValid = positionValid;
            sample.isTracking = positionValid;
            Advance();
        }

        /// <summary>Simulates optical tracking loss (orientation stays valid, position becomes invalid) or recovery.</summary>
        public void SetOpticalTracking(bool tracked)
        {
            sample.positionValid = tracked;
            sample.isTracking = tracked;
            Advance();
        }

        /// <summary>Marks the next samples' orientation as invalid (or valid again).</summary>
        public void SetOrientationValid(bool valid)
        {
            sample.orientationValid = valid;
            Advance();
        }

        /// <summary>
        /// Plays a 6DoF gesture: pose(t) in tracking-space Unity metres, trigger(t) 0..1. Sampled every read,
        /// like a real 60+ Hz stream.
        /// </summary>
        public void PlayPosePath(System.Func<float, Pose> pose, System.Func<float, float> trigger, float duration)
        {
            posePath = pose;
            triggerPath = trigger;
            posePathDuration = duration;
            posePathStart = Stopwatch.GetTimestamp();
        }

        public bool IsPlayingPosePath => posePath != null;

        public void SetRawQuaternion(float w, float x, float y, float z, bool valid = true)
        {
            sample.rawW = w;
            sample.rawX = x;
            sample.rawY = y;
            sample.rawZ = z;
            sample.orientationValid = valid;
            Advance();
        }

        public void SetTrigger(byte value)
        {
            sample.triggerRaw = value;
            if (value > 0) sample.buttons |= PSMoveButtons.Trigger;
            else sample.buttons &= ~PSMoveButtons.Trigger;
            Advance();
        }

        public void SetButtons(PSMoveButtons held)
        {
            pending |= held & ~sample.buttons;
            sample.buttons = held;
            Advance();
        }

        /// <summary>Press-and-release in one call (one button-down event).</summary>
        public void Click(PSMoveButtons button)
        {
            pending |= button;
            Advance();
        }

        void Advance()
        {
            if (Frozen) return;
            sample.sequence++;
            sample.sampleTimestamp = Stopwatch.GetTimestamp();
            sample.sampleRate = 60f;
        }

        public bool TryGetLatest(ref PSMoveControllerState s)
        {
            if (!started || !Connected) return false;
            if (posePath != null)
            {
                float t = (float)((Stopwatch.GetTimestamp() - posePathStart) / (double)Stopwatch.Frequency);
                float tc = Mathf.Min(t, posePathDuration);
                Pose pose = posePath(tc);
                SetTrackedPose(pose.position, pose.rotation, sample.positionValid); // keeps a simulated tracking loss in effect
                if (triggerPath != null)
                {
                    sample.triggerRaw = (byte)Mathf.RoundToInt(Mathf.Clamp01(triggerPath(tc)) * 255f);
                    if (sample.triggerRaw > 0) sample.buttons |= PSMoveButtons.Trigger;
                    else sample.buttons &= ~PSMoveButtons.Trigger;
                }
                if (t >= posePathDuration)
                {
                    posePath = null;
                    triggerPath = null;
                }
            }
            if (path != null)
            {
                float t = (float)((Stopwatch.GetTimestamp() - pathStart) / (double)Stopwatch.Frequency);
                Vector4 g = path(Mathf.Min(t, pathDuration));
                SetPose(g.x, g.y, g.z);
                sample.triggerRaw = (byte)Mathf.RoundToInt(Mathf.Clamp01(g.w) * 255f);
                if (sample.triggerRaw > 0) sample.buttons |= PSMoveButtons.Trigger;
                else sample.buttons &= ~PSMoveButtons.Trigger;
                if (t >= pathDuration) path = null;
            }
            if (!Frozen)
            {
                sample.sequence++;
                sample.sampleTimestamp = Stopwatch.GetTimestamp();
            }
            s = sample;
            s.connected = true;
            s.pressedSinceLastRead = pending;
            pending = PSMoveButtons.None;
            return true;
        }
    }
}
