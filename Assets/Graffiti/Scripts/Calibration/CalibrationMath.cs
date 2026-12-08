using System;
using System.Collections.Generic;
using UnityEngine;

namespace Graffiti.Calibration
{
    /// <summary>
    /// Rigid pose of the physical canvas expressed in another frame (normally the normalized tracking space):
    ///   p_frame = rotation * p_canvas + position
    /// Canvas frame: origin = canvas centre, +X right, +Y up, +Z into the screen (the visible face looks along -Z).
    /// </summary>
    [Serializable]
    public struct CanvasPose
    {
        public Vector3 position;
        public Quaternion rotation;

        public CanvasPose(Vector3 position, Quaternion rotation)
        {
            this.position = position;
            this.rotation = Normalize(rotation);
        }

        public static CanvasPose Identity => new CanvasPose(Vector3.zero, Quaternion.identity);

        public Vector3 CanvasToFrame(Vector3 canvasPoint) => rotation * canvasPoint + position;
        public Vector3 FrameToCanvas(Vector3 framePoint) => Quaternion.Inverse(rotation) * (framePoint - position);
        public Vector3 CanvasDirToFrame(Vector3 d) => rotation * d;
        public Vector3 FrameDirToCanvas(Vector3 d) => Quaternion.Inverse(rotation) * d;
        /// <summary>Normal of the visible face (towards the viewer).</summary>
        public Vector3 FrontNormal => rotation * Vector3.back;

        public static Quaternion Normalize(Quaternion q)
        {
            float n = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (!(n > 1e-8f) || float.IsNaN(n)) return Quaternion.identity;
            return new Quaternion(q.x / n, q.y / n, q.z / n, q.w / n);
        }

        public bool IsFinite => CalibrationMath.IsFinite(position) && !float.IsNaN(rotation.x + rotation.y + rotation.z + rotation.w);

        public static float PositionDifference(CanvasPose a, CanvasPose b) => Vector3.Distance(a.position, b.position);
        /// <summary>
        /// Exact rotation difference in degrees (Quaternion.Angle returns 0 below ~0.16° because of its epsilon test).
        /// </summary>
        public static float AngleDifference(CanvasPose a, CanvasPose b) => AngleBetween(a.rotation, b.rotation);

        public static float AngleBetween(Quaternion a, Quaternion b)
        {
            Quaternion d = Quaternion.Inverse(Normalize(a)) * Normalize(b);
            double v = Math.Sqrt((double)d.x * d.x + (double)d.y * d.y + (double)d.z * d.z);
            return (float)(2.0 * Math.Atan2(v, Math.Abs((double)d.w)) * (180.0 / Math.PI));
        }
    }

    /// <summary>Small dense linear algebra in double precision (no allocations in hot paths are needed: solver only runs on demand).</summary>
    public static class CalibrationMath
    {
        public static bool IsFinite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
        public static bool IsFinite(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);
        public static bool IsFinite(Vector2 v) => IsFinite(v.x) && IsFinite(v.y);

