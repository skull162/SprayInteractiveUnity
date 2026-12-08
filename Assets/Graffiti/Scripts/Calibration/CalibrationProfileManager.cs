using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Graffiti.Calibration
{
    /// <summary>
    /// Runtime front-end for <see cref="CalibrationProfileStore"/>: create / save / save as new / load / rename /
    /// delete (with confirmation) / export / import, plus optional auto-load of the last used profile.
    /// </summary>
    [DefaultExecutionOrder(-70)]
    public class CalibrationProfileManager : MonoBehaviour
    {
        public CalibrationManager calibration;
        [Tooltip("Empty = Application.persistentDataPath/Graffiti/CalibrationProfiles")]
        public string overrideDirectory = "";
        public bool autoLoadLastProfile = true;
        public string installationName = "Graffiti installation";

        CalibrationProfileStore store;
        public CalibrationProfileStore Store => store ?? (store = new CalibrationProfileStore(overrideDirectory));
        public string Directory => Store.directory;
        public string CurrentName { get; private set; } = "";
        public string LastMessage { get; private set; } = "";
        public List<string> LastWarnings { get; private set; } = new List<string>();
        public List<string> Profiles { get; private set; } = new List<string>();
        string pendingDelete = "";
        float pendingDeleteTime;

        void Start()
        {
            Refresh();
            if (autoLoadLastProfile)
            {
                string last = Store.LastProfileName();
                if (!string.IsNullOrEmpty(last) && Store.Exists(last)) Load(last);
                else Report("No saved calibration profile - scene defaults in use (" + Directory + ")");
            }
        }

        public void Refresh() => Profiles = Store.List();

        void Report(string msg, bool warning = false)
        {
            LastMessage = msg;
            if (warning) Debug.LogWarning("[Calibration] " + msg);
            else Debug.Log("[Calibration] " + msg);
        }

        public bool Load(string name)
        {
            if (!Store.TryLoad(name, out var p, out string msg))
            {
                Report(msg, true);
                return false;
            }
            LastWarnings = calibration != null ? calibration.ApplyProfile(p) : new List<string>();
            CurrentName = p.profileName;
            Store.SetLastProfile(CurrentName);
            Report(msg + (LastWarnings.Count > 0 ? " - " + LastWarnings.Count + " warning(s)" : ""));
            return true;
        }

        /// <summary>Overwrites the CURRENT profile (keeps .bak). With no current profile, creates one.</summary>
        public bool Save(string name = null)
        {
            if (calibration == null) return false;
            string n = string.IsNullOrWhiteSpace(name) ? (string.IsNullOrEmpty(CurrentName) ? "Default" : CurrentName) : name;
            bool exists = Store.Exists(n);
            if (exists && CalibrationProfileStore.SanitizeName(n) != CurrentName)
            {
                Report("'" + n + "' exists and is not the loaded profile - choose Save as new or load it first (nothing overwritten)", true);
                return false;
            }
            var p = calibration.CollectProfile(n, installationName);
            if (exists && Store.TryLoad(n, out var old, out _)) p.createdUtc = old.createdUtc;
            bool ok = Store.Save(p, exists, out string msg);
            if (ok)
            {
                CurrentName = p.profileName;
                calibration.ProfileName = CurrentName;
            }
            Report(msg, !ok);
            Refresh();
            return ok;
        }

        public bool SaveAsNew(string name)
        {
            if (calibration == null) return false;
            var p = calibration.CollectProfile(string.IsNullOrWhiteSpace(name) ? "Profile" : name, installationName);
            bool ok = Store.SaveAsNew(p, out string msg);
            if (ok)
            {
                CurrentName = p.profileName;
                calibration.ProfileName = CurrentName;
            }
            Report(msg, !ok);
            Refresh();
            return ok;
        }

        public bool Rename(string newName)
        {
            if (string.IsNullOrEmpty(CurrentName)) { Report("No profile loaded", true); return false; }
            bool ok = Store.Rename(CurrentName, newName, out string msg);
            if (ok)
            {
                CurrentName = CalibrationProfileStore.SanitizeName(newName);
                calibration.ProfileName = CurrentName;
                Store.SetLastProfile(CurrentName);
            }
            Report(msg, !ok);
            Refresh();
            return ok;
        }

        /// <summary>First call arms the delete; a second call for the same profile within 5 s deletes it.</summary>
        public bool RequestDelete(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (pendingDelete != name || Time.unscaledTime - pendingDeleteTime > 5f)
            {
                pendingDelete = name;
                pendingDeleteTime = Time.unscaledTime;
                Report("Press DELETE again within 5 s to delete '" + name + "'", true);
                return false;
            }
            pendingDelete = "";
            bool ok = Store.Delete(name, true, out string msg);
            if (ok && name == CurrentName)
            {
                CurrentName = "";
                Store.SetLastProfile("");
            }
            Report(msg, !ok);
            Refresh();
            return ok;
        }

        public bool Export()
        {
            if (string.IsNullOrEmpty(CurrentName)) { Report("Save the profile before exporting", true); return false; }
            bool ok = Store.Export(CurrentName, null, out string msg);
            Report(msg, !ok);
            return ok;
        }

        /// <summary>Imports every *.json found in the Import folder (each under a unique name; nothing is overwritten).</summary>
        public int ImportAll()
        {
            System.IO.Directory.CreateDirectory(Store.ImportDirectory);
            int n = 0;
            var notes = new List<string>();
            foreach (var f in System.IO.Directory.GetFiles(Store.ImportDirectory, "*.json"))
            {
                if (Store.Import(f, out _, out string msg))
                {
                    n++;
                    string done = Path.Combine(Store.ImportDirectory, "imported");
                    System.IO.Directory.CreateDirectory(done);
                    string target = Path.Combine(done, Path.GetFileName(f));
                    if (File.Exists(target)) target += "." + System.DateTime.Now.ToString("yyyyMMdd_HHmmss");
                    File.Move(f, target);
                }
                notes.Add(msg);
            }
            Report(n > 0 ? "Imported " + n + " profile(s): " + string.Join("; ", notes) : "No *.json files in " + Store.ImportDirectory, n == 0);
            Refresh();
            return n;
        }

        public string NextProfile(string current, int step)
        {
            Refresh();
            if (Profiles.Count == 0) return "";
            int i = Profiles.IndexOf(current);
            i = i < 0 ? 0 : (i + step + Profiles.Count) % Profiles.Count;
            return Profiles[i];
        }
    }
}
