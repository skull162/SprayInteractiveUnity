using System;
using UnityEngine;
using Graffiti.PSMove;

namespace Graffiti.Tracking
{
    public enum SixDoFTrackingState
    {
        /// <summary>No controller stream (service down, connecting, no PS Move).</summary>
        Disconnected,
        /// <summary>Streaming, but no optical tracking is available: position not requested, tracking disabled, or no trackers reported.</summary>
        ConnectedWithoutOpticalTracking,
        /// <summary>Optical tracking available, position not (yet) valid since the stream started.</summary>
        SearchingForTracking,
        /// <summary>Position valid, orientation invalid.</summary>
        PositionTracked,
        /// <summary>Orientation valid, position invalid, while the API reports the controller as currently tracked by a camera.</summary>
        OrientationTracked,
        /// <summary>Position and orientation valid: the only state that may paint.</summary>
        FullyTracked,
        /// <summary>Position was valid and is now invalid (bulb occluded / out of view) or a jump was rejected.</summary>
        TrackingLost,
        /// <summary>No new sample within the stale timeout (frozen pose never paints).</summary>
        DataStale
    }

    /// <summary>
    /// True 6DoF PS Move input: optical position + IMU orientation -> TrackingSpace -> filter -> nozzle ray.
    /// The ray starts at the calibrated physical nozzle, never at the camera or a fixed virtual origin.
    /// Paint is only produced while FullyTracked with fresh samples; any loss stops deposition immediately,
    /// breaks the stroke and (by default) requires a fresh trigger press after recovery.
    /// </summary>
    [DefaultExecutionOrder(-115)]
    public class PSMove6DoFInputProvider : MonoBehaviour, ISprayInputProvider, IFreshActivation
    {
        public PSMoveConnectionManager connection;
        public TrackingSpace trackingSpace;
        public GraffitiManager manager;
        [Tooltip("Optional visual that follows the pose (hidden in presentation mode).")]
        public TrackedController trackedController;

        public NozzleCalibration nozzle = new NozzleCalibration();
        public PoseFilter filter = new PoseFilter();
        public PSMoveTriggerProcessor trigger = new PSMoveTriggerProcessor();
        public PSMoveButtonMapper buttons = new PSMoveButtonMapper();
        [Tooltip("After tracking loss / reconnection the trigger must be released and pressed again.")]
        public bool requireFreshTriggerOnRecovery = true;
        [Tooltip("Size multiplier per Circle / Cross press.")]
        public float sizeStep = 1.15f;
        [Tooltip("When false, controller buttons are handled by another PS Move provider (set by the router).")]
        public bool handleButtons = true;

        public event Action<PSMoveAction> ActionTriggered;

        Action<PSMoveAction> actionHandler;
        int seenEpoch = -1;
        bool everTracked;
        bool breakThisFrame;

        public string ProviderName => connection != null && connection.IsSimulated ? "PS Move 6DoF (SIMULATED)" : "PS Move 6DoF";
        public bool IsAvailable => connection != null && trackingSpace != null;
        public SixDoFTrackingState State { get; private set; } = SixDoFTrackingState.Disconnected;
        public bool CanPaint => State == SixDoFTrackingState.FullyTracked && !breakThisFrame;

        // Poses (world space)
        public bool HasRawPose { get; private set; }
        public Vector3 RawPosition { get; private set; }
        public Quaternion RawRotation { get; private set; } = Quaternion.identity;
        public bool HasFilteredPose { get; private set; }
        public Vector3 FilteredPosition { get; private set; }
        public Quaternion FilteredRotation { get; private set; } = Quaternion.identity;
        public Vector3 NozzlePosition { get; private set; }
        public Quaternion NozzleRotation { get; private set; } = Quaternion.identity;
        public Vector3 NozzleDirection { get; private set; } = Vector3.forward;
        /// <summary>Tracking-local position in metres (Unity axes), before the origin transform.</summary>
        public Vector3 LocalPosition { get; private set; }
        /// <summary>Service-reported linear velocity converted to m/s (only when the service sent physics data).</summary>
        public Vector3 ServiceVelocity { get; private set; }
        public bool ServiceVelocityValid { get; private set; }

