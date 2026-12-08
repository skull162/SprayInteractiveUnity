using System;
using System.IO;
using UnityEngine;
using Graffiti.PSMove;

namespace Graffiti.Tracking
{
    /// <summary>Everything a tracking setup needs to be reproduced. Serialized as JSON.</summary>
    [Serializable]
    public class TrackingConfig
    {
        public int version = 1;
        public string inputMode = SprayInputMode.PSMove6DoF.ToString();
        public string serviceHost = "127.0.0.1";
        public int servicePort = 9512;
        public int controllerId = -1;

        public Vector3 trackingOriginPosition = new Vector3(0f, 0f, -2f);
        public Vector3 trackingOriginEuler = Vector3.zero;
        public float unitScale = 0.01f;
        public string axisConvention = TrackingAxisConvention.PSMoveServiceRightHanded.ToString();
        public Vector3 controllerModelOffsetEuler = Vector3.zero;

        public NozzleCalibration nozzle = new NozzleCalibration();
        public PoseFilter filter = new PoseFilter();
        public PhysicalSprayModel spray = new PhysicalSprayModel();

        public bool requireFreshTriggerOnRecovery = true;
        public int staleTimeoutMs = 250;

        /// <summary>Clamps every value into its valid range. Returns a list of corrections (empty = valid).</summary>
        public string Validate()
        {
            var notes = new System.Text.StringBuilder();
            if (!Enum.TryParse(inputMode, out SprayInputMode _))
            {
                notes.Append("inputMode '").Append(inputMode).Append("' unknown -> PSMove6DoF; ");
                inputMode = SprayInputMode.PSMove6DoF.ToString();
            }
            if (!Enum.TryParse(axisConvention, out TrackingAxisConvention _))
            {
                notes.Append("axisConvention unknown -> PSMoveServiceRightHanded; ");
                axisConvention = TrackingAxisConvention.PSMoveServiceRightHanded.ToString();
            }
            if (string.IsNullOrWhiteSpace(serviceHost))
            {
                notes.Append("empty host -> 127.0.0.1; ");
                serviceHost = "127.0.0.1";
            }
            if (servicePort < 1 || servicePort > 65535)
            {
                notes.Append("port out of range -> 9512; ");
                servicePort = 9512;
            }
            if (!(unitScale > 1e-5f && unitScale < 1000f))
            {
                notes.Append("unitScale invalid -> 0.01; ");
                unitScale = 0.01f;
            }
            if (!IsFinite(trackingOriginPosition) || !IsFinite(trackingOriginEuler) || !IsFinite(controllerModelOffsetEuler))
            {
                notes.Append("non-finite origin -> defaults; ");
                trackingOriginPosition = new Vector3(0f, 0f, -2f);
                trackingOriginEuler = Vector3.zero;
                controllerModelOffsetEuler = Vector3.zero;
            }
            nozzle = nozzle ?? new NozzleCalibration();
            filter = filter ?? new PoseFilter();
            spray = spray ?? new PhysicalSprayModel();
            if (!IsFinite(nozzle.localOffset) || !IsFinite(nozzle.localEuler))
            {
                notes.Append("non-finite nozzle -> default; ");
                nozzle = new NozzleCalibration();
            }
            nozzle.Validate();
            filter.Validate();
            spray.Validate();
            staleTimeoutMs = Mathf.Clamp(staleTimeoutMs, 50, 2000);
            return notes.ToString();
        }

        static bool IsFinite(Vector3 v) => !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
                                             float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));
    }

    /// <summary>
    /// JSON persistence in Application.persistentDataPath/Graffiti/tracking_config.json.
    /// Saving keeps the previous profile as .bak; an unreadable file is renamed (never silently overwritten).
    /// </summary>
    public static class TrackingConfigStore
    {
        public static string DefaultPath => Path.Combine(Application.persistentDataPath, "Graffiti", "tracking_config.json");

        public static bool TryLoad(string path, out TrackingConfig config, out string message)
        {
            config = null;
            if (!File.Exists(path))
            {
                message = "No saved tracking profile (" + path + "); using scene defaults.";
                return false;
            }
            try
            {
                config = JsonUtility.FromJson<TrackingConfig>(File.ReadAllText(path));
                if (config == null) throw new InvalidDataException("empty JSON");
                string notes = config.Validate();
                message = "Loaded tracking profile " + path + (notes.Length > 0 ? " (corrected: " + notes + ")" : "");
                return true;
            }
            catch (Exception e)
            {
                string bad = path + ".invalid-" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                try
                {
                    File.Move(path, bad);
                }
                catch (Exception)
                {
                    bad = "(could not rename)";
                }
                config = null;
                message = "Tracking profile unreadable (" + e.Message + "); kept as " + bad + ", using scene defaults.";
                return false;
            }
        }

        public static string Save(string path, TrackingConfig config)
        {
            config.Validate();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonUtility.ToJson(config, true));
            if (File.Exists(path))
            {
                string bak = path + ".bak";
                if (File.Exists(bak)) File.Delete(bak);
                File.Move(path, bak);
            }
            File.Move(tmp, path);
            return path;
        }
    }
}
