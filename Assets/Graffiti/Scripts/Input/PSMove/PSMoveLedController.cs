using UnityEngine;
using Graffiti.Tracking;

namespace Graffiti.PSMove
{
    /// <summary>
    /// Makes the PS Move bulb show the selected paint colour.
    ///
    /// PSMoveServiceEx suspends optical tracking while an exact RGB override is set, so when tracking cameras are
    /// reported (6DoF possible) the bulb uses the nearest of the six camera-trackable colours instead; without
    /// cameras it shows the exact colour. Holding the clear button brightens the bulb towards white, and a clear
    /// flashes it white (exact-colour mode only). Commands go to the backend only when the colour changes.
    /// </summary>
    [DefaultExecutionOrder(-90)]
    public class PSMoveLedController : MonoBehaviour
    {
        public PSMoveConnectionManager connection;
        public GraffitiManager manager;
        public PSMoveInputProvider threeDoF;
        public PSMove6DoFInputProvider sixDoF;
        public bool followPaintColor = true;
        [Range(0.05f, 1f)] public float brightness = 1f;
        [Tooltip("With tracking cameras, use the nearest trackable colour so optical tracking keeps working.")]
        public bool keepOpticalTracking = true;
        [Tooltip("Colours less saturated than this (white, grey, black) leave the bulb on its service colour in tracking mode.")]
        [Range(0f, 1f)] public float minTrackingSaturation = 0.25f;

        static readonly PSMoveTrackingColor[] TrackingColors =
        {
            PSMoveTrackingColor.Red, PSMoveTrackingColor.Yellow, PSMoveTrackingColor.Green,
            PSMoveTrackingColor.Cyan, PSMoveTrackingColor.Blue, PSMoveTrackingColor.Magenta
        };
        static readonly float[] TrackingHues = { 0f, 60f, 120f, 180f, 240f, 300f };

        float flashUntil;

        public bool UsingTrackingColors { get; private set; }

        void OnEnable()
        {
            if (manager == null) manager = GraffitiManager.Instance;
            if (threeDoF != null) threeDoF.ActionTriggered += OnAction;
            if (sixDoF != null) sixDoF.ActionTriggered += OnAction;
        }

        void OnDisable()
        {
            if (threeDoF != null) threeDoF.ActionTriggered -= OnAction;
            if (sixDoF != null) sixDoF.ActionTriggered -= OnAction;
            if (connection != null) connection.SetLed(new PSMoveLedRequest { kind = PSMoveLedKind.ServiceDefault });
        }

        void OnAction(PSMoveAction action)
        {
            if (action == PSMoveAction.ClearCanvas) flashUntil = Time.unscaledTime + 0.35f;
        }

        void LateUpdate()
        {
            if (connection == null) return;
            if (manager == null) manager = GraffitiManager.Instance;
            if (!followPaintColor || manager == null)
            {
                connection.SetLed(new PSMoveLedRequest { kind = PSMoveLedKind.ServiceDefault });
                return;
            }

            UsingTrackingColors = keepOpticalTracking && connection.requestPosition && connection.Info.trackerCount > 0;
            Color c = manager.CurrentColor;
            if (UsingTrackingColors)
            {
                connection.SetLed(TrackingRequest(c, minTrackingSaturation));
                return;
            }

            // Hold-to-clear feedback and clear flash.
            float hold = HoldProgress(PSMoveAction.ClearCanvas);
            if (Time.unscaledTime < flashUntil) c = Color.white;
            else if (hold > 0f) c = Color.Lerp(c, Color.white, hold);
            connection.SetLed(ExactRequest(c, brightness));
        }

        float HoldProgress(PSMoveAction action)
        {
            float p = 0f;
            if (threeDoF != null && threeDoF.handleButtons && threeDoF.buttons.HoldingAction == action) p = Mathf.Max(p, threeDoF.buttons.HoldProgress);
            if (sixDoF != null && sixDoF.handleButtons && sixDoF.buttons.HoldingAction == action) p = Mathf.Max(p, sixDoF.buttons.HoldProgress);
            return p;
        }

        /// <summary>sRGB paint colour -> linear PWM duty so the bulb matches the on-screen colour.</summary>
        public static PSMoveLedRequest ExactRequest(Color srgb, float brightness)
        {
            Color lin = srgb.linear * Mathf.Clamp01(brightness);
            return new PSMoveLedRequest
            {
                kind = PSMoveLedKind.ExactColor,
                r = (byte)Mathf.RoundToInt(Mathf.Clamp01(lin.r) * 255f),
                g = (byte)Mathf.RoundToInt(Mathf.Clamp01(lin.g) * 255f),
                b = (byte)Mathf.RoundToInt(Mathf.Clamp01(lin.b) * 255f)
            };
        }

        /// <summary>Nearest camera-trackable colour by hue (magenta 300°, cyan 180°, yellow 60°, red 0°, green 120°, blue 240°).</summary>
        public static PSMoveLedRequest TrackingRequest(Color srgb, float minSaturation)
        {
            Color.RGBToHSV(srgb, out float h, out float s, out float v);
            if (s < minSaturation || v < 0.15f) return new PSMoveLedRequest { kind = PSMoveLedKind.ServiceDefault };
            float hue = h * 360f;
            var best = PSMoveTrackingColor.Red;
            float bestDist = float.MaxValue;
            for (int i = 0; i < TrackingColors.Length; i++)
            {
                float d = Mathf.Abs(Mathf.DeltaAngle(hue, TrackingHues[i]));
                if (d < bestDist)
                {
                    bestDist = d;
                    best = TrackingColors[i];
                }
            }
            return new PSMoveLedRequest { kind = PSMoveLedKind.TrackingColor, trackingColor = best };
        }
    }
}
