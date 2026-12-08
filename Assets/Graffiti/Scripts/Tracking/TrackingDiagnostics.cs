using System.IO;
using System.Text;
using UnityEngine;
using Graffiti.PSMove;

namespace Graffiti.Tracking
{
    /// <summary>
    /// Tracking quality and coverage diagnostics for the 6DoF provider:
    /// valid/invalid sample counts, dropouts, last loss, position/rotation jitter (local estimate, not a
    /// hardware confidence value), a bounded trajectory (ring buffer, colour = validity) and a voxel coverage
    /// test over a configurable physical volume. Tracker frusta are drawn only from API-reported tracker data.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class TrackingDiagnostics : MonoBehaviour
    {
        public PSMove6DoFInputProvider provider;
        public PSMoveConnectionManager connection;
        public Material lineMaterial;
        public Material voxelMaterial;
        public bool showTrajectory = true;
        [Tooltip("Ring buffer size (samples). Memory is fixed; old samples are overwritten.")]
        [Range(64, 8192)] public int trajectoryCapacity = 2048;
        [Tooltip("Seconds between trajectory samples.")]
        [Range(0.005f, 0.2f)] public float trajectoryInterval = 0.02f;

        [Header("Coverage test volume (tracking space, metres)")]
        public Vector3 coverageCenter = new Vector3(0f, 1.3f, 1.2f);
        public Vector3 coverageSize = new Vector3(2.4f, 1.6f, 1.6f);
        [Range(0.05f, 0.5f)] public float voxelSize = 0.2f;

        // Statistics
        public long ValidSamples { get; private set; }
        public long InvalidSamples { get; private set; }
        public int Dropouts { get; private set; }
        public float LastLossTime { get; private set; } = -1f;
        /// <summary>RMS distance (mm) of recent filtered-off positions from their mean (local estimate).</summary>
        public float PositionJitterMm { get; private set; }
        public float RotationJitterDeg { get; private set; }
        /// <summary>0..1 local quality estimate from validity ratio and jitter (NOT hardware-reported confidence).</summary>
        public float LocalQualityEstimate { get; private set; }
        public bool CoverageRunning { get; private set; }
        public int CoverageVisitedVoxels { get; private set; }
        public int CoverageValidVoxels { get; private set; }

        // Trajectory ring buffer
        Vector3[] trajPos;
        bool[] trajValid;
        int trajHead, trajCount;
        float nextTrajTime;
        Mesh trajMesh;
        Vector3[] meshVerts;
        Color32[] meshColors;
        int[] meshIndices;
        GameObject trajObject;
        bool trajDirty;

        // Jitter window
        const int JitterWindow = 30;
        readonly Vector3[] jitterPos = new Vector3[JitterWindow];
        readonly Quaternion[] jitterRot = new Quaternion[JitterWindow];
        int jitterCount, jitterHead;
        bool lastValid;
        long lastSequence = -1;

        // Coverage
        int nx, ny, nz;
        int[] voxValid, voxInvalid;
        Transform voxelRoot;
        Renderer[] voxelRenderers;
        MaterialPropertyBlock block;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        GameObject trackerRoot;
        int trackerInfoVersion = -1;

        void Awake()
        {
            block = new MaterialPropertyBlock();
            AllocateTrajectory();
        }

        void AllocateTrajectory()
        {
            trajPos = new Vector3[trajectoryCapacity];
            trajValid = new bool[trajectoryCapacity];
            meshVerts = new Vector3[trajectoryCapacity];
            meshColors = new Color32[trajectoryCapacity];
            meshIndices = new int[(trajectoryCapacity - 1) * 2];
            trajMesh = new Mesh { name = "TrackingTrajectory", hideFlags = HideFlags.DontSave };
            trajMesh.MarkDynamic();
            trajObject = new GameObject("TrackingTrajectory");
            trajObject.transform.SetParent(transform, false);
            trajObject.AddComponent<MeshFilter>().sharedMesh = trajMesh;
            var mr = trajObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial = lineMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        public void ClearTrajectory()
        {
            trajHead = trajCount = 0;
            trajDirty = true;
        }

        public void ResetStatistics()
        {
            ValidSamples = InvalidSamples = 0;
            Dropouts = 0;
            LastLossTime = -1f;
            jitterCount = 0;
        }

        void Update()
        {
            if (provider == null) return;
            bool valid = provider.State == SixDoFTrackingState.FullyTracked;
            bool streaming = provider.State != SixDoFTrackingState.Disconnected;

            // Count samples, not frames: only when the backend delivered a new sequence number.
            if (connection != null && connection.HasSnapshot && streaming)
            {
                long seq = connection.Snapshot.sequence;
                if (seq != lastSequence)
                {
                    lastSequence = seq;
                    if (valid) ValidSamples++;
                    else InvalidSamples++;
                }
            }
            if (lastValid && !valid)
            {
                Dropouts++;
                LastLossTime = Time.unscaledTime;
            }
            lastValid = valid;

            if (valid && provider.HasRawPose)
            {
                jitterPos[jitterHead] = provider.RawPosition;
                jitterRot[jitterHead] = provider.RawRotation;
                jitterHead = (jitterHead + 1) % JitterWindow;
                jitterCount = Mathf.Min(jitterCount + 1, JitterWindow);
                ComputeJitter();
            }
            else jitterCount = 0;

            long total = ValidSamples + InvalidSamples;
            float validity = total > 0 ? ValidSamples / (float)total : 0f;
            LocalQualityEstimate = valid ? validity * Mathf.Clamp01(1f - PositionJitterMm / 10f) : 0f;

            if (Time.unscaledTime >= nextTrajTime && (provider.HasRawPose || (!valid && streaming && trajCount > 0)))
            {
                nextTrajTime = Time.unscaledTime + trajectoryInterval;
                Vector3 p = provider.HasRawPose ? provider.RawPosition : trajPos[(trajHead - 1 + trajectoryCapacity) % trajectoryCapacity];
                trajPos[trajHead] = p;
                trajValid[trajHead] = valid;
                trajHead = (trajHead + 1) % trajectoryCapacity;
                trajCount = Mathf.Min(trajCount + 1, trajectoryCapacity);
                trajDirty = true;
            }

            if (CoverageRunning && provider.trackingSpace != null && (provider.HasRawPose || (!valid && streaming)))
                RecordCoverage(valid);

            trajObject.SetActive(showTrajectory && (provider.manager == null || provider.manager.UIVisible));
            if (trajDirty && trajObject.activeSelf) RebuildTrajectoryMesh();
            UpdateTrackerFrusta();
        }

        void ComputeJitter()
        {
            if (jitterCount < 5)
            {
                PositionJitterMm = 0f;
                RotationJitterDeg = 0f;
                return;
            }
            Vector3 mean = Vector3.zero;
            for (int i = 0; i < jitterCount; i++) mean += jitterPos[i];
            mean /= jitterCount;
            float sum = 0f, rotSum = 0f;
            Quaternion refRot = jitterRot[(jitterHead - 1 + JitterWindow) % JitterWindow];
            for (int i = 0; i < jitterCount; i++)
            {
                sum += (jitterPos[i] - mean).sqrMagnitude;
                float a = Quaternion.Angle(jitterRot[i], refRot);
                rotSum += a * a;
            }
            // Includes intentional motion; meaningful when the controller is held still.
            PositionJitterMm = Mathf.Sqrt(sum / jitterCount) * 1000f;
            RotationJitterDeg = Mathf.Sqrt(rotSum / jitterCount);
        }

        void RebuildTrajectoryMesh()
        {
            trajDirty = false;
            int n = trajCount;
            int start = (trajHead - n + trajectoryCapacity) % trajectoryCapacity;
            for (int i = 0; i < n; i++)
            {
                int k = (start + i) % trajectoryCapacity;
                meshVerts[i] = trajPos[k];
                meshColors[i] = trajValid[k] ? new Color32(60, 230, 110, 255) : new Color32(255, 60, 60, 255);
            }
            for (int i = n; i < trajectoryCapacity; i++)
            {
                meshVerts[i] = n > 0 ? meshVerts[n - 1] : Vector3.zero;
                meshColors[i] = new Color32(0, 0, 0, 0);
            }
            int idx = 0;
            for (int i = 0; i < trajectoryCapacity - 1; i++)
            {
                meshIndices[idx++] = i;
                meshIndices[idx++] = i + 1 < n ? i + 1 : i;
            }
            trajMesh.vertices = meshVerts;
            trajMesh.colors32 = meshColors;
            trajMesh.SetIndices(meshIndices, MeshTopology.Lines, 0, false);
            trajMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1000f);
        }

        // ---------------------------------------------------------------------------------------------
        // Coverage test
        // ---------------------------------------------------------------------------------------------

        public void StartCoverage()
        {
            nx = Mathf.Max(1, Mathf.CeilToInt(coverageSize.x / voxelSize));
            ny = Mathf.Max(1, Mathf.CeilToInt(coverageSize.y / voxelSize));
            nz = Mathf.Max(1, Mathf.CeilToInt(coverageSize.z / voxelSize));
            voxValid = new int[nx * ny * nz];
            voxInvalid = new int[nx * ny * nz];
            BuildVoxels();
            CoverageVisitedVoxels = CoverageValidVoxels = 0;
            CoverageRunning = true;
        }

        public void StopCoverage()
        {
            CoverageRunning = false;
        }

        Vector3 lastCoverageLocal;

        void RecordCoverage(bool valid)
        {
            var ts = provider.trackingSpace;
            Vector3 local = valid ? ts.WorldToLocalPoint(provider.RawPosition) : lastCoverageLocal;
            if (valid) lastCoverageLocal = local;
            Vector3 rel = local - (coverageCenter - coverageSize * 0.5f);
            int ix = Mathf.FloorToInt(rel.x / voxelSize), iy = Mathf.FloorToInt(rel.y / voxelSize), iz = Mathf.FloorToInt(rel.z / voxelSize);
            if (ix < 0 || iy < 0 || iz < 0 || ix >= nx || iy >= ny || iz >= nz) return;
            int i = (iz * ny + iy) * nx + ix;
            bool first = voxValid[i] == 0 && voxInvalid[i] == 0;
            bool firstValid = valid && voxValid[i] == 0;
            if (valid) voxValid[i]++;
            else voxInvalid[i]++;
            if (first) CoverageVisitedVoxels++;
            if (firstValid) CoverageValidVoxels++;
            if (voxelRenderers != null && voxelRenderers[i] != null)
            {
                float ratio = voxValid[i] / (float)(voxValid[i] + voxInvalid[i]);
                voxelRenderers[i].GetPropertyBlock(block);
                block.SetColor(BaseColorId, Color.Lerp(new Color(1f, 0.15f, 0.15f, 0.5f), new Color(0.15f, 1f, 0.35f, 0.35f), ratio));
                voxelRenderers[i].SetPropertyBlock(block);
                voxelRenderers[i].enabled = true;
            }
        }

        void BuildVoxels()
        {
            if (voxelRoot != null) Destroy(voxelRoot.gameObject);
            voxelRoot = new GameObject("CoverageVoxels").transform;
            voxelRoot.SetParent(provider.trackingSpace.transform, false);
            voxelRenderers = new Renderer[nx * ny * nz];
            Vector3 min = coverageCenter - coverageSize * 0.5f + Vector3.one * (voxelSize * 0.5f);
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(voxelRoot, false);
                go.transform.localPosition = min + new Vector3(x, y, z) * voxelSize;
                go.transform.localScale = Vector3.one * voxelSize * 0.9f;
                var r = go.GetComponent<Renderer>();
                if (voxelMaterial != null) r.sharedMaterial = voxelMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.enabled = false; // untested voxels are invisible
                voxelRenderers[(z * ny + y) * nx + x] = r;
            }
        }

