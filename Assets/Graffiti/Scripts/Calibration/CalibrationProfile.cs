using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Graffiti.Calibration
{
    [Serializable]
    public class TrackerFingerprint
    {
        public int id;
        public Vector3 positionCm;
        public Quaternion rotation = Quaternion.identity;
    }

    /// <summary>
    /// Everything needed to reproduce a physical canvas calibration. Serialized as JSON (JsonUtility).
    /// Positions in metres unless the field name says otherwise.
    /// </summary>
    [Serializable]
    public class CalibrationProfile
    {
        public const int CurrentVersion = 1;

        public int configVersion = CurrentVersion;
        public string profileName = "Default";
        public string installationName = "";
        public string createdUtc = "";
        public string modifiedUtc = "";

        [Header("Controller / tracking")]
        public string controllerSerial = "";
        public string trackingConvention = "PSMoveServiceRightHanded";
        public float trackingUnitScale = 0.01f;
        public int trackerCount = -1;
        public List<TrackerFingerprint> trackers = new List<TrackerFingerprint>();
        /// <summary>Resulting TrackingSpace transform (normalized tracking -> Unity world).</summary>
        public Vector3 trackingOriginPosition;
        public Vector3 trackingOriginEuler;

        [Header("Nozzle")]
        public Vector3 nozzleLocalOffset = new Vector3(0f, 0f, 0.025f);
        public Vector3 nozzleLocalEuler;
        public string nozzleForwardAxis = "PosZ";
        public float probeStandoff;

        [Header("Physical canvas")]
        public float canvasWidth = 8f;
        public float canvasHeight = 4.5f;
        public float maxSprayDistance = 1.5f;
        /// <summary>Virtual canvas pose in Unity world (canvas centre).</summary>
        public Vector3 canvasWorldPosition;
        public Vector3 canvasWorldEuler;
        /// <summary>The calibration: canvas pose in the normalized tracking space.</summary>
        public Vector3 canvasInTrackingPosition;
        public Quaternion canvasInTrackingRotation = Quaternion.identity;
        public bool hasPhysicalRegistration;

        [Header("Display")]
        public int displayIndex;
        public Vector2Int outputResolution = new Vector2Int(1920, 1080);
        public Vector2Int canvasPixels = new Vector2Int(1920, 1080);
        public string fullScreenMode = "FullScreenWindow";
        public string outputMode = "CanvasFit";
        public Rect viewportRect = new Rect(0, 0, 1, 1);

        [Header("Calibration")]
        public string calibrationMethod = CalibrationMethod.MouseAssisted.ToString();
        public List<Vector2> calibrationTargets = new List<Vector2>();
        public List<Vector2> validationTargets = new List<Vector2>();
        public List<CalibrationObservation> observations = new List<CalibrationObservation>();
        public List<CalibrationObservation> validationObservations = new List<CalibrationObservation>();
        public float residualRmsMm = -1f;
        public float residualMaxMm = -1f;
        public float uncertaintyMm = -1f;
        public ValidationReport validation = new ValidationReport();
        /// <summary>NotValidated / Passed / FailedThreshold / DisplayMappingOnly.</summary>
        public string validationStatus = "NotValidated";
        public bool simulated;

        public CalibrationMethod Method => Enum.TryParse(calibrationMethod, out CalibrationMethod m) ? m : CalibrationMethod.MouseAssisted;
        public CanvasPose CanvasInTracking => new CanvasPose(canvasInTrackingPosition, canvasInTrackingRotation);

        public CalibrationProfile Clone() => JsonUtility.FromJson<CalibrationProfile>(JsonUtility.ToJson(this));

        static bool F(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
        static bool F(Vector3 v) => F(v.x) && F(v.y) && F(v.z);

        /// <summary>
        /// Validates every loaded value. Hard errors (returned, non-empty) make the profile unusable; recoverable
        /// problems are corrected and listed in <paramref name="corrections"/>.
        /// </summary>
        public string Validate(out string corrections)
        {
            var err = new StringBuilder();
            var fix = new StringBuilder();
            if (configVersion < 1 || configVersion > CurrentVersion) err.Append($"unsupported config version {configVersion}; ");
            if (string.IsNullOrWhiteSpace(profileName)) { profileName = "Unnamed"; fix.Append("empty name; "); }
            if (!CanvasCalibrationSolver.DimensionsValid(canvasWidth, canvasHeight, out string why)) err.Append(why).Append("; ");
            if (!F(maxSprayDistance) || maxSprayDistance < 0.2f || maxSprayDistance > 10f) { maxSprayDistance = Mathf.Clamp(F(maxSprayDistance) ? maxSprayDistance : 1.5f, 0.2f, 10f); fix.Append("max spray distance clamped; "); }
            if (!F(trackingUnitScale) || trackingUnitScale <= 1e-5f || trackingUnitScale > 1000f) err.Append("invalid tracking unit scale; ");
            if (!F(canvasWorldPosition) || !F(canvasWorldEuler) || !F(trackingOriginPosition) || !F(trackingOriginEuler) || !F(canvasInTrackingPosition))
                err.Append("non-finite pose values; ");
            var q = canvasInTrackingRotation;
            float qn = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (!F(qn) || qn < 0.5f || qn > 1.5f) err.Append("invalid canvas rotation quaternion; ");
            else canvasInTrackingRotation = CanvasPose.Normalize(q);
            if (!F(nozzleLocalOffset) || !F(nozzleLocalEuler) || nozzleLocalOffset.magnitude > 0.5f) err.Append("invalid nozzle offset; ");
            if (!Enum.TryParse(nozzleForwardAxis, out Tracking.LocalAxis _)) { nozzleForwardAxis = "PosZ"; fix.Append("nozzle axis -> PosZ; "); }
            if (!Enum.TryParse(calibrationMethod, out CalibrationMethod _)) err.Append($"unknown calibration method '{calibrationMethod}'; ");
            if (!F(probeStandoff) || probeStandoff < 0f || probeStandoff > 0.3f) { probeStandoff = 0f; fix.Append("probe standoff reset; "); }
            if (displayIndex < 0 || displayIndex > 7) { displayIndex = 0; fix.Append("display index -> 0; "); }
            if (outputResolution.x < 16 || outputResolution.y < 16 || outputResolution.x > 16384 || outputResolution.y > 16384) { outputResolution = new Vector2Int(1920, 1080); fix.Append("output resolution reset; "); }
            if (canvasPixels.x < 16 || canvasPixels.y < 16 || canvasPixels.x > 16384 || canvasPixels.y > 16384) { canvasPixels = new Vector2Int(1920, 1080); fix.Append("canvas pixels reset; "); }
            if (!(viewportRect.width > 0.05f && viewportRect.height > 0.05f && viewportRect.xMin >= -0.001f && viewportRect.yMin >= -0.001f && viewportRect.xMax <= 1.001f && viewportRect.yMax <= 1.001f))
            {
                viewportRect = new Rect(0, 0, 1, 1);
                fix.Append("viewport rect reset; ");
            }
            if (!Enum.TryParse(fullScreenMode, out FullScreenMode _)) { fullScreenMode = FullScreenMode.FullScreenWindow.ToString(); fix.Append("full screen mode reset; "); }
            observations = observations ?? new List<CalibrationObservation>();
            validationObservations = validationObservations ?? new List<CalibrationObservation>();
            calibrationTargets = calibrationTargets ?? new List<Vector2>();
            validationTargets = validationTargets ?? new List<Vector2>();
            trackers = trackers ?? new List<TrackerFingerprint>();
            validation = validation ?? new ValidationReport();
            observations.RemoveAll(o => o == null || !F(o.position) || !F(o.direction));
            validationObservations.RemoveAll(o => o == null || !F(o.position) || !F(o.direction));
            corrections = fix.ToString();
            return err.ToString();
        }
    }

    /// <summary>
    /// JSON profile store. Default location: Application.persistentDataPath/Graffiti/CalibrationProfiles
    /// (Windows: %USERPROFILE%/AppData/LocalLow/&lt;company&gt;/&lt;product&gt;/Graffiti/CalibrationProfiles).
    /// Never silently overwrites: Save refuses an existing file unless overwrite is requested, and an overwrite keeps
    /// the previous version as .bak. Unreadable files are reported, never deleted.
    /// </summary>
    public class CalibrationProfileStore
    {
        public readonly string directory;
        public string ExportDirectory => Path.Combine(directory, "Exports");
        public string ImportDirectory => Path.Combine(directory, "Import");
        string LastProfileFile => Path.Combine(directory, "last_profile.txt");

        public static string DefaultDirectory => Path.Combine(Application.persistentDataPath, "Graffiti", "CalibrationProfiles");

        public CalibrationProfileStore(string directory = null)
        {
            this.directory = string.IsNullOrEmpty(directory) ? DefaultDirectory : directory;
        }

        public static string SanitizeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Unnamed";
            var sb = new StringBuilder();
            foreach (char c in name.Trim())
                sb.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 || c == '.' ? '_' : c);
            string s = sb.ToString();
            return s.Length > 64 ? s.Substring(0, 64) : s;
        }

        public string PathFor(string name) => Path.Combine(directory, SanitizeName(name) + ".json");
        public bool Exists(string name) => File.Exists(PathFor(name));

        public List<string> List()
        {
            var l = new List<string>();
            if (!Directory.Exists(directory)) return l;
            foreach (var f in Directory.GetFiles(directory, "*.json")) l.Add(Path.GetFileNameWithoutExtension(f));
            l.Sort(StringComparer.OrdinalIgnoreCase);
            return l;
        }

        public string UniqueName(string baseName)
        {
            string b = SanitizeName(baseName);
            if (!Exists(b)) return b;
            for (int i = 2; i < 1000; i++)
            {
                string n = $"{b} ({i})";
                if (!Exists(n)) return n;
            }
            return b + " " + DateTime.Now.ToString("yyyyMMdd_HHmmss");
        }

        /// <summary>Saves under profile.profileName. Fails when the file exists and overwrite is false.</summary>
        public bool Save(CalibrationProfile p, bool overwrite, out string message)
        {
            string err = p.Validate(out _);
            if (err.Length > 0)
            {
                message = "Not saved - invalid profile: " + err;
                return false;
            }
            p.profileName = SanitizeName(p.profileName);
            string path = PathFor(p.profileName);
            if (File.Exists(path) && !overwrite)
            {
                message = $"Profile '{p.profileName}' already exists - use Save (overwrite) or Save as new.";
                return false;
            }
            try
            {
                Directory.CreateDirectory(directory);
                if (string.IsNullOrEmpty(p.createdUtc)) p.createdUtc = DateTime.UtcNow.ToString("o");
                p.modifiedUtc = DateTime.UtcNow.ToString("o");
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(p, true));
                if (File.Exists(path))
                {
                    string bak = path + ".bak";
                    if (File.Exists(bak)) File.Delete(bak);
                    File.Move(path, bak);
                }
                File.Move(tmp, path);
                File.WriteAllText(LastProfileFile, p.profileName);
                message = "Saved " + path + (overwrite ? " (previous version kept as .bak)" : "");
                return true;
            }
            catch (Exception e)
            {
                message = "Saving failed: " + e.Message;
                return false;
            }
        }

        public bool SaveAsNew(CalibrationProfile p, out string message)
        {
            p.profileName = UniqueName(p.profileName);
            p.createdUtc = "";
            return Save(p, false, out message);
        }

        public bool TryLoad(string name, out CalibrationProfile p, out string message) => TryLoadFile(PathFor(name), out p, out message);

        public static bool TryLoadFile(string path, out CalibrationProfile p, out string message)
        {
            p = null;
            if (!File.Exists(path))
            {
                message = "Profile not found: " + path;
                return false;
            }
            try
            {
                p = JsonUtility.FromJson<CalibrationProfile>(File.ReadAllText(path));
                if (p == null) throw new InvalidDataException("empty JSON");
            }
            catch (Exception e)
            {
                p = null;
                message = $"Profile unreadable ({e.Message}): {path} (file left untouched)";
                return false;
            }
            string err = p.Validate(out string fix);
            if (err.Length > 0)
            {
                message = "Profile rejected: " + err + " (" + path + ")";
                p = null;
                return false;
            }
            message = "Loaded " + path + (fix.Length > 0 ? " (corrected: " + fix + ")" : "");
            return true;
        }

        public bool Rename(string oldName, string newName, out string message)
        {
            string a = PathFor(oldName), nn = SanitizeName(newName), b = PathFor(nn);
            if (!File.Exists(a)) { message = "No profile '" + oldName + "'"; return false; }
            if (File.Exists(b)) { message = $"A profile named '{nn}' already exists"; return false; }
            if (!TryLoadFile(a, out var p, out message)) return false;
            p.profileName = nn;
            if (!Save(p, false, out message)) return false;
            File.Delete(a);
            if (File.Exists(a + ".bak")) File.Delete(a + ".bak");
            message = $"Renamed '{oldName}' to '{nn}'";
            return true;
        }

        /// <summary>Deletes a profile. Requires confirmed = true (the UI asks twice).</summary>
        public bool Delete(string name, bool confirmed, out string message)
        {
            if (!confirmed) { message = "Delete not confirmed"; return false; }
            string path = PathFor(name);
            if (!File.Exists(path)) { message = "No profile '" + name + "'"; return false; }
            File.Delete(path);
            message = "Deleted profile '" + name + "' (backup .bak, if any, kept)";
            return true;
        }

        public bool Export(string name, string destinationPath, out string message)
        {
            string src = PathFor(name);
            if (!File.Exists(src)) { message = "No profile '" + name + "'"; return false; }
            string dst = string.IsNullOrEmpty(destinationPath)
                ? Path.Combine(ExportDirectory, SanitizeName(name) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".json")
                : destinationPath;
            if (File.Exists(dst)) { message = "Export target exists: " + dst; return false; }
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            File.Copy(src, dst);
            message = "Exported to " + dst;
            return true;
        }

        /// <summary>Imports (validates, then copies in under a unique name - never overwrites).</summary>
        public bool Import(string sourcePath, out string importedName, out string message)
        {
            importedName = null;
            if (!TryLoadFile(sourcePath, out var p, out message)) return false;
            if (!SaveAsNew(p, out message)) return false;
            importedName = p.profileName;
            message = $"Imported '{importedName}' from {sourcePath}";
            return true;
        }

        public string LastProfileName()
        {
            try
            {
                return File.Exists(LastProfileFile) ? File.ReadAllText(LastProfileFile).Trim() : "";
            }
            catch (Exception)
            {
                return "";
            }
        }

        public void SetLastProfile(string name)
        {
            try
            {
                Directory.CreateDirectory(directory);
                if (string.IsNullOrEmpty(name))
                {
                    if (File.Exists(LastProfileFile)) File.Delete(LastProfileFile);
                }
                else File.WriteAllText(LastProfileFile, name);
            }
            catch (Exception)
            {
                // non-critical
            }
        }
    }
}
