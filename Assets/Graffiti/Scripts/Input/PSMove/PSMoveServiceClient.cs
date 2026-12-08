using System;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace Graffiti.PSMove
{
    /// <summary>
    /// PSMoveServiceEx backend using the official PSMoveClient_CAPI on a dedicated worker thread.
    ///
    /// Lifecycle: Connecting -> Connected (service up, looking for a PS Move) -> Streaming,
    /// falling back to Reconnecting with exponential backoff when the service or controller goes away.
    /// All CAPI calls (blocking connect, list, stream start/stop, update) run on the worker thread;
    /// the Unity thread only copies the latest sample under a short lock.
    /// </summary>
    public sealed class PSMoveServiceClient : IPSMoveBackend
    {
        public struct Settings
        {
            public string host;
            public int port;
            /// <summary>Preferred controller id, -1 = first PS Move reported by the service.</summary>
            public int controllerId;
            public int connectTimeoutMs;
            public float retryMinSeconds;
            public float retryMaxSeconds;
            /// <summary>Worker poll interval in milliseconds.</summary>
            public int pollIntervalMs;
            /// <summary>Request optical position (PSMStreamFlags_includePositionData). V0.2 leaves this off.</summary>
            public bool requestPosition;
            /// <summary>Request IMU physics data (velocities).</summary>
            public bool requestPhysics;
        }

        // Every running client, so all worker threads can be stopped before a domain reload / quit.
        static readonly System.Collections.Generic.List<PSMoveServiceClient> live = new System.Collections.Generic.List<PSMoveServiceClient>();

        public static void StopAll()
        {
            PSMoveServiceClient[] copy;
            lock (live) copy = live.ToArray();
            foreach (var c in copy) c.Stop();
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        static void HookReload()
        {
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += StopAll;
            UnityEditor.EditorApplication.quitting += StopAll;
        }
#endif

        readonly Settings settings;
        readonly object gate = new object();
        readonly PSMoveLinkInfo info = new PSMoveLinkInfo();
        Thread worker;
        volatile bool running;
        readonly ManualResetEvent wake = new ManualResetEvent(false);

        // Shared (guarded by gate)
        PSMoveControllerState latest;
        bool hasSample;
        PSMoveButtons pendingPressed;
        PSMoveLedRequest desiredLed;
        int desiredLedVersion;
        int infoVersion;
        volatile PSMoveLinkState state = PSMoveLinkState.Disconnected;

        public string Name => "PSMoveServiceEx (CAPI)";
        public bool IsSimulated => false;
        public PSMoveLinkState State => state;
        public int InfoVersion { get { lock (gate) return infoVersion; } }

        public PSMoveServiceClient(Settings settings)
        {
            this.settings = settings;
            info.serviceAddress = settings.host;
            info.servicePort = settings.port.ToString();
        }

        public void Start()
        {
            if (running) return;
            running = true;
            wake.Reset();
            worker = new Thread(Run) { IsBackground = true, Name = "Graffiti PSMove CAPI" };
            lock (live) live.Add(this);
            worker.Start();
        }

        public void Stop()
        {
            if (!running && worker == null) return;
            running = false;
            wake.Set();
            if (worker != null && !worker.Join(settings.connectTimeoutMs + 3000))
                UnityEngine.Debug.LogWarning("[PSMove] Worker thread did not stop in time.");
            worker = null;
            lock (live) live.Remove(this);
            state = PSMoveLinkState.Disconnected;
        }

        public void Dispose() => Stop();

        public bool TryGetLatest(ref PSMoveControllerState s)
        {
            lock (gate)
            {
                if (!hasSample) return false;
                s = latest;
                s.pressedSinceLastRead = pendingPressed;
                pendingPressed = PSMoveButtons.None;
                return true;
            }
        }

        public void SetLed(PSMoveLedRequest request)
        {
            lock (gate)
            {
                if (desiredLed.Equals(request)) return;
                desiredLed = request;
                desiredLedVersion++;
            }
        }

        public PSMoveLinkInfo GetInfo()
        {
            lock (gate) return info.Clone();
        }

        void SetInfo(Action<PSMoveLinkInfo> change)
        {
            lock (gate)
            {
                change(info);
                infoVersion++;
            }
        }

        void SetError(string message)
        {
            SetInfo(i => i.lastError = DateTime.Now.ToString("HH:mm:ss") + "  " + message);
        }

        /// <summary>Sleeps for the given time unless Stop() is requested.</summary>
        bool Wait(float seconds)
        {
            if (!running) return false;
            wake.WaitOne(TimeSpan.FromSeconds(seconds));
            return running;
        }

        // ---------------------------------------------------------------------------------------------
        // Worker thread
        // ---------------------------------------------------------------------------------------------

        void Run()
        {
            float backoff = settings.retryMinSeconds;
            bool firstAttempt = true;
            try
            {
                SetInfo(i => i.clientVersion = SafeClientVersion());
            }
            catch (Exception e)
            {
                state = PSMoveLinkState.Error;
                SetError("PSMoveClient_CAPI could not be loaded: " + e.Message);
                return;
            }

            while (running)
            {
                state = firstAttempt ? PSMoveLinkState.Connecting : PSMoveLinkState.Reconnecting;
                firstAttempt = false;
                int r;
                try
                {
                    r = PSMoveNative.PSM_Initialize(settings.host, settings.port.ToString(), settings.connectTimeoutMs);
                }
                catch (Exception e)
                {
                    state = PSMoveLinkState.Error;
                    SetError("PSM_Initialize threw: " + e.Message);
                    return;
                }

                if (r != PSMoveNative.Result_Success || !PSMoveNative.PSM_GetIsConnected())
                {
                    SafeShutdown();
                    state = PSMoveLinkState.Reconnecting;
                    SetError($"PSMoveServiceEx not reachable at {settings.host}:{settings.port} ({PSMoveNative.ResultName(r)}). Retrying in {backoff:F1} s.");
                    if (!Wait(backoff)) break;
                    backoff = Math.Min(backoff * 2f, settings.retryMaxSeconds);
                    continue;
                }

                backoff = settings.retryMinSeconds;
                state = PSMoveLinkState.Connected;
                ReadServiceVersion();
                ReadTrackers();
                RunConnected();
                SafeShutdown();
                lock (gate) hasSample = false;
                if (running) state = PSMoveLinkState.Reconnecting;
            }
            state = PSMoveLinkState.Disconnected;
        }

        /// <summary>Connected to the service: find a PS Move, stream it, return when the service is lost.</summary>
        void RunConnected()
        {
            while (running)
            {
                int id = FindController(out string listText, out int count);
                SetInfo(i =>
                {
                    i.availableControllers = count;
                    i.controllerListText = listText;
                });
                if (id < 0)
                {
                    state = PSMoveLinkState.Connected;
                    if (id == -2) return; // service lost while listing
                    if (!Wait(1f)) return;
                    if (PSMoveNative.PSM_Update() != PSMoveNative.Result_Success || !PSMoveNative.PSM_GetIsConnected())
                    {
                        SetError("Lost connection to PSMoveServiceEx.");
                        return;
                    }
                    continue;
                }

                if (!StreamController(id)) return; // false = service lost
                // true = controller disconnected; look for it again
            }
        }

        /// <summary>Returns a PS Move controller id, -1 if none, -2 if the service connection failed.</summary>
        unsafe int FindController(out string listText, out int count)
        {
            var list = new PSMoveNative.PSMControllerList();
            int r = PSMoveNative.PSM_GetControllerList(ref list, settings.connectTimeoutMs);
            listText = "";
            count = 0;
            if (r != PSMoveNative.Result_Success)
            {
                SetError("PSM_GetControllerList failed: " + PSMoveNative.ResultName(r));
                return PSMoveNative.PSM_GetIsConnected() ? -1 : -2;
            }

            count = Math.Max(0, Math.Min(list.count, PSMoveNative.MaxControllerCount));
            var sb = new StringBuilder();
            int chosen = -1;
            for (int i = 0; i < count; i++)
            {
                int cid = list.controller_id[i];
                int type = list.controller_type[i];
                string serial = PSMoveNative.ReadAnsi(list.controller_serial + i * PSMoveNative.ControllerSerialLength, PSMoveNative.ControllerSerialLength);
                if (sb.Length > 0) sb.Append(", ");
                sb.Append('#').Append(cid).Append(' ').Append(TypeName(type));
                if (serial.Length > 0) sb.Append(" [").Append(serial).Append(']');
                if (type != PSMoveNative.ControllerType_Move) continue;
                if (settings.controllerId >= 0 ? cid == settings.controllerId : chosen < 0) chosen = cid;
            }
            listText = sb.Length > 0 ? sb.ToString() : "none";
            if (chosen < 0)
                SetError(count == 0
                    ? "Service running, but it reports no controllers. Turn on / pair the PS Move."
                    : $"No PS Move{(settings.controllerId >= 0 ? " with id " + settings.controllerId : "")} in controller list: {listText}");
            return chosen;
        }

        static string TypeName(int type)
        {
            switch (type)
            {
                case PSMoveNative.ControllerType_Move: return "PSMove";
                case PSMoveNative.ControllerType_Navi: return "PSNavi";
                case PSMoveNative.ControllerType_DualShock4: return "DualShock4";
                case PSMoveNative.ControllerType_Virtual: return "Virtual";
                default: return "Type" + type;
            }
        }

        /// <summary>Streams one controller. Returns true when the controller went away, false when the service did.</summary>
        unsafe bool StreamController(int id)
        {
            int r = PSMoveNative.PSM_AllocateControllerListener(id);
            if (r != PSMoveNative.Result_Success)
            {
                SetError($"PSM_AllocateControllerListener({id}) failed: {PSMoveNative.ResultName(r)}");
                Wait(1f);
                return PSMoveNative.PSM_GetIsConnected();
            }
            uint flags = PSMoveNative.StreamFlags_Default;
            if (settings.requestPosition) flags |= PSMoveNative.StreamFlags_IncludePositionData;
            if (settings.requestPhysics) flags |= PSMoveNative.StreamFlags_IncludePhysicsData;
            r = PSMoveNative.PSM_StartControllerDataStream(id, flags, settings.connectTimeoutMs);
            if (r != PSMoveNative.Result_Success)
            {
                SetError($"PSM_StartControllerDataStream({id}) failed: {PSMoveNative.ResultName(r)}");
                PSMoveNative.PSM_FreeControllerListener(id);
                Wait(1f);
                return PSMoveNative.PSM_GetIsConnected();
            }

            var ex = new PSMoveNative.PSMControllerEx();
            var move = new PSMoveNative.PSMPSMoveEx();
            var q = new PSMoveNative.PSMQuatf();
            var pos = new PSMoveNative.PSMVector3f();
            var physics = new PSMoveNative.PSMPhysicsData();
            int lastSeq = int.MinValue;
            int appliedLedVersion = -1;              // apply the current LED request as soon as the stream runs
            bool overrideActive = false;
            int originalTrackingColor = -1;
            int currentTrackingColor = -1;
            long lastSampleTicks = 0;
            float rate = 0f;
            bool infoPublished = false;
            PSMoveButtons prevButtons = PSMoveButtons.None;
            bool serviceLost = false;
            bool controllerLost = false;
            long rateWindowStart = Stopwatch.GetTimestamp();
            int rateWindowSamples = 0;

            state = PSMoveLinkState.Streaming;

            while (running)
            {
                if (PSMoveNative.PSM_Update() != PSMoveNative.Result_Success || !PSMoveNative.PSM_GetIsConnected())
                {
                    serviceLost = true;
                    SetError("Lost connection to PSMoveServiceEx (service stopped?).");
                    break;
                }

                if (PSMoveNative.PSM_GetControllerEx(id, ref ex) != PSMoveNative.Result_Success || ex.IsConnected == 0 ||
                    ex.ControllerType != PSMoveNative.ControllerType_Move)
                {
                    controllerLost = true;
                    SetError($"PS Move #{id} disconnected (turned off or out of Bluetooth range).");
                    break;
                }

                bool stateOk = PSMoveNative.PSM_GetControllerPSMoveStateEx(id, ref move) == PSMoveNative.Result_Success;
                bool quatOk = PSMoveNative.PSM_GetControllerOrientation(id, ref q) == PSMoveNative.Result_Success;
                // "returns PSMResult_Success if controller has a valid position" (CAPI header); the state flag must agree.
                bool posOk = settings.requestPosition && PSMoveNative.PSM_GetControllerPosition(id, ref pos) == PSMoveNative.Result_Success;
                bool physOk = settings.requestPhysics && PSMoveNative.PSM_GetControllerPhysicsData(id, ref physics) == PSMoveNative.Result_Success;

                long now = Stopwatch.GetTimestamp();
                if (ex.OutputSequenceNum != lastSeq)
                {
                    lastSeq = ex.OutputSequenceNum;
                    lastSampleTicks = now;
                    rateWindowSamples++;
                }
                double windowSeconds = (now - rateWindowStart) / (double)Stopwatch.Frequency;
                if (windowSeconds >= 0.5)
                {
                    rate = (float)(rateWindowSamples / windowSeconds);
                    rateWindowSamples = 0;
                    rateWindowStart = now;
                }

                if (stateOk && !infoPublished)
                {
                    string serial = PSMoveNative.ReadAnsi(move.DeviceSerial, 128);
                    string conn = move.ConnectionType == 0 ? "Bluetooth" : move.ConnectionType == 1 ? "USB" : "?";
                    SetInfo(i =>
                    {
                        i.controllerModel = "PS Move (PSMoveServiceEx type PSMove)";
                        i.controllerSerial = serial;
                        i.lastError = "";
                    });
                    infoPublished = true;
                }

                var buttons = PSMoveButtons.None;
                if (stateOk)
                {
                    if ((move.TriangleButton & 1) != 0) buttons |= PSMoveButtons.Triangle;
                    if ((move.CircleButton & 1) != 0) buttons |= PSMoveButtons.Circle;
                    if ((move.CrossButton & 1) != 0) buttons |= PSMoveButtons.Cross;
                    if ((move.SquareButton & 1) != 0) buttons |= PSMoveButtons.Square;
                    if ((move.SelectButton & 1) != 0) buttons |= PSMoveButtons.Select;
                    if ((move.StartButton & 1) != 0) buttons |= PSMoveButtons.Start;
                    if ((move.PSButton & 1) != 0) buttons |= PSMoveButtons.PS;
                    if ((move.MoveButton & 1) != 0) buttons |= PSMoveButtons.Move;
                    if ((move.TriggerButton & 1) != 0) buttons |= PSMoveButtons.Trigger;
                }
                var pressed = buttons & ~prevButtons;
                prevButtons = buttons;

                if (stateOk && originalTrackingColor < 0)
                {
                    originalTrackingColor = move.TrackingColorType;
                    currentTrackingColor = originalTrackingColor;
                }
                PSMoveLedRequest led;
                int ledVersion;
                lock (gate)
                {
                    led = desiredLed;
                    ledVersion = desiredLedVersion;
                }
                if (ledVersion != appliedLedVersion && originalTrackingColor >= 0)
                {
                    appliedLedVersion = ledVersion;
                    ApplyLed(id, led, ref overrideActive, ref currentTrackingColor, originalTrackingColor);
                }

                lock (gate)
                {
                    latest.controllerId = id;
                    latest.connected = true;
                    latest.simulated = false;
                    latest.sequence = lastSeq;
                    latest.sampleTimestamp = lastSampleTicks;
                    latest.sampleRate = rate;
                    latest.rawW = q.w;
                    latest.rawX = q.x;
                    latest.rawY = q.y;
                    latest.rawZ = q.z;
                    latest.orientationValid = quatOk && stateOk && move.bIsOrientationValid != 0;
                    latest.positionRequested = settings.requestPosition;
                    latest.positionValid = posOk && stateOk && move.bIsPositionValid != 0;
                    latest.posX = pos.x;
                    latest.posY = pos.y;
                    latest.posZ = pos.z;
                    latest.isTracking = stateOk && move.bIsCurrentlyTracking != 0;
                    latest.trackingEnabled = stateOk && move.bIsTrackingEnabled != 0;
                    latest.physicsValid = physOk;
                    latest.velX = physics.LinearVelocityCmPerSec.x;
                    latest.velY = physics.LinearVelocityCmPerSec.y;
                    latest.velZ = physics.LinearVelocityCmPerSec.z;
                    latest.angVelX = physics.AngularVelocityRadPerSec.x;
                    latest.angVelY = physics.AngularVelocityRadPerSec.y;
                    latest.angVelZ = physics.AngularVelocityRadPerSec.z;
                    latest.triggerRaw = stateOk ? move.TriggerValue : (byte)0;
                    latest.buttons = buttons;
                    latest.battery = stateOk ? move.BatteryValue : -1;
                    latest.connectionType = stateOk ? (PSMoveConnectionType)move.ConnectionType : PSMoveConnectionType.Unknown;
                    pendingPressed |= pressed;
                    hasSample = true;
                }

                if (settings.pollIntervalMs > 0) Thread.Sleep(settings.pollIntervalMs);
            }

            lock (gate)
            {
                hasSample = false;
                latest.connected = false;
                latest.orientationValid = false;
                latest.positionValid = false;
                latest.isTracking = false;
                latest.triggerRaw = 0;
                latest.buttons = PSMoveButtons.None;
            }

            if (!serviceLost)
            {
                // Give the bulb back to the service: clear the exact-colour override, restore the original tracking colour.
                try
                {
                    if (overrideActive)
                    {
                        PSMoveNative.PSM_SetControllerLEDOverrideColor(id, 0, 0, 0);
                        PSMoveNative.PSM_Update();
                    }
                    if (originalTrackingColor >= 0 && currentTrackingColor != originalTrackingColor)
                        PSMoveNative.PSM_SetControllerLEDTrackingColor(id, originalTrackingColor, 500);
                }
                catch (Exception)
                {
                    // best effort on shutdown
                }
                PSMoveNative.PSM_StopControllerDataStream(id, 500);
                PSMoveNative.PSM_FreeControllerListener(id);
            }
            if (controllerLost)
            {
                state = PSMoveLinkState.Connected;
                Wait(0.5f);
            }
            return controllerLost && !serviceLost;
        }

        /// <summary>Worker thread only. Override colours are sent with the next PSM_Update (output data stream).</summary>
        void ApplyLed(int id, PSMoveLedRequest led, ref bool overrideActive, ref int currentTrackingColor, int originalTrackingColor)
        {
            switch (led.kind)
            {
                case PSMoveLedKind.ExactColor:
                    // (0,0,0) means "clear" to the service; keep a black paint colour visible as a dim grey.
                    byte r = led.r, g = led.g, b = led.b;
                    if (r == 0 && g == 0 && b == 0) r = g = b = 1;
                    PSMoveNative.PSM_SetControllerLEDOverrideColor(id, r, g, b);
                    overrideActive = true;
                    break;
                case PSMoveLedKind.TrackingColor:
                    if (overrideActive)
                    {
                        PSMoveNative.PSM_SetControllerLEDOverrideColor(id, 0, 0, 0);
                        overrideActive = false;
                    }
                    if ((int)led.trackingColor != currentTrackingColor &&
                        PSMoveNative.PSM_SetControllerLEDTrackingColor(id, (int)led.trackingColor, 500) == PSMoveNative.Result_Success)
                        currentTrackingColor = (int)led.trackingColor;
                    break;
                default:
                    if (overrideActive)
                    {
                        PSMoveNative.PSM_SetControllerLEDOverrideColor(id, 0, 0, 0);
                        overrideActive = false;
                    }
                    if (currentTrackingColor != originalTrackingColor &&
                        PSMoveNative.PSM_SetControllerLEDTrackingColor(id, originalTrackingColor, 500) == PSMoveNative.Result_Success)
                        currentTrackingColor = originalTrackingColor;
                    break;
            }
        }

        unsafe void ReadTrackers()
        {
            var list = new PSMoveNative.PSMTrackerList();
            int r = PSMoveNative.PSM_GetTrackerList(ref list, settings.connectTimeoutMs);
            if (r != PSMoveNative.Result_Success)
            {
                string failed = "tracker list query failed (" + PSMoveNative.ResultName(r) + ")";
                SetInfo(i =>
                {
                    i.trackerCount = -1;
                    i.trackerListText = failed;
                });
                return;
            }
            int count = Math.Max(0, Math.Min(list.count, PSMoveNative.MaxTrackerCount));
            var infos = new PSMoveTrackerInfo[count];
            var sb = new StringBuilder();
            byte* basePtr = list.trackers;
            for (int t = 0; t < count; t++)
            {
                byte* e = basePtr + t * PSMoveNative.SizeOfClientTrackerInfo;
                var ti = new PSMoveTrackerInfo
                {
                    id = *(int*)(e + PSMoveNative.TrackerInfo_Id),
                    type = *(int*)(e + PSMoveNative.TrackerInfo_Type),
                    hfovDegrees = *(float*)(e + PSMoveNative.TrackerInfo_Hfov),
                    vfovDegrees = *(float*)(e + PSMoveNative.TrackerInfo_Vfov),
                    zNearCm = *(float*)(e + PSMoveNative.TrackerInfo_ZNear),
                    zFarCm = *(float*)(e + PSMoveNative.TrackerInfo_ZFar),
                    sourcePositionCm = new UnityEngine.Vector3(*(float*)(e + PSMoveNative.TrackerInfo_PosePosition),
                                                                *(float*)(e + PSMoveNative.TrackerInfo_PosePosition + 4),
                                                                *(float*)(e + PSMoveNative.TrackerInfo_PosePosition + 8)),
                    qw = *(float*)(e + PSMoveNative.TrackerInfo_PoseOrientation),
                    qx = *(float*)(e + PSMoveNative.TrackerInfo_PoseOrientation + 4),
                    qy = *(float*)(e + PSMoveNative.TrackerInfo_PoseOrientation + 8),
                    qz = *(float*)(e + PSMoveNative.TrackerInfo_PoseOrientation + 12)
                };
                infos[t] = ti;
                if (sb.Length > 0) sb.Append("; ");
                sb.Append('#').Append(ti.id).Append(ti.type == PSMoveNative.TrackerType_PS3Eye ? " PS3Eye" : " type" + ti.type)
                  .Append(" fov ").Append(ti.hfovDegrees.ToString("F0")).Append('x').Append(ti.vfovDegrees.ToString("F0"))
                  .Append(" at (").Append(ti.sourcePositionCm.x.ToString("F0")).Append(", ").Append(ti.sourcePositionCm.y.ToString("F0"))
                  .Append(", ").Append(ti.sourcePositionCm.z.ToString("F0")).Append(") cm");
            }
            var space = new PSMoveNative.PSMTrackingSpace();
            float forward = PSMoveNative.PSM_GetTrackingSpaceSettings(ref space, settings.connectTimeoutMs) == PSMoveNative.Result_Success
                ? space.global_forward_degrees
                : float.NaN;
            string text = count == 0 ? "none reported by the service" : sb.ToString();
            SetInfo(i =>
            {
                i.trackerCount = count;
                i.trackerListText = text;
                i.trackers = infos;
                i.globalForwardDegrees = forward;
            });
        }

        void ReadServiceVersion()
        {
            var buffer = new byte[PSMoveNative.MaxVersionStringLength];
            int r = PSMoveNative.PSM_GetServiceVersionString(buffer, (UIntPtr)buffer.Length, settings.connectTimeoutMs);
            string v = r == PSMoveNative.Result_Success ? Encoding.ASCII.GetString(buffer).TrimEnd('\0') : "unknown (" + PSMoveNative.ResultName(r) + ")";
            SetInfo(i => i.serviceVersion = v);
        }

        static string SafeClientVersion()
        {
            IntPtr p = PSMoveNative.PSM_GetClientVersionString();
            return p == IntPtr.Zero ? "" : System.Runtime.InteropServices.Marshal.PtrToStringAnsi(p);
        }

        static void SafeShutdown()
        {
            try
            {
                PSMoveNative.PSM_Shutdown();
            }
            catch (Exception)
            {
                // Library already torn down; nothing else to release.
            }
        }
    }
}