        // Statistics
        public int TrackingLossCount { get; private set; }
        public int RejectedJumps { get; private set; }
        public float LastLossTime { get; private set; } = -1f;
        public float LastRecoveryTime { get; private set; } = -1f;
        public PSMoveAction LastAction { get; private set; }

        void Awake()
        {
            actionHandler = HandleAction;
            if (connection == null) connection = GetComponent<PSMoveConnectionManager>();
            if (manager == null) manager = GraffitiManager.Instance;
            if (trackingSpace == null) trackingSpace = FindAnyObjectByType<TrackingSpace>();
        }

        public void RequireFreshActivation()
        {
            trigger.RequireRelease();
        }

        void Update()
        {
            if (manager == null) manager = GraffitiManager.Instance;
            breakThisFrame = false;
            if (connection == null || trackingSpace == null)
            {
                SetState(SixDoFTrackingState.Disconnected);
                trigger.Reset();
                return;
            }

            if (connection.ConnectionEpoch != seenEpoch)
            {
                seenEpoch = connection.ConnectionEpoch;
                everTracked = false;
                filter.Reset();
                trigger.RequireRelease();
            }

            var s = connection.Snapshot;
            var link = connection.State;
            bool hasSample = connection.HasSnapshot && s.connected;

            SixDoFTrackingState next;
            if (link == PSMoveLinkState.DataStale) next = SixDoFTrackingState.DataStale;
            else if (link != PSMoveLinkState.Streaming || !hasSample) next = SixDoFTrackingState.Disconnected;
            else
            {
                bool ori = s.HasOrientation;
                bool pos = s.positionValid && IsFinite(s.posX) && IsFinite(s.posY) && IsFinite(s.posZ);
                bool opticalAvailable = s.positionRequested && s.trackingEnabled && (connection.IsSimulated || connection.Info.trackerCount != 0);
                if (pos && ori) next = SixDoFTrackingState.FullyTracked;
                else if (pos) next = SixDoFTrackingState.PositionTracked;
                else if (!opticalAvailable) next = SixDoFTrackingState.ConnectedWithoutOpticalTracking;
                else if (everTracked) next = SixDoFTrackingState.TrackingLost;
                else if (ori && s.isTracking) next = SixDoFTrackingState.OrientationTracked;
                else next = SixDoFTrackingState.SearchingForTracking;
            }

            // Raw pose (world) whenever position + orientation numbers are valid.
            if (next == SixDoFTrackingState.FullyTracked)
            {
                var qn = Normalize(s.rawW, s.rawX, s.rawY, s.rawZ);
                Vector3 local = trackingSpace.SourceToLocalPosition(s.posX, s.posY, s.posZ);
                Quaternion localRot = trackingSpace.SourceToLocalRotation(TrackingSpace.SourceToLocalRotation(qn.w, qn.x, qn.y, qn.z, trackingSpace.axisConvention));
                LocalPosition = local;
                RawPosition = trackingSpace.LocalToWorldPoint(local);
                RawRotation = trackingSpace.LocalToWorldRotation(localRot);
                HasRawPose = true;
                ServiceVelocityValid = s.physicsValid;
                ServiceVelocity = s.physicsValid ? trackingSpace.transform.rotation * trackingSpace.SourceToLocalVector(s.velX, s.velY, s.velZ) : Vector3.zero;

                bool recovered = State != SixDoFTrackingState.FullyTracked;   // State still holds last frame's value
                if (recovered)
                {
                    filter.Reset();
                    breakThisFrame = true;                      // no stroke continues across a loss
                    if (everTracked && requireFreshTriggerOnRecovery) trigger.RequireRelease();
                    if (everTracked) LastRecoveryTime = Time.unscaledTime;
                }
                everTracked = true;

                if (!filter.Step(RawPosition, RawRotation, Time.unscaledDeltaTime, out var fp, out var fr))
                {
                    RejectedJumps++;
                    breakThisFrame = true;                      // jump: break the stroke, restart from the new pose
                }
                FilteredPosition = fp;
                FilteredRotation = fr;
                HasFilteredPose = true;
                nozzle.Compute(fp, fr, out var np, out var nr, out var nd);
                NozzlePosition = np;
                NozzleRotation = nr;
                NozzleDirection = nd;
            }
            else
            {
                HasRawPose = false;
                HasFilteredPose = false;
                ServiceVelocityValid = false;
            }

            if (State == SixDoFTrackingState.FullyTracked && next != SixDoFTrackingState.FullyTracked)
            {
                TrackingLossCount++;
                LastLossTime = Time.unscaledTime;
                filter.Reset();
            }
            SetState(next);

            if (handleButtons && hasSample)
                buttons.Process(s.buttons, connection.ConsumePressed(), Time.unscaledDeltaTime, actionHandler);
            else
                buttons.Process(PSMoveButtons.None, PSMoveButtons.None, 0f, actionHandler);

            bool paintable = CanPaint;
            trigger.Process(State == SixDoFTrackingState.FullyTracked ? s.triggerRaw : (byte)0, State == SixDoFTrackingState.FullyTracked);
            if (trackedController != null)
                trackedController.Apply(this, paintable);
        }

