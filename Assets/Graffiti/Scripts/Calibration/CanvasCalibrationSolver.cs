using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Graffiti.Calibration
{
    public enum CalibrationMethod
    {
        /// <summary>Mode A: display mapping with the mouse. NOT a physical registration.</summary>
        MouseAssisted,
        /// <summary>Mode B: nozzle / probe tip held at known physical points.</summary>
        PhysicalPoints,
        /// <summary>Mode C: tracked nozzle aimed at known targets from several positions.</summary>
        RayBased
    }

    public enum ObservationKind
    {
        Point,
        Ray,
        Validation
    }

    /// <summary>
    /// One robustly averaged measurement. All vectors are in the NORMALIZED TRACKING SPACE (TrackingSpace local:
    /// Unity axes, metres), never in world space, so a calibration stays valid when the scene layout changes.
    /// </summary>
    [Serializable]
    public class CalibrationObservation
    {
        public string kind = ObservationKind.Point.ToString();
        public int targetIndex;
        public string targetName = "";
        /// <summary>Target position as canvas UV (0..1, origin bottom-left).</summary>
        public Vector2 targetUv;
        /// <summary>Nozzle (probe tip) position, tracking-local metres.</summary>
        public Vector3 position;
        /// <summary>Nozzle spray direction, tracking-local unit vector.</summary>
        public Vector3 direction = Vector3.forward;
        /// <summary>Controller (bulb) position, tracking-local metres.</summary>
        public Vector3 controllerPosition;
        public int sampleCount;
        public int rejectedSamples;
        public float positionStdMm;
        public float angularStdDeg;
        public float captureSeconds;
        public bool rejectedAsOutlier;
        public float residualMm;

        public ObservationKind Kind => Enum.TryParse(kind, out ObservationKind k) ? k : ObservationKind.Point;

        public CalibrationObservation Clone() => (CalibrationObservation)MemberwiseClone();
    }

    [Serializable]
    public class SolverSettings
    {
        [Tooltip("Distance of the probe tip in front of the screen surface during point registration (m). Lets the " +
                 "operator use a spacer instead of touching a fragile LED / monitor surface.")]
        [Range(0f, 0.3f)] public float probeStandoff = 0.0f;
        [Tooltip("Measured points closer than this are duplicates (m).")]
        [Range(0.005f, 0.5f)] public float minPointSeparation = 0.05f;
        [Tooltip("Reject the calibration when the RMS residual exceeds this (mm).")]
        [Range(1f, 200f)] public float maxResidualRmsMm = 30f;
        [Tooltip("A point whose leave-one-out residual exceeds this is an outlier (mm).")]
        [Range(5f, 500f)] public float outlierThresholdMm = 40f;
        [Tooltip("Allowed relative difference between measured and configured canvas size.")]
        [Range(0.005f, 0.5f)] public float dimensionTolerance = 0.06f;
        [Tooltip("Ray calibration: reject when the predicted 1-sigma corner uncertainty exceeds this (mm).")]
        [Range(1f, 500f)] public float maxUncertaintyMm = 25f;
        [Tooltip("Ray calibration: minimum number of rays.")]
        [Range(4, 64)] public int minRays = 8;
        [Tooltip("Ray calibration: minimum spread of the ray origins (m). A single viewpoint makes depth unreliable.")]
        [Range(0f, 2f)] public float minOriginSpread = 0.25f;
        [Tooltip("Reject solutions whose canvas 'up' points downwards in tracking space (tracking +Y = up). This catches " +
                 "corner orders rotated by 180°, which fit just as well. Disable only for ceiling / floor canvases.")]
        public bool expectUpright = true;

        public void Validate()
        {
            probeStandoff = Mathf.Clamp(probeStandoff, 0f, 0.3f);
            minPointSeparation = Mathf.Clamp(minPointSeparation, 0.005f, 0.5f);
            maxResidualRmsMm = Mathf.Clamp(maxResidualRmsMm, 1f, 200f);
            outlierThresholdMm = Mathf.Clamp(outlierThresholdMm, 5f, 500f);
            dimensionTolerance = Mathf.Clamp(dimensionTolerance, 0.005f, 0.5f);
            maxUncertaintyMm = Mathf.Clamp(maxUncertaintyMm, 1f, 500f);
            minRays = Mathf.Clamp(minRays, 4, 64);
            minOriginSpread = Mathf.Clamp(minOriginSpread, 0f, 2f);
        }
    }

    public enum CalibrationIssue
    {
        None,
        InvalidDimensions,
        InsufficientObservations,
        DuplicatePoints,
        InsufficientSeparation,
        CollinearTargets,
        IncorrectCornerOrder,
        MirroredCoordinates,
        ReversedNormal,
        DimensionMismatch,
        ExcessiveResidual,
        DegenerateConfiguration,
        AmbiguousSolution,
        HighUncertainty,
        SolverFailed
    }

    public class CalibrationResult
    {
        public bool success;
        public CalibrationIssue issue;
        public string message = "";
        public readonly List<string> warnings = new List<string>();
        public CalibrationMethod method;
        /// <summary>Canvas pose in the normalized tracking space.</summary>
        public CanvasPose canvasInTracking = CanvasPose.Identity;
        public float rmsResidualMm = float.NaN;
        public float maxResidualMm = float.NaN;
        public int usedObservations;
        public int rejectedObservations;
        /// <summary>Measured / configured size (1 = matches).</summary>
        public float measuredScale = float.NaN;
        /// <summary>Predicted 1-sigma position uncertainty at the worst canvas corner (mm).</summary>
        public float uncertaintyMm = float.NaN;
        /// <summary>Predicted 1-sigma rotation uncertainty (degrees).</summary>
        public float uncertaintyDeg = float.NaN;
        public float conditionNumber = float.NaN;
        public int iterations;

        public string Summary()
        {
            var sb = new StringBuilder();
            sb.Append(success ? "OK" : "FAILED (" + issue + ")");
            if (!string.IsNullOrEmpty(message)) sb.Append(": ").Append(message);
            if (!float.IsNaN(rmsResidualMm)) sb.AppendFormat("  residual RMS {0:F1} mm, max {1:F1} mm", rmsResidualMm, maxResidualMm);
            if (!float.IsNaN(uncertaintyMm)) sb.AppendFormat("  uncertainty ±{0:F1} mm / ±{1:F2}°", uncertaintyMm, uncertaintyDeg);
            sb.AppendFormat("  ({0} used, {1} rejected)", usedObservations, rejectedObservations);
            foreach (var w in warnings) sb.Append("\n  warning: ").Append(w);
            return sb.ToString();
        }

        public static CalibrationResult Fail(CalibrationMethod m, CalibrationIssue issue, string message)
        {
            return new CalibrationResult { success = false, method = m, issue = issue, message = message };
        }
    }

    /// <summary>
    /// Estimates the physical canvas pose in the normalized tracking space.
    ///
    /// Point registration (Mode B): known canvas points q_i = ((u-.5)W, (v-.5)H, -standoff) and measured probe tips p_i.
    ///   Weighted rigid fit (Horn) -> R, t with orthogonal axes and the KNOWN size (no scale is fitted); leave-one-out
    ///   outlier rejection; checks for duplicates, separation, collinearity, corner order / mirroring (alternative
    ///   labelings fit much better), reversed normal (probe on the back side) and size mismatch.
    ///
    /// Ray calibration (Mode C): known target points q_i on the surface and rays (o_k, d_k) aimed at them.
    ///   Minimises sum |(I - d d^T)(R q + t - o)|^2 with Levenberg-Marquardt over 6 pose parameters, initialised from
    ///   triangulated targets. Rejects too few rays, a single viewpoint, collinear targets, ill-conditioned normal
    ///   equations and ambiguous solutions (another start converges to a different pose with similar cost), and reports
    ///   the predicted uncertainty from the covariance sigma^2 (J^T J)^-1.
    ///
    /// No arbitrary offsets or nonlinear warps are ever applied: the result is a single rigid transform.
    /// </summary>
    public static class CanvasCalibrationSolver
    {
        public static Vector3 ModelPoint(Vector2 uv, float width, float height, float z = 0f)
        {
            return new Vector3((uv.x - 0.5f) * width, (uv.y - 0.5f) * height, z);
        }

        public static bool DimensionsValid(float width, float height, out string why)
        {
            why = "";
            if (!(width >= 0.05f && width <= 50f) || !(height >= 0.05f && height <= 50f))
            {
                why = $"canvas size {width:F3} x {height:F3} m is outside 0.05 .. 50 m";
                return false;
            }
            return true;
        }

        // ---------------------------------------------------------------------------------------------
        // Mode B: point registration
        // ---------------------------------------------------------------------------------------------

        public static CalibrationResult SolvePoints(IList<CalibrationObservation> observations, float width, float height, SolverSettings s)
        {
            const CalibrationMethod M = CalibrationMethod.PhysicalPoints;
            if (!DimensionsValid(width, height, out string why)) return CalibrationResult.Fail(M, CalibrationIssue.InvalidDimensions, why);
            var obs = new List<CalibrationObservation>();
            foreach (var o in observations)
            {
                if (o == null || o.Kind != ObservationKind.Point || !CalibrationMath.IsFinite(o.position)) continue;
                o.rejectedAsOutlier = false;
                obs.Add(o);
            }
            if (obs.Count < 3)
                return CalibrationResult.Fail(M, CalibrationIssue.InsufficientObservations, $"{obs.Count} point(s) captured; at least 3 (recommended 5) are needed");

            float minDim = Mathf.Min(width, height);
            for (int i = 0; i < obs.Count; i++)
            {
                for (int j = i + 1; j < obs.Count; j++)
                {
                    if (obs[i].targetIndex == obs[j].targetIndex)
                        return CalibrationResult.Fail(M, CalibrationIssue.DuplicatePoints, $"target {obs[i].targetName} was captured twice");
                    float d = Vector3.Distance(obs[i].position, obs[j].position);
                    if (d < s.minPointSeparation)
                        return CalibrationResult.Fail(M, CalibrationIssue.DuplicatePoints,
                            $"{obs[i].targetName} and {obs[j].targetName} were measured {d * 1000f:F0} mm apart (same position captured twice?)");
                }
            }

            var model = new List<Vector3>();
            foreach (var o in obs) model.Add(ModelPoint(o.targetUv, width, height, -s.probeStandoff));
            if (!NonCollinear(model, 0.1f * minDim))
                return CalibrationResult.Fail(M, CalibrationIssue.CollinearTargets, "the targets lie (almost) on one line; use corners of the canvas");

            float measuredSpread = Spread(Positions(obs)), modelSpread = Spread(model);
            if (measuredSpread < 0.25f * modelSpread)
                return CalibrationResult.Fail(M, CalibrationIssue.InsufficientSeparation,
                    $"measured points span {measuredSpread * 1000f:F0} mm but the targets span {modelSpread * 1000f:F0} mm (tracking frozen or wrong unit scale?)");

            // Labeling checks (needs all four corners).
            var labelIssue = CheckCornerLabeling(obs, model, width, height, out string labelMsg);
            if (labelIssue != CalibrationIssue.None) return CalibrationResult.Fail(M, labelIssue, labelMsg);

            // Leave-one-out outlier rejection (keeps >= 4 points).
            var active = new List<int>();
            for (int i = 0; i < obs.Count; i++) active.Add(i);
            float outlierM = s.outlierThresholdMm / 1000f;
            // Candidate = the point whose removal makes the REMAINING points most consistent (smallest fit RMS);
            // a removal that would leave the rest (nearly) collinear is never allowed (rotation about the line
            // would be undetermined).
            while (active.Count > 4)
            {
                int worst = -1;
                double worstRes = 0, worstFitRms = double.MaxValue;
                foreach (int skip in active)
                {
                    var mm = new List<Vector3>();
                    var pp = new List<Vector3>();
                    foreach (int i in active)
                    {
                        if (i == skip) continue;
                        mm.Add(model[i]);
                        pp.Add(obs[i].position);
                    }
                    if (!NonCollinear(mm, 0.1f * minDim)) continue;
                    if (!CalibrationMath.RigidFit(mm, pp, null, out var pose, out double rms)) continue;
                    if (rms < worstFitRms)
                    {
                        worstFitRms = rms;
                        worst = skip;
                        worstRes = (pose.CanvasToFrame(model[skip]) - obs[skip].position).magnitude;
                    }
                }
                if (worst < 0 || worstRes <= outlierM || worstFitRms > 0.5 * worstRes) break;
                obs[worst].rejectedAsOutlier = true;
                active.Remove(worst);
            }

            var mFit = new List<Vector3>();
            var pFit = new List<Vector3>();
            var wFit = new List<double>();
            foreach (int i in active)
            {
                mFit.Add(model[i]);
                pFit.Add(obs[i].position);
                // Inverse-variance weights from the capture spread (floor 1 mm so one perfect sample cannot dominate).
                double sd = Math.Max(obs[i].positionStdMm, 1.0);
                wFit.Add(1.0 / (sd * sd));
            }
            if (!CalibrationMath.RigidFit(mFit, pFit, wFit, out var final, out _))
                return CalibrationResult.Fail(M, CalibrationIssue.SolverFailed, "rigid fit failed");

            var r = new CalibrationResult { method = M, canvasInTracking = final, usedObservations = active.Count, rejectedObservations = obs.Count - active.Count };
            double ss = 0, max = 0;
            for (int i = 0; i < obs.Count; i++)
            {
                double e = (final.CanvasToFrame(model[i]) - obs[i].position).magnitude;
                obs[i].residualMm = (float)(e * 1000.0);
                if (obs[i].rejectedAsOutlier) continue;
                ss += e * e;
                max = Math.Max(max, e);
            }
            r.rmsResidualMm = (float)(Math.Sqrt(ss / active.Count) * 1000.0);
            r.maxResidualMm = (float)(max * 1000.0);
            for (int i = 0; i < obs.Count; i++)
                if (obs[i].rejectedAsOutlier) r.warnings.Add($"{obs[i].targetName} rejected as outlier (residual {obs[i].residualMm:F0} mm)");

            // Size check: average distance from the centroid, measured vs configured.
            r.measuredScale = Spread(pFit) / Mathf.Max(Spread(mFit), 1e-6f);
            if (Mathf.Abs(r.measuredScale - 1f) > s.dimensionTolerance)
                return Reject(r, CalibrationIssue.DimensionMismatch,
                    $"the measured canvas is {(r.measuredScale - 1f) * 100f:+0.0;-0.0}% of the configured {width:F3} x {height:F3} m - check the dimensions, probe standoff and tracking unit scale");

            // Normal check: the nozzle must point INTO the screen (+Z canvas) and the controller must be in front of it.
            float facing = 0f, front = 0f;
            foreach (int i in active)
            {
                facing += Vector3.Dot(final.FrameDirToCanvas(obs[i].direction), Vector3.forward);
                front += final.FrameToCanvas(obs[i].controllerPosition).z;
            }
            // For a flat target set a left/right (or top/bottom) swap equals a 180° turn of the canvas, so mirrored
            // captures fit perfectly but put the operator BEHIND the solved visible face. A tracking handedness error
            // looks the same. Distinct case: operator in front but nozzle pointing away = reversed normal / axis.
            if (front > 0f)
                return Reject(r, CalibrationIssue.MirroredCoordinates,
                    "the measured points only fit a canvas facing AWAY from the controller: left/right (or top/bottom) targets swapped, " +
                    "mirrored tracking axes (handedness) or a reversed surface normal - check the target order and the tracking axis convention");
            if (facing < 0f)
                return Reject(r, CalibrationIssue.ReversedNormal,
                    "the nozzle pointed away from the screen during capture (reversed surface normal / nozzle forward axis) - check the nozzle orientation");

            if (r.rmsResidualMm > s.maxResidualRmsMm)
                return Reject(r, CalibrationIssue.ExcessiveResidual, $"residual RMS {r.rmsResidualMm:F1} mm exceeds {s.maxResidualRmsMm:F0} mm");
            if (s.expectUpright && Vector3.Dot(final.rotation * Vector3.up, Vector3.up) < 0.3f)
                return Reject(r, CalibrationIssue.IncorrectCornerOrder, "the solved canvas is upside down or lying flat in tracking space - corners captured in the wrong order (rotated by 180°)?");
            if (active.Count == 3)
                r.warnings.Add("only 3 points: no redundancy, errors cannot be detected - capture all 5 targets");

            r.success = true;
            r.message = "canvas registered from " + active.Count + " points";
            return r;
        }

        static CalibrationResult Reject(CalibrationResult r, CalibrationIssue issue, string msg)
        {
            r.success = false;
            r.issue = issue;
            r.message = msg;
            return r;
        }

        /// <summary>
        /// With all four corners present: tries the 8 symmetries of the corner labels. When a relabeling fits much
        /// better than the given one, reports mirrored (left/right or top/bottom swapped) or wrong order.
        /// </summary>
        static CalibrationIssue CheckCornerLabeling(List<CalibrationObservation> obs, List<Vector3> model, float w, float h, out string msg)
        {
            msg = "";
            int[] corner = { -1, -1, -1, -1 }; // BL, BR, TR, TL
            for (int i = 0; i < obs.Count; i++)
            {
                int c = CornerIndex(obs[i].targetUv);
                if (c >= 0) corner[c] = i;
            }
            if (Array.IndexOf(corner, -1) >= 0) return CalibrationIssue.None;

            var meas = new List<Vector3>();
            var mdl = new List<Vector3>();
            for (int c = 0; c < 4; c++)
            {
                meas.Add(obs[corner[c]].position);
                mdl.Add(model[corner[c]]);
            }
            CalibrationMath.RigidFit(mdl, meas, null, out _, out double baseRms);

            // Corner permutations: (label c gets the measurement of corner perm[c]).
            int[][] perms =
            {
                new[] { 1, 0, 3, 2 }, // left/right swapped (mirrored)
                new[] { 3, 2, 1, 0 }, // top/bottom swapped (mirrored)
                new[] { 1, 2, 3, 0 }, // rotated order
                new[] { 3, 0, 1, 2 },
                new[] { 2, 3, 0, 1 }, // 180°
                new[] { 0, 3, 2, 1 }, // reversed winding
                new[] { 2, 1, 0, 3 }
            };
            string[] names = { "left/right swapped", "top/bottom swapped", "order rotated by one corner", "order rotated by one corner",
                               "order rotated by two corners", "corners in reverse order", "corners in reverse order" };
            double bestRms = baseRms;
            int bestPerm = -1;
            for (int p = 0; p < perms.Length; p++)
            {
                var pm = new List<Vector3>();
                for (int c = 0; c < 4; c++) pm.Add(meas[perms[p][c]]);
                if (!CalibrationMath.RigidFit(mdl, pm, null, out _, out double rms)) continue;
                if (rms < bestRms)
                {
                    bestRms = rms;
                    bestPerm = p;
                }
            }
            float tol = 0.02f * Mathf.Min(w, h);
            if (bestPerm < 0 || baseRms < Math.Max(tol, 3.0 * bestRms)) return CalibrationIssue.None;
            msg = $"corner measurements fit {baseRms * 1000:F0} mm as labelled but {bestRms * 1000:F0} mm with {names[bestPerm]}";
            return bestPerm <= 1 ? CalibrationIssue.MirroredCoordinates : CalibrationIssue.IncorrectCornerOrder;
        }

        public static int CornerIndex(Vector2 uv)
        {
            bool l = uv.x < 0.25f, r = uv.x > 0.75f, b = uv.y < 0.25f, t = uv.y > 0.75f;
            if (l && b) return 0;
            if (r && b) return 1;
            if (r && t) return 2;
            if (l && t) return 3;
            return -1;
        }

        // ---------------------------------------------------------------------------------------------
        // Mode C: ray-based calibration
        // ---------------------------------------------------------------------------------------------

        public static CalibrationResult SolveRays(IList<CalibrationObservation> observations, float width, float height, SolverSettings s, CanvasPose? initialGuess = null)
        {
            const CalibrationMethod M = CalibrationMethod.RayBased;
            if (!DimensionsValid(width, height, out string why)) return CalibrationResult.Fail(M, CalibrationIssue.InvalidDimensions, why);
            var rays = new List<CalibrationObservation>();
            foreach (var o in observations)
            {
                if (o == null || o.Kind != ObservationKind.Ray || !CalibrationMath.IsFinite(o.position) || !CalibrationMath.IsFinite(o.direction) || o.direction.sqrMagnitude < 1e-6f) continue;
                o.rejectedAsOutlier = false;
                rays.Add(o);
            }
            if (rays.Count < s.minRays)
                return CalibrationResult.Fail(M, CalibrationIssue.InsufficientObservations, $"{rays.Count} ray(s); at least {s.minRays} are needed");

            var targets = new Dictionary<int, Vector3>();
            foreach (var o in rays) targets[o.targetIndex] = ModelPoint(o.targetUv, width, height);
            if (targets.Count < 3)
                return CalibrationResult.Fail(M, CalibrationIssue.InsufficientObservations, $"rays at {targets.Count} target(s); at least 3 non-collinear targets are needed");
            if (!NonCollinear(new List<Vector3>(targets.Values), 0.1f * Mathf.Min(width, height)))
                return CalibrationResult.Fail(M, CalibrationIssue.CollinearTargets, "the aimed targets lie on one line");
            float originSpread = MaxPairDistance(Positions(rays));
            if (originSpread < s.minOriginSpread)
                return CalibrationResult.Fail(M, CalibrationIssue.DegenerateConfiguration,
                    $"all rays were taken within {originSpread * 100f:F0} cm; aim from at least two positions {s.minOriginSpread * 100f:F0} cm apart");

            // ---- initial guesses
            var inits = new List<CanvasPose>();
            var triModel = new List<Vector3>();
            var triMeas = new List<Vector3>();
            foreach (var kv in targets)
            {
                var os = new List<Vector3>();
                var ds = new List<Vector3>();
                foreach (var o in rays)
                {
                    if (o.targetIndex != kv.Key) continue;
                    os.Add(o.position);
                    ds.Add(o.direction);
                }
                if (os.Count >= 2 && CalibrationMath.ClosestPointToRays(os, ds, out var p, out _))
                {
                    triModel.Add(kv.Value);
                    triMeas.Add(p);
                }
            }
            if (triModel.Count >= 3 && NonCollinear(triModel, 0.1f * Mathf.Min(width, height)) &&
                CalibrationMath.RigidFit(triModel, triMeas, null, out var triPose, out _))
                inits.Add(triPose);
            if (initialGuess.HasValue && initialGuess.Value.IsFinite) inits.Add(initialGuess.Value);
            if (inits.Count == 0 && DepthGuess(rays, width, height, out var dg)) inits.Add(dg);
            if (inits.Count == 0)
                return CalibrationResult.Fail(M, CalibrationIssue.DegenerateConfiguration, "could not triangulate the targets: aim at each target from two different positions");

            // Alternative starts for the ambiguity check: flipped about the canvas normal and about the vertical axis.
            var primary = inits[0];
            inits.Add(new CanvasPose(primary.position, primary.rotation * Quaternion.AngleAxis(180f, Vector3.forward)));
            inits.Add(new CanvasPose(primary.position, primary.rotation * Quaternion.AngleAxis(180f, Vector3.up)));

            double bestCost = double.PositiveInfinity, secondCost = double.PositiveInfinity;
            CanvasPose best = primary, second = primary;
            int bestIter = 0;
            foreach (var init in inits)
            {
                var pose = Refine(rays, width, height, init, out double cost, out int it);
                if (!pose.IsFinite) continue;
                if (cost < bestCost)
                {
                    if (bestCost < double.PositiveInfinity && !SamePose(pose, best)) { second = best; secondCost = bestCost; }
                    best = pose;
                    bestCost = cost;
                    bestIter = it;
                }
                else if (!SamePose(pose, best) && cost < secondCost)
                {
                    second = pose;
                    secondCost = cost;
                }
            }
            if (double.IsInfinity(bestCost)) return CalibrationResult.Fail(M, CalibrationIssue.SolverFailed, "optimisation diverged");

            var r = new CalibrationResult { method = M, canvasInTracking = best, usedObservations = rays.Count, iterations = bestIter };

            // ---- residuals and robust re-solve (drop rays far beyond the median residual)
            ComputeRayResiduals(rays, width, height, best);
            var res = new List<double>();
            foreach (var o in rays) res.Add(o.residualMm);
            double med = CalibrationMath.Median(res);
            double cut = Math.Max(s.outlierThresholdMm, 4.0 * 1.4826 * med);
            int dropped = 0;
            foreach (var o in rays)
            {
                if (o.residualMm > cut && rays.Count - dropped > s.minRays)
                {
                    o.rejectedAsOutlier = true;
                    dropped++;
                }
            }
            if (dropped > 0)
            {
                best = Refine(rays, width, height, best, out bestCost, out _);
                ComputeRayResiduals(rays, width, height, best);
                r.canvasInTracking = best;
                foreach (var o in rays)
                    if (o.rejectedAsOutlier) r.warnings.Add($"ray at {o.targetName} rejected as outlier ({o.residualMm:F0} mm off)");
            }
            r.usedObservations = rays.Count - dropped;
            r.rejectedObservations = dropped;
            double ss = 0, mx = 0;
            foreach (var o in rays)
            {
                if (o.rejectedAsOutlier) continue;
                ss += o.residualMm * (double)o.residualMm;
                mx = Math.Max(mx, o.residualMm);
            }
            r.rmsResidualMm = (float)Math.Sqrt(ss / Math.Max(1, r.usedObservations));
            r.maxResidualMm = (float)mx;
            r.measuredScale = 1f; // size is fixed by the configured dimensions

            // ---- conditioning and uncertainty
            float L = 0.5f * Mathf.Sqrt(width * width + height * height);
            BuildNormalEquations(rays, width, height, best, L, out var JtJ, out _, out double cost2);
            CalibrationMath.SymmetricEigen(JtJ, 6, out var ev, out _);
            double emin = double.PositiveInfinity, emax = 0;
            foreach (double e in ev)
            {
                emin = Math.Min(emin, e);
                emax = Math.Max(emax, e);
            }
            r.conditionNumber = (float)(emax / Math.Max(emin, 1e-30));
            int dof = Math.Max(1, 2 * r.usedObservations - 6);
            // Noise floor of 1 mm so a perfect synthetic data set still reports a meaningful geometric uncertainty.
            double sigma2 = Math.Max(cost2 / dof, 1e-6);
            if (emin <= 1e-9 * Math.Max(emax, 1e-12) || !CalibrationMath.Invert(JtJ, 6, out var cov))
                return Reject(r, CalibrationIssue.DegenerateConfiguration, "the rays do not constrain all 6 pose parameters (degenerate geometry)");
            double worst = 0;
            for (int c = 0; c < 4; c++)
            {
                Vector3 q = ModelPoint(new Vector2(c == 1 || c == 2 ? 1 : 0, c >= 2 ? 1 : 0), width, height);
                Vector3 rq = best.rotation * q;
                var Jc = PointJacobian(rq, L);
                double tr = 0;
                for (int a = 0; a < 3; a++)
                    for (int i = 0; i < 6; i++)
                        for (int j = 0; j < 6; j++)
                            tr += Jc[a, i] * cov[i, j] * Jc[a, j];
                worst = Math.Max(worst, Math.Sqrt(Math.Max(tr * sigma2, 0)));
            }
            r.uncertaintyMm = (float)(worst * 1000.0);
            double rotVar = (cov[0, 0] + cov[1, 1] + cov[2, 2]) * sigma2 / (L * L);
            r.uncertaintyDeg = (float)(Math.Sqrt(Math.Max(rotVar, 0)) * Mathf.Rad2Deg);

            if (secondCost < double.PositiveInfinity && secondCost < 2.0 * bestCost + 1e-6 * rays.Count)
                return Reject(r, CalibrationIssue.AmbiguousSolution,
                    $"two different canvas poses explain the rays equally well ({CanvasPose.PositionDifference(best, second) * 100f:F0} cm / {CanvasPose.AngleDifference(best, second):F0}° apart) - add rays from other positions");

            float facing = 0f;
            foreach (var o in rays) facing += Vector3.Dot(best.FrameDirToCanvas(o.direction), Vector3.forward);
            if (facing < 0f) return Reject(r, CalibrationIssue.ReversedNormal, "rays point away from the solved canvas (reversed normal)");

            if (s.expectUpright && Vector3.Dot(best.rotation * Vector3.up, Vector3.up) < 0.3f)
                return Reject(r, CalibrationIssue.IncorrectCornerOrder, "the solved canvas is upside down or lying flat in tracking space - wrong target order?");
            if (r.uncertaintyMm > s.maxUncertaintyMm)
                return Reject(r, CalibrationIssue.HighUncertainty,
                    $"predicted uncertainty ±{r.uncertaintyMm:F0} mm exceeds ±{s.maxUncertaintyMm:F0} mm - aim from more widely separated positions");
            if (r.rmsResidualMm > s.maxResidualRmsMm)
                return Reject(r, CalibrationIssue.ExcessiveResidual, $"ray residual RMS {r.rmsResidualMm:F1} mm exceeds {s.maxResidualRmsMm:F0} mm");

            r.success = true;
            r.message = $"canvas pose from {r.usedObservations} rays at {targets.Count} targets";
            return r;
        }

        static bool SamePose(CanvasPose a, CanvasPose b) => CanvasPose.PositionDifference(a, b) < 0.03f && CanvasPose.AngleDifference(a, b) < 3f;

        /// <summary>d(R q + t) / d(omega*L, t) with the rotation parameter scaled by L (metres) for conditioning.</summary>
        static double[,] PointJacobian(Vector3 rq, float L)
        {
            // d(exp(w) R q)/dw = -[Rq]x ; parameter w' = w*L -> divide by L
            var J = new double[3, 6];
            J[0, 0] = 0; J[0, 1] = rq.z / L; J[0, 2] = -rq.y / L;
            J[1, 0] = -rq.z / L; J[1, 1] = 0; J[1, 2] = rq.x / L;
            J[2, 0] = rq.y / L; J[2, 1] = -rq.x / L; J[2, 2] = 0;
            J[0, 3] = 1; J[1, 4] = 1; J[2, 5] = 1;
            return J;
        }

        static void BuildNormalEquations(List<CalibrationObservation> rays, float w, float h, CanvasPose pose, float L,
                                         out double[,] JtJ, out double[] Jtr, out double cost)
        {
            JtJ = new double[6, 6];
            Jtr = new double[6];
            cost = 0;
            foreach (var o in rays)
            {
                if (o.rejectedAsOutlier) continue;
                Vector3 d = o.direction.normalized;
                Vector3 rq = pose.rotation * ModelPoint(o.targetUv, w, h);
                Vector3 v = rq + pose.position - o.position;
                // Projector M = I - d d^T (perpendicular residual)
                double[,] Mx = new double[3, 3];
                double[] dd = { d.x, d.y, d.z };
                for (int a = 0; a < 3; a++)
                    for (int b = 0; b < 3; b++)
                        Mx[a, b] = (a == b ? 1.0 : 0.0) - dd[a] * dd[b];
                double[] vv = { v.x, v.y, v.z };
                var r = new double[3];
                for (int a = 0; a < 3; a++)
                    r[a] = Mx[a, 0] * vv[0] + Mx[a, 1] * vv[1] + Mx[a, 2] * vv[2];
                // Penalise targets behind the nozzle (rays only point forward).
                double along = Vector3.Dot(v, d);
                double behind = along < 0 ? -along : 0;
                cost += r[0] * r[0] + r[1] * r[1] + r[2] * r[2] + behind * behind;

                var Jp = PointJacobian(rq, L);
                var J = new double[3, 6];
                for (int a = 0; a < 3; a++)
                    for (int c = 0; c < 6; c++)
                        J[a, c] = Mx[a, 0] * Jp[0, c] + Mx[a, 1] * Jp[1, c] + Mx[a, 2] * Jp[2, c];
                for (int i = 0; i < 6; i++)
                {
                    for (int a = 0; a < 3; a++) Jtr[i] += J[a, i] * r[a];
                    for (int j = 0; j < 6; j++)
                        for (int a = 0; a < 3; a++)
                            JtJ[i, j] += J[a, i] * J[a, j];
                }
            }
        }

        static CanvasPose Refine(List<CalibrationObservation> rays, float w, float h, CanvasPose start, out double cost, out int iterations)
        {
            float L = 0.5f * Mathf.Sqrt(w * w + h * h);
            var pose = start;
            double lambda = 1e-3;
            BuildNormalEquations(rays, w, h, pose, L, out var A, out var g, out cost);
            iterations = 0;
            for (int it = 0; it < 100; it++)
            {
                iterations = it + 1;
                var Ad = (double[,])A.Clone();
                for (int i = 0; i < 6; i++) Ad[i, i] += lambda * (A[i, i] + 1e-9);
                var neg = new double[6];
                for (int i = 0; i < 6; i++) neg[i] = -g[i];
                if (!CalibrationMath.Solve(Ad, neg, 6, out var dx))
                {
                    lambda *= 10;
                    continue;
                }
                Vector3 omega = new Vector3((float)(dx[0] / L), (float)(dx[1] / L), (float)(dx[2] / L));
                Vector3 dt = new Vector3((float)dx[3], (float)dx[4], (float)dx[5]);
                float ang = omega.magnitude;
                Quaternion dq = ang > 1e-12f ? Quaternion.AngleAxis(ang * Mathf.Rad2Deg, omega / ang) : Quaternion.identity;
                // Left-multiplied rotation about the frame origin: P = dq R q + t + dt  (matches the Jacobian).
                var cand = new CanvasPose(pose.position + dt, dq * pose.rotation);
                BuildNormalEquations(rays, w, h, cand, L, out var A2, out var g2, out double c2);
                if (c2 < cost)
                {
                    bool small = dt.magnitude < 1e-7f && ang < 1e-8f;
                    pose = cand;
                    A = A2;
                    g = g2;
                    double improvement = cost - c2;
                    cost = c2;
                    lambda = Math.Max(lambda * 0.3, 1e-9);
                    if (small || improvement < 1e-14) break;
                }
                else
                {
                    lambda *= 10;
                    if (lambda > 1e8) break;
                }
            }
            return pose;
        }

        static void ComputeRayResiduals(List<CalibrationObservation> rays, float w, float h, CanvasPose pose)
        {
            foreach (var o in rays)
            {
                Vector3 p = pose.CanvasToFrame(ModelPoint(o.targetUv, w, h));
                o.residualMm = CalibrationMath.DistancePointToRay(p, o.position, o.direction) * 1000f;
            }
        }

        /// <summary>Fallback init: put every target on its ray at a common depth chosen to match the canvas size.</summary>
        static bool DepthGuess(List<CalibrationObservation> rays, float w, float h, out CanvasPose pose)
        {
            pose = CanvasPose.Identity;
            var byTarget = new Dictionary<int, CalibrationObservation>();
            foreach (var o in rays) if (!byTarget.ContainsKey(o.targetIndex)) byTarget[o.targetIndex] = o;
            var model = new List<Vector3>();
            foreach (var o in byTarget.Values) model.Add(ModelPoint(o.targetUv, w, h));
            float target = Spread(model);
            float bestD = -1f, bestErr = float.MaxValue;
            for (float d = 0.2f; d < 15f; d *= 1.05f)
            {
                var pts = new List<Vector3>();
                foreach (var o in byTarget.Values) pts.Add(o.position + o.direction.normalized * d);
                float err = Mathf.Abs(Spread(pts) - target);
                if (err < bestErr)
                {
                    bestErr = err;
                    bestD = d;
                }
            }
            if (bestD < 0) return false;
            var meas = new List<Vector3>();
            foreach (var o in byTarget.Values) meas.Add(o.position + o.direction.normalized * bestD);
            return CalibrationMath.RigidFit(model, meas, null, out pose, out _);
        }

        // ---------------------------------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------------------------------

        static List<Vector3> Positions(List<CalibrationObservation> obs)
        {
            var l = new List<Vector3>(obs.Count);
            foreach (var o in obs) l.Add(o.position);
            return l;
        }

        /// <summary>Mean distance from the centroid.</summary>
        public static float Spread(List<Vector3> pts)
        {
            if (pts.Count == 0) return 0f;
            Vector3 c = Vector3.zero;
            foreach (var p in pts) c += p;
            c /= pts.Count;
            float s = 0f;
            foreach (var p in pts) s += Vector3.Distance(p, c);
            return s / pts.Count;
        }

        static float MaxPairDistance(List<Vector3> pts)
        {
            float m = 0f;
            for (int i = 0; i < pts.Count; i++)
                for (int j = i + 1; j < pts.Count; j++)
                    m = Mathf.Max(m, Vector3.Distance(pts[i], pts[j]));
            return m;
        }

        /// <summary>True when some point lies at least minOffset away from the line through the two farthest points.</summary>
        public static bool NonCollinear(List<Vector3> pts, float minOffset)
        {
            if (pts.Count < 3) return false;
            int a = 0, b = 1;
            float best = -1f;
            for (int i = 0; i < pts.Count; i++)
                for (int j = i + 1; j < pts.Count; j++)
                {
                    float d = Vector3.Distance(pts[i], pts[j]);
                    if (d > best)
                    {
                        best = d;
                        a = i;
                        b = j;
                    }
                }
            if (best < 1e-6f) return false;
            float maxOff = 0f;
            foreach (var p in pts) maxOff = Mathf.Max(maxOff, CalibrationMath.DistancePointToRay(p, pts[a], pts[b] - pts[a]));
            return maxOff >= minOffset;
        }
    }
}
