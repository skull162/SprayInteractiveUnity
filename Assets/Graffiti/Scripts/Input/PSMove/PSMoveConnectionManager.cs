using System.Diagnostics;
using UnityEngine;

namespace Graffiti.PSMove
{
    public enum PSMoveBackendType
    {
        /// <summary>Real hardware through PSMoveServiceEx (PSMoveClient_CAPI).</summary>
        PSMoveService,
        /// <summary>Deterministic software controller (tests / no hardware). Always labelled SIMULATED.</summary>
        Simulated
    }

    /// <summary>
    /// Owns the PS Move backend for the scene: starts it, publishes one snapshot per frame, derives
    /// freshness (stale detection from sample timestamps) and releases everything on disable/quit.
    /// Independent of painting, rendering and UI.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public class PSMoveConnectionManager : MonoBehaviour
    {
        [Header("Backend")]
        public PSMoveBackendType backend = PSMoveBackendType.PSMoveService;
        public string host = "127.0.0.1";
        public int port = 9512;
        [Tooltip("-1 = first PS Move reported by the service.")]
        public int controllerId = -1;
        [Range(250, 5000)] public int connectTimeoutMs = 1500;
        [Range(1, 20)] public int pollIntervalMs = 2;
        [Tooltip("Request optical position (6DoF, needs calibrated tracking cameras). Off in V0.2 scenes.")]
        public bool requestPosition;
        [Tooltip("Request the service's IMU physics state (velocities).")]
        public bool requestPhysics;

        [Header("Recovery")]
        [Tooltip("Samples older than this are stale: spraying stops.")]
        [Range(50, 2000)] public int staleTimeoutMs = 250;
        [Range(0.1f, 5f)] public float retryMinSeconds = 0.5f;
        [Range(1f, 30f)] public float retryMaxSeconds = 5f;
        public bool logTransitions = true;
        [Tooltip("Log every button press the service reports (diagnostics for button mapping).")]
        public bool logButtonPresses = true;

        IPSMoveBackend active;
        PSMoveControllerState snapshot;
        bool hasSnapshot;
        int infoVersionSeen = -1;
        PSMoveLinkInfo info = new PSMoveLinkInfo();
        PSMoveLinkState lastLoggedState = (PSMoveLinkState)(-1);
        int connectionEpoch;
        bool wasStreaming;

        public IPSMoveBackend Backend => active;
        public SimulatedPSMoveBackend Simulator => active as SimulatedPSMoveBackend;
        public bool IsSimulated => active != null && active.IsSimulated;
        public PSMoveLinkState State { get; private set; } = PSMoveLinkState.Disconnected;
        public PSMoveLinkInfo Info => info;
        /// <summary>Latest snapshot (valid when <see cref="HasSnapshot"/>).</summary>
        public ref readonly PSMoveControllerState Snapshot => ref snapshot;
        public bool HasSnapshot => hasSnapshot;
        public float SampleAgeMs { get; private set; } = float.PositiveInfinity;
        /// <summary>True when streaming with a fresh sample and a valid orientation.</summary>
        public bool IsUsable => State == PSMoveLinkState.Streaming && hasSnapshot && snapshot.HasOrientation;
        /// <summary>Increments every time the stream (re)starts; consumers use it to require a fresh trigger press.</summary>
        public int ConnectionEpoch => connectionEpoch;

        void OnEnable()
        {
            StartBackend();
        }

        void OnDisable()
        {
            StopBackend();
        }

        void OnApplicationQuit()
        {
            StopBackend();
        }

        public void StartBackend()
        {
            StopBackend();
            if (backend == PSMoveBackendType.Simulated)
            {
                active = new SimulatedPSMoveBackend();
            }
            else
            {
                active = new PSMoveServiceClient(new PSMoveServiceClient.Settings
                {
                    host = host,
                    port = port,
                    controllerId = controllerId,
                    connectTimeoutMs = connectTimeoutMs,
                    retryMinSeconds = retryMinSeconds,
                    retryMaxSeconds = retryMaxSeconds,
                    pollIntervalMs = pollIntervalMs,
                    requestPosition = requestPosition,
                    requestPhysics = requestPhysics
                });
            }
            active.Start();
            if (ledRequested) active.SetLed(ledRequest);
            infoVersionSeen = -1;
        }

        int pressedConsumedFrame = -1;

        /// <summary>
        /// Button presses of this frame, handed out ONCE per frame. Several handlers read the same snapshot; without
        /// this, a press that switches the active handler (e.g. SELECT changing mode) would be acted on twice.
        /// </summary>
        public PSMoveButtons ConsumePressed()
        {
            if (!hasSnapshot || pressedConsumedFrame == Time.frameCount) return PSMoveButtons.None;
            pressedConsumedFrame = Time.frameCount;
            return snapshot.pressedSinceLastRead;
        }

        PSMoveLedRequest ledRequest;
        bool ledRequested;

        /// <summary>Last bulb colour requested from the backend.</summary>
        public PSMoveLedRequest LedRequest => ledRequest;

        /// <summary>Requests a bulb colour (forwarded only when it changes; re-sent after a backend restart).</summary>
        public void SetLed(PSMoveLedRequest request)
        {
            if (ledRequested && ledRequest.Equals(request)) return;
            ledRequest = request;
            ledRequested = true;
            active?.SetLed(request);
        }

        public void StopBackend()
        {
            if (active == null) return;
            active.Dispose();
            active = null;
            hasSnapshot = false;
            State = PSMoveLinkState.Disconnected;
            wasStreaming = false;
        }

        /// <summary>Switch between hardware and simulated backends at runtime.</summary>
        public void SetBackend(PSMoveBackendType type)
        {
            backend = type;
            if (isActiveAndEnabled) StartBackend();
        }

        void Update()
        {
            if (active == null)
            {
                State = PSMoveLinkState.Disconnected;
                return;
            }

            hasSnapshot = active.TryGetLatest(ref snapshot);
            if (logButtonPresses && hasSnapshot && snapshot.pressedSinceLastRead != PSMoveButtons.None)
                UnityEngine.Debug.Log($"[PSMove] button pressed: {snapshot.pressedSinceLastRead} (held: {snapshot.buttons})");
            var s = active.State;
            if (hasSnapshot && snapshot.sampleTimestamp != 0)
                SampleAgeMs = (float)((Stopwatch.GetTimestamp() - snapshot.sampleTimestamp) * 1000.0 / Stopwatch.Frequency);
            else
                SampleAgeMs = float.PositiveInfinity;

            if (s == PSMoveLinkState.Streaming && (!hasSnapshot || SampleAgeMs > staleTimeoutMs))
                s = PSMoveLinkState.DataStale;
            State = s;

            bool streaming = s == PSMoveLinkState.Streaming;
            if (streaming && !wasStreaming) connectionEpoch++;
            wasStreaming = streaming;

            if (active.InfoVersion != infoVersionSeen)
            {
                infoVersionSeen = active.InfoVersion;
                info = active.GetInfo();
            }

            if (logTransitions && s != lastLoggedState)
            {
                string extra = s == PSMoveLinkState.Streaming
                    ? $" (controller #{snapshot.controllerId} {info.controllerSerial}, {snapshot.connectionType}, service {info.serviceVersion})"
                    : string.IsNullOrEmpty(info.lastError) ? "" : " - " + info.lastError;
                if (!(lastLoggedState == PSMoveLinkState.Reconnecting && s == PSMoveLinkState.Reconnecting))
                    UnityEngine.Debug.Log($"[PSMove] {s}{extra}");
                lastLoggedState = s;
            }
        }
    }
}
