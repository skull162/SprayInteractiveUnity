using System;
using System.Collections.Generic;
using UnityEngine;
using Graffiti.PSMove;
using Graffiti.Tracking;

namespace Graffiti.Calibration
{
    public enum CoverageClass
    {
        /// <summary>Gray: not tested.</summary>
        Untested,
        /// <summary>Green: valid and stable.</summary>
        Good,
        /// <summary>Yellow: unstable / high jitter / old samples.</summary>
        Unstable,
        /// <summary>Red: tracking lost or invalid.</summary>
        Lost
    }

    [Serializable]
    public class CoverageThresholds
    {
        [Range(1, 500)] public int minSamples = 15;
        [Tooltip("Invalid / lost frame ratio above which a cell is red.")]
        [Range(0f, 1f)] public float maxInvalidRatio = 0.2f;
        [Tooltip("Dropouts (valid -> lost transitions) above which a cell is red.")]
        [Range(1, 50)] public int maxDropouts = 2;
        [Range(0.1f, 20f)] public float maxPositionJitterMm = 2f;
        [Range(0.01f, 5f)] public float maxOrientationJitterDeg = 0.35f;
        [Range(5f, 500f)] public float maxMeanSampleAgeMs = 60f;
    }

    /// <summary>Statistics of one canvas region. Tracking quality only: physical hit accuracy is kept separately.</summary>
    [Serializable]
    public class CoverageCell
    {
        public int validSamples;
        public int invalidFrames;
        public int dropouts;
        public double posJitterSq;
        public double oriJitterSq;
        public int jitterCount;
        public double ageSum;
        public double distanceSum;
        public float minDistance = float.MaxValue;
        public float maxDistance;
        /// <summary>Physical hit error of a validation target in this cell (mm), -1 = none measured.</summary>
        public float hitErrorMm = -1f;

        public float InvalidRatio => validSamples + invalidFrames == 0 ? 0f : invalidFrames / (float)(validSamples + invalidFrames);
        public float PositionJitterMm => jitterCount == 0 ? 0f : (float)Math.Sqrt(posJitterSq / jitterCount) * 1000f;
        public float OrientationJitterDeg => jitterCount == 0 ? 0f : (float)Math.Sqrt(oriJitterSq / jitterCount);
        public float MeanAgeMs => validSamples == 0 ? 0f : (float)(ageSum / validSamples);
        public float MeanDistance => validSamples == 0 ? 0f : (float)(distanceSum / validSamples);
    }

    /// <summary>Pure coverage grid (unit-testable): accumulate per-frame tracking samples into canvas regions.</summary>
    public class CoverageGrid
    {
        public readonly int nx, ny;
        public readonly CoverageCell[] cells;
        public int LastCell { get; private set; } = -1;
        bool wasValid;
        int history;
        Vector3 p1, p2;
        Quaternion q1, q2;

        public CoverageGrid(int nx, int ny)
        {
            this.nx = Mathf.Max(1, nx);
            this.ny = Mathf.Max(1, ny);
            cells = new CoverageCell[this.nx * this.ny];
            for (int i = 0; i < cells.Length; i++) cells[i] = new CoverageCell();
        }

        public int CellAt(Vector2 uv)
        {
            if (!(uv.x >= 0f && uv.x <= 1f && uv.y >= 0f && uv.y <= 1f)) return -1;
            int x = Mathf.Min(nx - 1, (int)(uv.x * nx));
            int y = Mathf.Min(ny - 1, (int)(uv.y * ny));
            return y * nx + x;
        }

        public Vector2 CellCentreUv(int i) => new Vector2((i % nx + 0.5f) / nx, (i / nx + 0.5f) / ny);

        /// <summary>
        /// Valid sample: raw position / rotation, aim UV on the canvas, sample age and spray distance.
        /// Jitter = RMS of the second difference / sqrt(6) (removes steady motion; equals the noise RMS).
        /// </summary>
        public void AddValid(Vector2 uv, Vector3 rawPosition, Quaternion rawRotation, float ageMs, float distance)
        {
            int c = CellAt(uv);
            if (c >= 0)
            {
                var cell = cells[c];
                cell.validSamples++;
                cell.ageSum += ageMs;
                cell.distanceSum += distance;
                cell.minDistance = Mathf.Min(cell.minDistance, distance);
                cell.maxDistance = Mathf.Max(cell.maxDistance, distance);
                if (history >= 2)
                {
                    Vector3 a = rawPosition - 2f * p1 + p2;
                    cell.posJitterSq += a.sqrMagnitude / 6.0;
                    float w1 = CanvasPose.AngleBetween(q2, q1), w2 = CanvasPose.AngleBetween(q1, rawRotation);
                    float da = w2 - w1;
                    cell.oriJitterSq += da * da / 6.0;
                    cell.jitterCount++;
                }
                LastCell = c;
            }
            p2 = p1;
            q2 = q1;
            p1 = rawPosition;
            q1 = rawRotation;
            history = Mathf.Min(history + 1, 2);
            wasValid = true;
        }