        /// <summary>Writes the coverage grid as CSV (tracking-space voxel centres, valid/invalid sample counts).</summary>
        public string ExportCoverage()
        {
            if (voxValid == null) return null;
            var sb = new StringBuilder("x_m,y_m,z_m,valid_samples,invalid_samples\n");
            Vector3 min = coverageCenter - coverageSize * 0.5f + Vector3.one * (voxelSize * 0.5f);
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                int i = (z * ny + y) * nx + x;
                if (voxValid[i] == 0 && voxInvalid[i] == 0) continue;
                Vector3 c = min + new Vector3(x, y, z) * voxelSize;
                sb.Append(c.x.ToString("F2")).Append(',').Append(c.y.ToString("F2")).Append(',').Append(c.z.ToString("F2")).Append(',')
                  .Append(voxValid[i]).Append(',').Append(voxInvalid[i]).Append('\n');
            }
            string dir = Path.Combine(Application.persistentDataPath, "Graffiti");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "tracking_coverage_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
            File.WriteAllText(path, sb.ToString());
            return path;
        }

        // ---------------------------------------------------------------------------------------------
        // Tracker frusta (only from API data)
        // ---------------------------------------------------------------------------------------------

        void UpdateTrackerFrusta()
        {
            if (connection == null || provider.trackingSpace == null) return;
            if (connection.Backend == null || connection.Backend.InfoVersion == trackerInfoVersion) return;
            trackerInfoVersion = connection.Backend.InfoVersion;
            if (trackerRoot != null) Destroy(trackerRoot);
            var trackers = connection.Info.trackers;
            if (trackers == null || trackers.Length == 0) return;
            trackerRoot = new GameObject("TrackerFrusta (API)");
            trackerRoot.transform.SetParent(provider.trackingSpace.transform, false);
            var ts = provider.trackingSpace;
            foreach (var t in trackers)
            {
                Vector3 pos = ts.SourceToLocalPosition(t.sourcePositionCm.x, t.sourcePositionCm.y, t.sourcePositionCm.z);
                Quaternion rot = TrackingSpace.SourceToLocalRotation(t.qw, t.qx, t.qy, t.qz, ts.axisConvention);
                float far = Mathf.Max(t.zFarCm * ts.unitScale, 0.5f);
                float hx = Mathf.Tan(t.hfovDegrees * 0.5f * Mathf.Deg2Rad) * far;
                float hy = Mathf.Tan(t.vfovDegrees * 0.5f * Mathf.Deg2Rad) * far;
                var go = new GameObject("Tracker " + t.id);
                go.transform.SetParent(trackerRoot.transform, false);
                go.transform.localPosition = pos;
                go.transform.localRotation = rot;
                var lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                // The tracker looks along its local -Z in the right-handed source frame, i.e. +Z after the mirror.
                Vector3 a = new Vector3(-hx, -hy, far), b = new Vector3(hx, -hy, far), c = new Vector3(hx, hy, far), d = new Vector3(-hx, hy, far);
                lr.positionCount = 10;
                lr.SetPositions(new[] { Vector3.zero, a, b, Vector3.zero, c, d, Vector3.zero, a, d, c });
                lr.startWidth = lr.endWidth = 0.005f;
                lr.startColor = lr.endColor = new Color(0.3f, 0.7f, 1f, 0.7f);
                if (lineMaterial != null) lr.sharedMaterial = lineMaterial;
            }
        }
    }
}