        void SetState(SixDoFTrackingState next)
        {
            State = next;
        }

        static bool IsFinite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);

        /// <summary>Returns the normalized quaternion packed as (w, x, y, z) in a Quaternion's w/x/y/z fields.</summary>
        static Quaternion Normalize(float w, float x, float y, float z)
        {
            float n = Mathf.Sqrt(w * w + x * x + y * y + z * z);
            if (n < 1e-6f) return new Quaternion(0, 0, 0, 1);
            return new Quaternion(x / n, y / n, z / n, w / n);
        }

        void HandleAction(PSMoveAction action)
        {
            LastAction = action;
            switch (action)
            {
                case PSMoveAction.NextColor:
                case PSMoveAction.PreviousColor:
                    if (manager != null && manager.palette != null && manager.palette.Length > 0)
                    {
                        int i = PaletteIndex();
                        int n = manager.palette.Length;
                        i = action == PSMoveAction.NextColor ? (i + 1) % n : (i - 1 + n) % n;
                        manager.SelectPaletteColor(i);
                    }
                    break;
                case PSMoveAction.IncreaseBrushSize:
                case PSMoveAction.DecreaseBrushSize:
                    if (manager != null)
                    {
                        float f = action == PSMoveAction.IncreaseBrushSize ? sizeStep : 1f / sizeStep;
                        manager.brush.brushSize = Mathf.Clamp(manager.brush.brushSize * f, 0.01f, 0.6f);
                        manager.NotifySettingsChanged();
                    }
                    break;
                case PSMoveAction.ToggleSettings:
                    if (manager != null) manager.SetUIVisible(!manager.UIVisible);
                    break;
                case PSMoveAction.ClearCanvas:
                    if (manager != null) manager.ClearCanvas();
                    break;
                case PSMoveAction.NextPreset:
                    if (manager != null && manager.presets != null && manager.presets.Length > 0)
                        manager.ApplyPreset((manager.activePreset + 1) % manager.presets.Length);
                    break;
                // Recenter has no meaning with absolute 6DoF tracking (the tracking origin is configured instead).
            }
            ActionTriggered?.Invoke(action);
        }

        int PaletteIndex()
        {
            var c = manager.CurrentColor;
            for (int i = 0; i < manager.palette.Length; i++)
            {
                var p = manager.palette[i];
                if (Mathf.Abs(p.r - c.r) + Mathf.Abs(p.g - c.g) + Mathf.Abs(p.b - c.b) < 0.01f) return i;
            }
            return -1;
        }

        public SprayInputState ReadState(Camera camera, SprayNozzleSettings nozzleSettings)
        {
            if (!CanPaint) return SprayInputState.Invalid;
            Vector3 screen = camera != null ? camera.WorldToScreenPoint(NozzlePosition + NozzleDirection) : Vector3.zero;
            return new SprayInputState
            {
                valid = true,
                blockedByUI = false,
                hasScreenPosition = camera != null && screen.z > 0f,
                screenPosition = screen,
                aimRay = new Ray(NozzlePosition, NozzleDirection),
                nozzlePosition = NozzlePosition,
                nozzleRotation = NozzleRotation,
                virtualNozzle = false,        // physical nozzle: distance and angle are measured
                trigger = trigger.Active,
                pressure = trigger.Pressure,
                sprayDistance = 0f
            };
        }
    }
}