        /// <summary>Cyclic Jacobi eigen decomposition of a symmetric n x n matrix. Columns of vectors are eigenvectors.</summary>
        public static void SymmetricEigen(double[,] a, int n, out double[] values, out double[,] vectors)
        {
            var m = (double[,])a.Clone();
            vectors = new double[n, n];
            for (int i = 0; i < n; i++) vectors[i, i] = 1.0;
            for (int sweep = 0; sweep < 100; sweep++)
            {
                double off = 0;
                for (int p = 0; p < n; p++)
                    for (int q = p + 1; q < n; q++)
                        off += m[p, q] * m[p, q];
                if (off < 1e-30) break;
                for (int p = 0; p < n; p++)
                {
                    for (int q = p + 1; q < n; q++)
                    {
                        if (Math.Abs(m[p, q]) < 1e-300) continue;
                        double theta = (m[q, q] - m[p, p]) / (2.0 * m[p, q]);
                        double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1.0));
                        if (theta == 0) t = 1.0;
                        double c = 1.0 / Math.Sqrt(t * t + 1.0), s = t * c;
                        for (int k = 0; k < n; k++)
                        {
                            double mkp = m[k, p], mkq = m[k, q];
                            m[k, p] = c * mkp - s * mkq;
                            m[k, q] = s * mkp + c * mkq;
                        }
                        for (int k = 0; k < n; k++)
                        {
                            double mpk = m[p, k], mqk = m[q, k];
                            m[p, k] = c * mpk - s * mqk;
                            m[q, k] = s * mpk + c * mqk;
                        }
                        for (int k = 0; k < n; k++)
                        {
                            double vkp = vectors[k, p], vkq = vectors[k, q];
                            vectors[k, p] = c * vkp - s * vkq;
                            vectors[k, q] = s * vkp + c * vkq;
                        }
                    }
                }
            }
            values = new double[n];
            for (int i = 0; i < n; i++) values[i] = m[i, i];
        }

        /// <summary>Solves A x = b (Gaussian elimination, partial pivoting). False when singular.</summary>
        public static bool Solve(double[,] a, double[] b, int n, out double[] x)
        {
            var m = (double[,])a.Clone();
            var r = (double[])b.Clone();
            x = new double[n];
            for (int col = 0; col < n; col++)
            {
                int piv = col;
                for (int i = col + 1; i < n; i++)
                    if (Math.Abs(m[i, col]) > Math.Abs(m[piv, col])) piv = i;
                if (Math.Abs(m[piv, col]) < 1e-18) return false;
                if (piv != col)
                {
                    for (int k = 0; k < n; k++) (m[col, k], m[piv, k]) = (m[piv, k], m[col, k]);
                    (r[col], r[piv]) = (r[piv], r[col]);
                }
                for (int i = col + 1; i < n; i++)
                {
                    double f = m[i, col] / m[col, col];
                    if (f == 0) continue;
                    for (int k = col; k < n; k++) m[i, k] -= f * m[col, k];
                    r[i] -= f * r[col];
                }
            }
            for (int i = n - 1; i >= 0; i--)
            {
                double s = r[i];
                for (int k = i + 1; k < n; k++) s -= m[i, k] * x[k];
                x[i] = s / m[i, i];
            }
            return true;
        }

        public static bool Invert(double[,] a, int n, out double[,] inv)
        {
            inv = new double[n, n];
            for (int c = 0; c < n; c++)
            {
                var e = new double[n];
                e[c] = 1;
                if (!Solve(a, e, n, out var col)) return false;
                for (int r = 0; r < n; r++) inv[r, c] = col[r];
            }
            return true;
        }

        /// <summary>
        /// Weighted rigid fit (Horn 1987, unit quaternions): finds R, t minimising sum w_i |R m_i + t - p_i|^2.
        /// R is always a proper rotation (det +1): a mirrored data set cannot be absorbed by the fit and shows up
        /// as a large residual instead. Needs >= 3 non-collinear points.
        /// </summary>
        public static bool RigidFit(IList<Vector3> model, IList<Vector3> measured, IList<double> weights, out CanvasPose pose, out double rms)
        {
            pose = CanvasPose.Identity;
            rms = double.PositiveInfinity;
            int n = model.Count;
            if (n < 3 || measured.Count != n) return false;
            double wsum = 0, mx = 0, my = 0, mz = 0, px = 0, py = 0, pz = 0;
            for (int i = 0; i < n; i++)
            {
                double w = weights != null ? weights[i] : 1.0;
                wsum += w;
                mx += w * model[i].x; my += w * model[i].y; mz += w * model[i].z;
                px += w * measured[i].x; py += w * measured[i].y; pz += w * measured[i].z;
            }
            if (wsum <= 0) return false;
            mx /= wsum; my /= wsum; mz /= wsum; px /= wsum; py /= wsum; pz /= wsum;

            double sxx = 0, sxy = 0, sxz = 0, syx = 0, syy = 0, syz = 0, szx = 0, szy = 0, szz = 0;
            for (int i = 0; i < n; i++)
            {
                double w = weights != null ? weights[i] : 1.0;
                double ax = model[i].x - mx, ay = model[i].y - my, az = model[i].z - mz;
                double bx = measured[i].x - px, by = measured[i].y - py, bz = measured[i].z - pz;
                sxx += w * ax * bx; sxy += w * ax * by; sxz += w * ax * bz;
                syx += w * ay * bx; syy += w * ay * by; syz += w * ay * bz;
                szx += w * az * bx; szy += w * az * by; szz += w * az * bz;
            }
            var N = new double[4, 4]
            {
                { sxx + syy + szz, syz - szy,        szx - sxz,        sxy - syx },
                { syz - szy,       sxx - syy - szz,  sxy + syx,        szx + sxz },
                { szx - sxz,       sxy + syx,       -sxx + syy - szz,  syz + szy },
                { sxy - syx,       szx + sxz,        syz + szy,       -sxx - syy + szz }
            };
            SymmetricEigen(N, 4, out var vals, out var vecs);
            int best = 0;
            for (int i = 1; i < 4; i++) if (vals[i] > vals[best]) best = i;
            var q = new Quaternion((float)vecs[1, best], (float)vecs[2, best], (float)vecs[3, best], (float)vecs[0, best]);
            q = CanvasPose.Normalize(q);
            Vector3 mc = new Vector3((float)mx, (float)my, (float)mz);
            Vector3 pc = new Vector3((float)px, (float)py, (float)pz);
            pose = new CanvasPose(pc - q * mc, q);

            double ss = 0;
            for (int i = 0; i < n; i++) ss += (pose.CanvasToFrame(model[i]) - measured[i]).sqrMagnitude;
            rms = Math.Sqrt(ss / n);
            return pose.IsFinite;
        }

        /// <summary>Least-squares point closest to a set of rays (needs >= 2 non-parallel rays).</summary>
        public static bool ClosestPointToRays(IList<Vector3> origins, IList<Vector3> dirs, out Vector3 point, out double rmsDistance)
        {
            point = Vector3.zero;
            rmsDistance = double.PositiveInfinity;
            var A = new double[3, 3];
            var b = new double[3];
            for (int i = 0; i < origins.Count; i++)
            {
                Vector3 d = dirs[i].normalized;
                double[] dd = { d.x, d.y, d.z };
                double[] o = { origins[i].x, origins[i].y, origins[i].z };
                for (int r = 0; r < 3; r++)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        double m = (r == c ? 1.0 : 0.0) - dd[r] * dd[c];
                        A[r, c] += m;
                        b[r] += m * o[c];
                    }
                }
            }
            SymmetricEigen(A, 3, out var ev, out _);
            double min = Math.Min(ev[0], Math.Min(ev[1], ev[2]));
            if (min < 1e-4 * origins.Count) return false; // (nearly) parallel rays: depth undetermined
            if (!Solve(A, b, 3, out var x)) return false;
            point = new Vector3((float)x[0], (float)x[1], (float)x[2]);
            double ss = 0;
            for (int i = 0; i < origins.Count; i++) ss += Mathf.Pow(DistancePointToRay(point, origins[i], dirs[i]), 2);
            rmsDistance = Math.Sqrt(ss / origins.Count);
            return true;
        }

        public static float DistancePointToRay(Vector3 p, Vector3 origin, Vector3 dir)
        {
            Vector3 d = dir.normalized;
            Vector3 v = p - origin;
            return (v - d * Vector3.Dot(v, d)).magnitude;
        }

        /// <summary>
        /// Intersects a ray with the canvas plane (z = 0 in canvas space). Returns false when the ray is parallel to
        /// the plane, starts behind the visible face or points away from it (no painting behind the controller).
        /// </summary>
        public static bool RayCanvasIntersection(CanvasPose canvasPose, Vector3 origin, Vector3 dir, out Vector3 canvasPoint, out float distance)
        {
            canvasPoint = Vector3.zero;
            distance = 0f;
            Vector3 o = canvasPose.FrameToCanvas(origin);
            Vector3 d = canvasPose.FrameDirToCanvas(dir.normalized);
            if (o.z >= 0f) return false;          // origin on or behind the visible face
            if (d.z <= 1e-6f) return false;       // parallel or pointing away from the canvas
            float s = -o.z / d.z;
            if (s <= 0f) return false;
            canvasPoint = o + d * s;
            canvasPoint.z = 0f;
            distance = s;
            return true;
        }

        public static double Median(List<double> v)
        {
            if (v.Count == 0) return 0;
            var c = new List<double>(v);
            c.Sort();
            int m = c.Count / 2;
            return c.Count % 2 == 1 ? c[m] : 0.5 * (c[m - 1] + c[m]);
        }
    }
}