        /// <summary>Invalid frame (tracking lost / stale). Attributed to the last region aimed at.</summary>
        public void AddInvalid()
        {
            history = 0;
            if (LastCell < 0) return;
            var cell = cells[LastCell];
            cell.invalidFrames++;
            if (wasValid) cell.dropouts++;
            wasValid = false;
        }

        public CoverageClass Classify(int i, CoverageThresholds t)
        {
            var c = cells[i];
            if (c.validSamples + c.invalidFrames < t.minSamples) return CoverageClass.Untested;
            if (c.InvalidRatio > t.maxInvalidRatio || c.dropouts > t.maxDropouts) return CoverageClass.Lost;
            if (c.PositionJitterMm > t.maxPositionJitterMm || c.OrientationJitterDeg > t.maxOrientationJitterDeg || c.MeanAgeMs > t.maxMeanSampleAgeMs)
                return CoverageClass.Unstable;
            return CoverageClass.Good;
        }

        public void Clear()
        {
            for (int i = 0; i < cells.Length; i++) cells[i] = new CoverageCell();
            LastCell = -1;
            history = 0;
            wasValid = false;
        }
    }

    /// <summary>
    /// Canvas coverage test (extends the V0.3 tracking-volume coverage): records, per canvas region, tracking
    /// validity, dropouts, position / orientation jitter, sample age and controller distance while the operator
    /// sweeps the nozzle over the canvas. Heatmap: green good, yellow unstable, red lost, gray untested. Validation
    /// target errors are attached separately so coverage problems are not confused with calibration errors.
    /// Runs only while recording; the heatmap is diagnostic geometry, never paint.
    /// </summary>
    [DefaultExecutionOrder(40)]
    public class CanvasCoverageDiagnostics : MonoBehaviour
    {
        public CalibrationManager calibration;
        public GraffitiManager manager;
        public Material cellMaterial;
        [Range(1, 32)] public int columns = 9;
        [Range(1, 32)] public int rows = 5;
        public CoverageThresholds thresholds = new CoverageThresholds();
        public bool recording;
        public bool showHeatmap;
        [Range(0.05f, 1f)] public float heatmapAlpha = 0.38f;

        public CoverageGrid Grid { get; private set; }
        long lastSampleTimestamp;
        readonly List<Renderer> quads = new List<Renderer>();
        MaterialPropertyBlock block;
        int builtRevision = -1;
        Transform quadRoot;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        public static Color ColorOf(CoverageClass c)
        {
            switch (c)
            {
                case CoverageClass.Good: return new Color(0.15f, 0.9f, 0.35f);
                case CoverageClass.Unstable: return new Color(1f, 0.85f, 0.1f);
                case CoverageClass.Lost: return new Color(1f, 0.15f, 0.15f);
                default: return new Color(0.5f, 0.5f, 0.55f);
            }
        }

        void Awake()
        {
            if (manager == null) manager = GraffitiManager.Instance;
            Grid = new CoverageGrid(columns, rows);
            block = new MaterialPropertyBlock();
        }

        public void ResetGrid()
        {
            Grid = new CoverageGrid(columns, rows);
            builtRevision = -1;
        }

        public void SetRecording(bool on)
        {
            recording = on;
            if (on) showHeatmap = true;
        }

        void Update()
        {
            if (Grid.nx != columns || Grid.ny != rows) ResetGrid();
            if (recording && calibration != null) Sample();
            UpdateHeatmap();
        }

