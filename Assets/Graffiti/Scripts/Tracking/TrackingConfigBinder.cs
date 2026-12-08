using System;
using UnityEngine;
using Graffiti.PSMove;

namespace Graffiti.Tracking
{
    /// <summary>
    /// Applies a saved <see cref="TrackingConfig"/> to the scene before the PS Move backend starts, and collects
    /// the live settings back into a config on Save. Scene / Inspector values are the defaults.
    /// </summary>
    [DefaultExecutionOrder(-300)]
    public class TrackingConfigBinder : MonoBehaviour
    {
        public TrackingSpace trackingSpace;
        public PSMoveConnectionManager connection;
        public PSMove6DoFInputProvider provider;
        public SprayInputRouter router;
        public SprayController sprayController;
        [Tooltip("Load the saved profile on start (if present and valid).")]
        public bool autoLoad = true;
        [Tooltip("Empty = Application.persistentDataPath/Graffiti/tracking_config.json")]
        public string overridePath = "";

        public string LastMessage { get; private set; } = "";
        public string ConfigPath => string.IsNullOrEmpty(overridePath) ? TrackingConfigStore.DefaultPath : overridePath;

        void Awake()
        {
            if (autoLoad) Load();
        }

        public bool Load()
        {
            bool ok = TrackingConfigStore.TryLoad(ConfigPath, out var config, out string message);
            LastMessage = message;
            Debug.Log("[Tracking] " + message);
            if (ok) Apply(config);
            return ok;
        }

        public string Save()
        {
            try
            {
                string path = TrackingConfigStore.Save(ConfigPath, Collect());
                LastMessage = "Saved tracking profile " + path + " (previous kept as .bak)";
            }
            catch (Exception e)
            {
                LastMessage = "Saving failed: " + e.Message;
            }
            Debug.Log("[Tracking] " + LastMessage);
            return LastMessage;
        }

        public TrackingConfig Collect()
        {
            var c = new TrackingConfig();
            if (router != null) c.inputMode = router.mode.ToString();
            if (connection != null)
            {
                c.serviceHost = connection.host;
                c.servicePort = connection.port;
                c.controllerId = connection.controllerId;
                c.staleTimeoutMs = connection.staleTimeoutMs;
            }
            if (trackingSpace != null)
            {
                c.trackingOriginPosition = trackingSpace.OriginPosition;
                c.trackingOriginEuler = trackingSpace.OriginEuler;
                c.unitScale = trackingSpace.unitScale;
                c.axisConvention = trackingSpace.axisConvention.ToString();
                c.controllerModelOffsetEuler = trackingSpace.controllerModelOffsetEuler;
            }
            if (provider != null)
            {
                c.nozzle = JsonUtility.FromJson<NozzleCalibration>(JsonUtility.ToJson(provider.nozzle));
                c.filter = JsonUtility.FromJson<PoseFilter>(JsonUtility.ToJson(provider.filter));
                c.requireFreshTriggerOnRecovery = provider.requireFreshTriggerOnRecovery;
            }
            if (sprayController != null)
                c.spray = JsonUtility.FromJson<PhysicalSprayModel>(JsonUtility.ToJson(sprayController.physicalSpray));
            return c;
        }

        public void Apply(TrackingConfig c)
        {
            c.Validate();
            if (router != null && Enum.TryParse(c.inputMode, out SprayInputMode mode)) router.mode = mode;
            if (connection != null)
            {
                bool restart = connection.isActiveAndEnabled && (connection.host != c.serviceHost || connection.port != c.servicePort || connection.controllerId != c.controllerId);
                connection.host = c.serviceHost;
                connection.port = c.servicePort;
                connection.controllerId = c.controllerId;
                connection.staleTimeoutMs = c.staleTimeoutMs;
                if (restart) connection.StartBackend();
            }
            if (trackingSpace != null)
            {
                trackingSpace.OriginPosition = c.trackingOriginPosition;
                trackingSpace.OriginEuler = c.trackingOriginEuler;
                trackingSpace.unitScale = c.unitScale;
                if (Enum.TryParse(c.axisConvention, out TrackingAxisConvention conv)) trackingSpace.axisConvention = conv;
                trackingSpace.controllerModelOffsetEuler = c.controllerModelOffsetEuler;
            }
            if (provider != null)
            {
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(c.nozzle), provider.nozzle);
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(c.filter), provider.filter);
                provider.requireFreshTriggerOnRecovery = c.requireFreshTriggerOnRecovery;
            }
            if (sprayController != null)
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(c.spray), sprayController.physicalSpray);
        }
    }
}
