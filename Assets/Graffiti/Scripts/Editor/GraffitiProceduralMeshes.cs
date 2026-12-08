using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Graffiti.Editor
{
    /// <summary>UV-mapped test geometry for the demo scenes (non-overlapping paint UVs).</summary>
    public static class GraffitiProceduralMeshes
    {
        /// <summary>Flat wall facing -Z, pivot at bottom centre, UV 0..1 across the whole wall.</summary>
        public static Mesh Wall(float width, float height, int segX, int segY)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (int y = 0; y <= segY; y++)
            {
                for (int x = 0; x <= segX; x++)
                {
                    float u = x / (float)segX, v = y / (float)segY;
                    verts.Add(new Vector3((u - 0.5f) * width, v * height, 0f));
                    uvs.Add(new Vector2(u, v));
                }
            }
            int row = segX + 1;
            for (int y = 0; y < segY; y++)
            {
                for (int x = 0; x < segX; x++)
                {
                    int i00 = y * row + x, i10 = i00 + 1, i01 = i00 + row, i11 = i01 + 1;
                    tris.AddRange(new[] { i00, i01, i11, i00, i11, i10 });
                }
            }
            return Finish("GraffitiWall", verts, uvs, tris);
        }

        /// <summary>
        /// Rounded vintage-car-like body (single UV island: u along the length, v around the cross-section).
        /// Bottom is open; length along X, width along Z, ground at y = 0.
        /// </summary>
        public static Mesh CarBody(int segLength = 180, int segAround = 84)
        {
            const float length = 4.6f;
            const float halfWidth = 0.9f;
            const float baseY = 0.34f;
            const float exponent = 4.2f;

            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            for (int i = 0; i <= segLength; i++)
            {
                float s = i / (float)segLength;
                float x = (s - 0.5f) * length;

                float cabin = Smooth(0.34f, 0.47f, s) * (1f - Smooth(0.66f, 0.84f, s));
                float hood = Smooth(0.0f, 0.2f, s) * (1f - Smooth(0.85f, 1f, s));
                float top = 0.5f + 0.14f * hood + 0.5f * cabin;          // height above baseY
                float width = halfWidth * (0.93f + 0.07f * hood);

                float d = Mathf.Min(s, 1f - s) / 0.1f;                   // rounded nose / tail
                float end = d >= 1f ? 1f : Mathf.Sqrt(1f - (1f - d) * (1f - d));
                float centreY = baseY + top * 0.42f;

                for (int j = 0; j <= segAround; j++)
                {
                    float t = j / (float)segAround;
                    float phi = t * Mathf.PI;
                    float c = Mathf.Cos(phi), sn = Mathf.Sin(phi);
                    float zc = Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), 2f / exponent);
                    float yc = Mathf.Pow(Mathf.Abs(sn), 2f / exponent);
                    float taper = 1f - 0.22f * cabin * Mathf.Pow(yc, 6f);  // cabin narrower at the roof
                    float z = width * zc * taper;
                    float y = baseY + top * yc;
                    y = centreY + (y - centreY) * end;
                    z *= end;
                    verts.Add(new Vector3(x, y, z));
                    uvs.Add(new Vector2(s, t));
                }
            }

            int row = segAround + 1;
            for (int i = 0; i < segLength; i++)
            {
                for (int j = 0; j < segAround; j++)
                {
                    int a = i * row + j, b = a + row, c = a + 1, e = b + 1;
                    tris.AddRange(new[] { a, c, e, a, e, b });
                }
            }
            var mesh = Finish("GraffitiCarBody", verts, uvs, tris);
            EnsureOutward(mesh, new Vector3(0f, 0.7f, 0f));
            return mesh;
        }

        /// <summary>Cylinder pillar: side in UV v 0..0.78, top cap as a separate island in the corner.</summary>
        public static Mesh Pillar(float radius, float height, int segAround = 96, int segHeight = 24)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            const float sideV = 0.78f;

            for (int y = 0; y <= segHeight; y++)
            {
                for (int a = 0; a <= segAround; a++)
                {
                    float u = a / (float)segAround;
                    float ang = u * Mathf.PI * 2f;
                    float v = y / (float)segHeight;
                    verts.Add(new Vector3(Mathf.Cos(ang) * radius, v * height, Mathf.Sin(ang) * radius));
                    uvs.Add(new Vector2(u, v * sideV));
                }
            }
            int row = segAround + 1;
            for (int y = 0; y < segHeight; y++)
            {
                for (int a = 0; a < segAround; a++)
                {
                    int i0 = y * row + a, i1 = i0 + 1, i2 = i0 + row, i3 = i2 + 1;
                    tris.AddRange(new[] { i0, i2, i3, i0, i3, i1 });
                }
            }

            // Top cap island: centre (0.11, 0.89), radius 0.1 in UV.
            int centre = verts.Count;
            verts.Add(new Vector3(0f, height, 0f));
            uvs.Add(new Vector2(0.11f, 0.89f));
            for (int a = 0; a <= segAround; a++)
            {
                float ang = a / (float)segAround * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Cos(ang) * radius, height, Mathf.Sin(ang) * radius));
                uvs.Add(new Vector2(0.11f + Mathf.Cos(ang) * 0.1f, 0.89f + Mathf.Sin(ang) * 0.1f));
            }
            for (int a = 0; a < segAround; a++)
                tris.AddRange(new[] { centre, centre + 2 + a, centre + 1 + a });

            var mesh = Finish("GraffitiPillar", verts, uvs, tris);
            EnsureOutward(mesh, new Vector3(0f, height * 0.5f, 0f));
            return mesh;
        }

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        // -------------------------------------------------------------------------------------------------
        // Multi-target: train car body and plane fuselage (swept cross-sections, one UV island each, seam
        // underneath; V is weighted so the visible -Z side gets most of the paint texels).
        // -------------------------------------------------------------------------------------------------

        /// <summary>
        /// Closed rounded-rectangle profile in the YZ plane, starting at the bottom centre and running towards the
        /// visible side (-Z), up, over the roof, down the back and back along the bottom. Returns points and per-point
        /// UV weight (visible side highest).
        /// </summary>
        static void RoundedRectProfile(float width, float height, float rTop, float rBottom, int cornerSegs, List<Vector2> pts, List<float> weight)
        {
            pts.Clear();
            weight.Clear();
            // corners: front-bottom (z=0,y=0), front-top (z=0,y=h), back-top (z=w,y=h), back-bottom (z=w,y=0). Profile in (z, y).
            void Arc(Vector2 c, float r, float a0, float a1, float w)
            {
                for (int i = 0; i <= cornerSegs; i++)
                {
                    float a = Mathf.Lerp(a0, a1, i / (float)cornerSegs) * Mathf.Deg2Rad;
                    pts.Add(new Vector2(c.x + Mathf.Cos(a) * r, c.y + Mathf.Sin(a) * r));
                    weight.Add(w);
                }
            }
            void Line(Vector2 a, Vector2 b, int n, float w)
            {
                for (int i = 1; i < n; i++)
                {
                    pts.Add(Vector2.Lerp(a, b, i / (float)n));
                    weight.Add(w);
                }
            }
            float w0 = width, h0 = height;
            pts.Add(new Vector2(w0 * 0.5f, 0f)); weight.Add(0.25f);                         // bottom centre (seam)
            Line(new Vector2(w0 * 0.5f, 0f), new Vector2(rBottom, 0f), 6, 0.25f);
            Arc(new Vector2(rBottom, rBottom), rBottom, 270f, 180f, 0.5f);                    // front-bottom corner
            Line(new Vector2(0f, rBottom), new Vector2(0f, h0 - rTop), 28, 1.6f);              // visible side
            Arc(new Vector2(rTop, h0 - rTop), rTop, 180f, 90f, 0.9f);                         // front-top corner
            Line(new Vector2(rTop, h0), new Vector2(w0 - rTop, h0), 10, 0.6f);                // roof
            Arc(new Vector2(w0 - rTop, h0 - rTop), rTop, 90f, 0f, 0.5f);
            Line(new Vector2(w0, h0 - rTop), new Vector2(w0, rBottom), 12, 0.45f);             // far side
            Arc(new Vector2(w0 - rBottom, rBottom), rBottom, 0f, -90f, 0.3f);
            Line(new Vector2(w0 - rBottom, 0f), new Vector2(w0 * 0.5f, 0f), 6, 0.25f);
            pts.Add(new Vector2(w0 * 0.5f, 0f)); weight.Add(0.25f);                         // closes the loop (seam duplicate)
        }

        /// <summary>
        /// Sweeps a closed (z, y) profile along X. scale(x01) scales the profile about its centre, lift(x01) raises it.
        /// U = position along X, V = weighted arc length around the profile.
        /// </summary>
        static Mesh Sweep(string name, List<Vector2> profile, List<float> weight, float length, int segX,
                          System.Func<float, float> scale, System.Func<float, float> lift, Vector2 centre, System.Func<float, float> xOfT = null)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            int n = profile.Count;
            var vcoord = new float[n];
            float acc = 0f;
            for (int i = 1; i < n; i++)
            {
                acc += Vector2.Distance(profile[i], profile[i - 1]) * 0.5f * (weight[i] + weight[i - 1]);
                vcoord[i] = acc;
            }
            for (int i = 0; i < n; i++) vcoord[i] /= Mathf.Max(acc, 1e-6f);
            for (int ix = 0; ix <= segX; ix++)
            {
                float t = ix / (float)segX;
                float tx = xOfT != null ? xOfT(t) : t;
                float x = (tx - 0.5f) * length;
                float sc = scale != null ? scale(tx) : 1f;
                float up = lift != null ? lift(tx) : 0f;
                for (int i = 0; i < n; i++)
                {
                    Vector2 p = centre + (profile[i] - centre) * sc;
                    verts.Add(new Vector3(x, p.y + up, p.x));
                    uvs.Add(new Vector2(tx, vcoord[i]));
                }
            }
            for (int ix = 0; ix < segX; ix++)
            {
                for (int i = 0; i < n - 1; i++)
                {
                    int a = ix * n + i, b = a + 1, c = a + n, d = c + 1;
                    tris.AddRange(new[] { a, c, b, b, c, d });
                }
            }
            var mesh = Finish(name, verts, uvs, tris);
            EnsureOutward(mesh, new Vector3(0f, centre.y + (lift != null ? lift(0.5f) : 0f), centre.x));
            return mesh;
        }

        /// <summary>Metro / subway car body: 13 m x 3.0 m x 3.05 m, visible side at z = 0, bottom at y = 0.</summary>
        public static Mesh TrainBody(float length = 13f, float width = 3.0f, float height = 3.05f)
        {
            var prof = new List<Vector2>();
            var w = new List<float>();
            RoundedRectProfile(width, height, 0.55f, 0.12f, 8, prof, w);
            return Sweep("TrainBody", prof, w, length, 96, null, null, new Vector2(width * 0.5f, height * 0.5f));
        }

        /// <summary>Flat end caps for the train body (non-paintable, same profile).</summary>
        public static Mesh TrainEnds(float length = 13f, float width = 3.0f, float height = 3.05f)
        {
            var prof = new List<Vector2>();
            var w = new List<float>();
            RoundedRectProfile(width, height, 0.55f, 0.12f, 8, prof, w);
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            foreach (float sx in new[] { -1f, 1f })
            {
                int c0 = verts.Count;
                verts.Add(new Vector3(sx * length * 0.5f, height * 0.5f, width * 0.5f));
                uvs.Add(new Vector2(0.5f, 0.5f));
                for (int i = 0; i < prof.Count - 1; i++)
                {
                    verts.Add(new Vector3(sx * length * 0.5f, prof[i].y, prof[i].x));
                    uvs.Add(new Vector2(prof[i].x / width, prof[i].y / height));
                }
                int m = prof.Count - 1;
                for (int i = 0; i < m; i++)
                {
                    int a = c0 + 1 + i, b = c0 + 1 + (i + 1) % m;
                    if (sx < 0) tris.AddRange(new[] { c0, a, b });
                    else tris.AddRange(new[] { c0, b, a });
                }
            }
            var mesh = Finish("TrainEnds", verts, uvs, tris);
            // Each cap must face outwards (-X / +X): flip per cap if needed.
            var nrm = mesh.normals;
            var t = mesh.triangles;
            for (int k = 0; k < t.Length; k += 3)
            {
                Vector3 v0 = verts[t[k]];
                Vector3 fn = Vector3.Cross(verts[t[k + 1]] - v0, verts[t[k + 2]] - v0);
                if (Mathf.Sign(fn.x) != Mathf.Sign(v0.x)) (t[k + 1], t[k + 2]) = (t[k + 2], t[k + 1]);
            }
            mesh.triangles = t;
            mesh.RecalculateNormals();
            return mesh;
        }

        /// <summary>
        /// Airliner fuselage: 24 m long, radius 2.0 m, rounded nose (-X), upswept tapered tail (+X). Axis at
        /// (y = radius, z = radius) so the visible side touches z = 0 and the belly touches y = 0.
        /// </summary>
        public static Mesh PlaneFuselage(float length = 24f, float radius = 2.0f)
        {
            var prof = new List<Vector2>();
            var w = new List<float>();
            int seg = 72;
            for (int i = 0; i <= seg; i++)
            {
                float th = i / (float)seg * Mathf.PI * 2f;               // 0 = bottom, pi/2 = visible side (-Z)
                prof.Add(new Vector2(radius - Mathf.Sin(th) * radius, radius - Mathf.Cos(th) * radius));
                w.Add(1f + 0.7f * Mathf.Sin(th));                         // visible side gets more texels
            }
            float noseLen = 3.6f / length, tailLen = 7.5f / length;
            System.Func<float, float> scale = t =>
            {
                if (t < noseLen)
                {
                    float u = 1f - t / noseLen;                           // 1 at the tip
                    return Mathf.Max(Mathf.Sqrt(Mathf.Max(1f - u * u, 0f)), 0.03f);
                }
                if (t > 1f - tailLen)
                {
                    float u = (t - (1f - tailLen)) / tailLen;             // 0..1 towards the tail
                    return Mathf.Lerp(1f, 0.16f, Mathf.Pow(u, 1.35f));
                }
                return 1f;
            };
            System.Func<float, float> lift = t => t > 1f - tailLen ? Mathf.Pow((t - (1f - tailLen)) / tailLen, 1.6f) * radius * 0.62f : 0f;
            // More rings near the nose so the rounded tip stays smooth.
            System.Func<float, float> xOfT = t => t < 0.2f ? Mathf.Lerp(0f, noseLen * 1.2f, Mathf.Pow(t / 0.2f, 1.7f)) : Mathf.Lerp(noseLen * 1.2f, 1f, (t - 0.2f) / 0.8f);
            return Sweep("PlaneFuselage", prof, w, length, 140, scale, lift, new Vector2(radius, radius), xOfT);
        }

        static Mesh Finish(string name, List<Vector3> verts, List<Vector2> uvs, List<int> tris)
        {
            var mesh = new Mesh { name = name };
            mesh.indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Flips the winding if most normals point towards the given interior point.</summary>
        static void EnsureOutward(Mesh mesh, Vector3 interior)
        {
            var v = mesh.vertices;
            var n = mesh.normals;
            int inward = 0;
            for (int i = 0; i < v.Length; i++)
                if (Vector3.Dot(n[i], v[i] - interior) < 0f) inward++;
            if (inward <= v.Length / 2) return;
            var t = mesh.triangles;
            for (int i = 0; i < t.Length; i += 3)
                (t[i + 1], t[i + 2]) = (t[i + 2], t[i + 1]);
            mesh.triangles = t;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
        }
    }
}