        void Sample()
        {
            var p = calibration.provider;
            var c = calibration.connection;
            var canvas = calibration.canvas;
            if (p == null || c == null || canvas == null) return;
            bool fresh = c.HasSnapshot && c.Snapshot.sampleTimestamp != lastSampleTimestamp;
            if (c.HasSnapshot) lastSampleTimestamp = c.Snapshot.sampleTimestamp;
            if (p.State == SixDoFTrackingState.FullyTracked && p.HasRawPose)
            {
                if (!fresh) return; // same tracker sample: no new information
                p.nozzle.Compute(p.RawPosition, p.RawRotation, out var np, out _, out var nd);
                if (canvas.IntersectRay(np, nd, out var hit) && hit.inside)
                    Grid.AddValid(hit.uv, p.RawPosition, p.RawRotation, c.SampleAgeMs, hit.distance);
            }
            else if (p.State != SixDoFTrackingState.Disconnected || Grid.LastCell >= 0)
            {
                Grid.AddInvalid();
            }
        }

        /// <summary>Attaches validation errors (physical accuracy) to the cells containing the targets.</summary>
        public void AttachValidation(ValidationReport rep)
        {
            if (rep == null) return;
            foreach (var e in rep.entries)
            {
                int i = Grid.CellAt(e.expectedUv);
                if (i >= 0 && e.hit) Grid.cells[i].hitErrorMm = Mathf.Max(Grid.cells[i].hitErrorMm, e.totalErrorMm);
            }
        }

        public string Summary()
        {
            int good = 0, unstable = 0, lost = 0, untested = 0, drops = 0;
            float worstJitter = 0f, worstAge = 0f, minD = float.MaxValue, maxD = 0f, worstHit = -1f;
            for (int i = 0; i < Grid.cells.Length; i++)
            {
                var cell = Grid.cells[i];
                switch (Grid.Classify(i, thresholds))
                {
                    case CoverageClass.Good: good++; break;
                    case CoverageClass.Unstable: unstable++; break;
                    case CoverageClass.Lost: lost++; break;
                    default: untested++; break;
                }
                drops += cell.dropouts;
                worstJitter = Mathf.Max(worstJitter, cell.PositionJitterMm);
                worstAge = Mathf.Max(worstAge, cell.MeanAgeMs);
                if (cell.validSamples > 0)
                {
                    minD = Mathf.Min(minD, cell.minDistance);
                    maxD = Mathf.Max(maxD, cell.maxDistance);
                }
                worstHit = Mathf.Max(worstHit, cell.hitErrorMm);
            }
            string s = $"{Grid.nx}×{Grid.ny}: {good} good, {unstable} unstable, {lost} lost, {untested} untested; {drops} dropout(s), worst jitter {worstJitter:F1} mm, worst age {worstAge:F0} ms";
            if (maxD > 0f) s += $", distance {minD:F2}–{maxD:F2} m";
            if (worstHit >= 0f) s += $"; calibration error (validation) max {worstHit:F0} mm";
            if (recording) s += "  [recording]";
            return s;
        }

        void UpdateHeatmap()
        {
            var canvas = calibration != null ? calibration.canvas : null;
            bool visible = showHeatmap && canvas != null && (manager == null || manager.UIVisible);
            if (quadRoot != null && quadRoot.gameObject.activeSelf != visible) quadRoot.gameObject.SetActive(visible);
            if (!visible) return;
            if (builtRevision != canvas.Revision || quads.Count != Grid.cells.Length) BuildQuads(canvas);
            for (int i = 0; i < quads.Count; i++)
            {
                var col = ColorOf(Grid.Classify(i, thresholds));
                col.a = Grid.Classify(i, thresholds) == CoverageClass.Untested ? heatmapAlpha * 0.5f : heatmapAlpha;
                quads[i].GetPropertyBlock(block);
                block.SetColor(BaseColorId, col);
                quads[i].SetPropertyBlock(block);
            }
        }

        void BuildQuads(PhysicalCanvasDefinition canvas)
        {
            if (quadRoot == null)
            {
                quadRoot = new GameObject("Coverage Heatmap").transform;
                quadRoot.SetParent(transform, false);
            }
            foreach (var q in quads) if (q != null) Destroy(q.gameObject);
            quads.Clear();
            float cw = canvas.widthMeters / Grid.nx, ch = canvas.heightMeters / Grid.ny;
            for (int i = 0; i < Grid.cells.Length; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                go.name = "Cell " + (i % Grid.nx) + "," + (i / Grid.nx);
                Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(quadRoot, false);
                go.transform.SetPositionAndRotation(canvas.UvToWorld(Grid.CellCentreUv(i), 0.006f), canvas.Orientation);
                go.transform.localScale = new Vector3(cw * 0.96f, ch * 0.96f, 1f);
                var r = go.GetComponent<Renderer>();
                r.sharedMaterial = cellMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                quads.Add(r);
            }
            builtRevision = canvas.Revision;
        }
    }
}
