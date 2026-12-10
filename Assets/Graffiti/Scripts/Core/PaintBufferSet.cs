using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Graffiti
{
    /// <summary>
    /// GPU resources of one paintable surface: ping-pong paint/state buffers plus the baked
    /// UV-space surface maps (position, normal + drip lanes, gravity flow + UV islands).
    /// Also holds the CPU-side tile bounds used to dispatch stamps only where the brush can reach.
    /// </summary>
    public sealed class PaintBufferSet : IDisposable
    {
        public const int TileGrid = 32;

        public readonly int resolution;
        public RenderTexture PosMap { get; private set; }
        public RenderTexture NormalMap { get; private set; }
        public RenderTexture FlowMap { get; private set; }

        readonly RenderTexture paintA, paintB, stateA, stateB, mixA, mixB;
        bool flipped;

        public RenderTexture Paint => flipped ? paintB : paintA;
        /// <summary>Wet paint mixing: rgb = target (mixed) pigment the displayed colour relaxes towards, a = wet age (s).</summary>
        public RenderTexture Mix => flipped ? mixB : mixA;
        public RenderTexture MixNext => flipped ? mixA : mixB;
        /// <summary>Drip decision per texel (x = outflow volume, y = step code); scratch, rewritten every substep.</summary>
        public RenderTexture Decision { get; private set; }
        /// <summary>Coat counter for the Layered drip mode: x = completed coats, y = volume of the current coat,
        /// z = seconds since real paint last landed here. Not ping-ponged (each kernel only touches its own texel).</summary>
        public RenderTexture Coats { get; private set; }
        public RenderTexture State => flipped ? stateB : stateA;
        public RenderTexture PaintNext => flipped ? paintA : paintB;
        public RenderTexture StateNext => flipped ? stateA : stateB;
        public int TileSize => resolution / TileGrid;
        public int BlocksPerTileRow => Mathf.Max(1, TileSize / 8);

        public readonly Bounds[] tileBounds = new Bounds[TileGrid * TileGrid];
        public readonly bool[] tileUsed = new bool[TileGrid * TileGrid];

        public int IslandCount { get; private set; }
        public int TriangleCount { get; private set; }
        public float MinTexelWorld { get; private set; }
        public float AverageTexelWorld { get; private set; }
        public Vector3 BakedGravityLocal { get; private set; }
        public float BakedLaneWidth { get; private set; } = -1f;
        public float BakedLaneVariation { get; private set; } = -1f;
        public long MemoryBytes { get; private set; }

        Mesh bakeMesh;

        static readonly int UVOffsetId = Shader.PropertyToID("_UVOffset");
        static readonly int GravityLocalId = Shader.PropertyToID("_GravityLocal");
        static readonly int LaneFreqId = Shader.PropertyToID("_LaneFreq");
        static readonly int LaneCutId = Shader.PropertyToID("_LaneCut");

        public PaintBufferSet(int resolution, string name)
        {
            this.resolution = resolution;
            paintA = Create(GraphicsFormat.R16G16B16A16_SFloat, true, name + "_PaintA");
            paintB = Create(GraphicsFormat.R16G16B16A16_SFloat, true, name + "_PaintB");
            stateA = Create(GraphicsFormat.R16G16B16A16_SFloat, true, name + "_StateA");
            stateB = Create(GraphicsFormat.R16G16B16A16_SFloat, true, name + "_StateB");
            mixA = Create(GraphicsFormat.R16G16B16A16_SFloat, true, name + "_MixA");
            mixB = Create(GraphicsFormat.R16G16B16A16_SFloat, true, name + "_MixB");
            Decision = Create(GraphicsFormat.R32G32B32A32_SFloat, true, name + "_DripDecision");
            Decision.filterMode = FilterMode.Point;
            Coats = Create(GraphicsFormat.R16G16B16A16_SFloat, true, name + "_Coats");
            Coats.filterMode = FilterMode.Point;
            PosMap = Create(GraphicsFormat.R32G32B32A32_SFloat, false, name + "_PosMap");
            NormalMap = Create(GraphicsFormat.R8G8B8A8_UNorm, false, name + "_NormalMap");
            FlowMap = Create(GraphicsFormat.R16G16B16A16_SFloat, false, name + "_FlowMap");
            PosMap.filterMode = FilterMode.Point;
            NormalMap.filterMode = FilterMode.Point;
            FlowMap.filterMode = FilterMode.Point;
            long px = (long)resolution * resolution;
            MemoryBytes = px * (8 * 4 + 8 * 2 + 16 + 8 + 16 + 4 + 8);
            Clear();
        }

        RenderTexture Create(GraphicsFormat format, bool randomWrite, string name)
        {
            var desc = new RenderTextureDescriptor(resolution, resolution, format, GraphicsFormat.None)
            {
                enableRandomWrite = randomWrite,
                useMipMap = false,
                autoGenerateMips = false,
                msaaSamples = 1
            };
            var rt = new RenderTexture(desc)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave
            };
            rt.Create();
            return rt;
        }

        public void Swap()
        {
            flipped = !flipped;
        }

        public void Clear()
        {
            var cb = new CommandBuffer { name = "Graffiti Clear" };
            foreach (var rt in new[] { paintA, paintB, stateA, stateB, mixA, mixB, Decision, Coats })
            {
                cb.SetRenderTarget(rt);
                cb.ClearRenderTarget(false, true, Color.clear);
            }
            Graphics.ExecuteCommandBuffer(cb);
            cb.Release();
        }

        /// <summary>
        /// Builds the UV-space bake mesh: every triangle gets unshared vertices carrying its own
        /// gravity direction (projected into the triangle's UV frame), texel world size and island id.
        /// </summary>
        public void BuildBakeMesh(Mesh source, int uvChannel, Transform transform, Vector3 gravityWorld)
        {
            var positions = source.vertices;
            var normals = source.normals;
            if (normals == null || normals.Length != positions.Length)
            {
                source.RecalculateNormals();
                normals = source.normals;
            }

            var uvs = new List<Vector2>();
            source.GetUVs(uvChannel, uvs);
            if (uvs.Count != positions.Length)
            {
                uvs.Clear();
                source.GetUVs(0, uvs);
            }
            if (uvs.Count != positions.Length)
                throw new InvalidOperationException($"Mesh '{source.name}' has no UVs; it cannot be painted.");

            var triangles = new List<int>();
            for (int sm = 0; sm < source.subMeshCount; sm++)
            {
                if (source.GetTopology(sm) == MeshTopology.Triangles)
                    triangles.AddRange(source.GetTriangles(sm));
            }

            Vector3 lossy = transform.lossyScale;
            float scale = (Mathf.Abs(lossy.x) + Mathf.Abs(lossy.y) + Mathf.Abs(lossy.z)) / 3f;
            Vector3 gLocal = transform.InverseTransformDirection(gravityWorld).normalized;
            BakedGravityLocal = gLocal;

            // UV islands: union vertices that share UV coordinates, then union per triangle.
            var keyToNode = new Dictionary<long, int>(positions.Length);
            var vertexNode = new int[positions.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                long key = ((long)Mathf.RoundToInt(uvs[i].x * 65536f) << 32) ^ (uint)Mathf.RoundToInt(uvs[i].y * 65536f);
                if (!keyToNode.TryGetValue(key, out int node))
                {
                    node = keyToNode.Count;
                    keyToNode.Add(key, node);
                }
                vertexNode[i] = node;
            }
            var parent = new int[keyToNode.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            int Find(int a)
            {
                while (parent[a] != a)
                {
                    parent[a] = parent[parent[a]];
                    a = parent[a];
                }
                return a;
            }
            for (int t = 0; t < triangles.Count; t += 3)
            {
                int a = Find(vertexNode[triangles[t]]);
                int b = Find(vertexNode[triangles[t + 1]]);
                int c = Find(vertexNode[triangles[t + 2]]);
                parent[b] = a;
                parent[Find(c)] = Find(a);
            }
            var islandIds = new Dictionary<int, int>();

            int triCount = triangles.Count / 3;
            var outPos = new Vector3[triCount * 3];
            var outNrm = new Vector3[triCount * 3];
            var outUV = new List<Vector2>(triCount * 3);
            var outFlow = new List<Vector4>(triCount * 3);
            var outIdx = new int[triCount * 3];

            for (int i = 0; i < tileBounds.Length; i++) tileUsed[i] = false;

            float minTexel = float.MaxValue;
            double texelSum = 0;
            int texelCount = 0;
            float res = resolution;
            int tileSize = TileSize;

            for (int t = 0; t < triCount; t++)
            {
                int i0 = triangles[t * 3], i1 = triangles[t * 3 + 1], i2 = triangles[t * 3 + 2];
                Vector3 p0 = positions[i0], p1 = positions[i1], p2 = positions[i2];
                Vector2 u0 = uvs[i0], u1 = uvs[i1], u2 = uvs[i2];

                Vector3 e1 = p1 - p0, e2 = p2 - p0;
                Vector2 d1 = u1 - u0, d2 = u2 - u0;
                Vector3 cross = Vector3.Cross(e1, e2);
                float area2 = cross.magnitude;
                float uvArea2 = Mathf.Abs(d1.x * d2.y - d1.y * d2.x);

                Vector2 dirTex = Vector2.zero;
                float texelWorld = 0f;
                if (area2 > 1e-12f && uvArea2 > 1e-12f)
                {
                    Vector3 n = cross / area2;
                    Vector3 gt = gLocal - n * Vector3.Dot(n, gLocal);
                    float a11 = Vector3.Dot(e1, e1), a12 = Vector3.Dot(e1, e2), a22 = Vector3.Dot(e2, e2);
                    float b1 = Vector3.Dot(e1, gt), b2 = Vector3.Dot(e2, gt);
                    float det = a11 * a22 - a12 * a12;
                    if (Mathf.Abs(det) > 1e-20f)
                    {
                        float ca = (b1 * a22 - b2 * a12) / det;
                        float cb = (a11 * b2 - a12 * b1) / det;
                        Vector2 uvDir = ca * d1 + cb * d2;
                        if (uvDir.sqrMagnitude > 1e-20f)
                            dirTex = uvDir.normalized * gt.magnitude;
                    }

                    float localArea = area2 * 0.5f * scale * scale;
                    texelWorld = Mathf.Sqrt(localArea / (uvArea2 * 0.5f)) / res;
                    minTexel = Mathf.Min(minTexel, texelWorld);
                    texelSum += texelWorld;
                    texelCount++;
                }

                int root = Find(vertexNode[i0]);
                if (!islandIds.TryGetValue(root, out int island))
                {
                    island = islandIds.Count + 1;
                    islandIds.Add(root, island);
                }

                var flow = new Vector4(dirTex.x, dirTex.y, texelWorld, island);
                for (int k = 0; k < 3; k++)
                {
                    int src = triangles[t * 3 + k];
                    int dst = t * 3 + k;
                    outPos[dst] = positions[src];
                    outNrm[dst] = normals[src];
                    outUV.Add(uvs[src]);
                    outFlow.Add(flow);
                    outIdx[dst] = dst;
                }

                // Tile culling bounds (object space), padded by the 2-texel bake gutter.
                float minU = Mathf.Min(u0.x, Mathf.Min(u1.x, u2.x)) * res - 3f;
                float maxU = Mathf.Max(u0.x, Mathf.Max(u1.x, u2.x)) * res + 3f;
                float minV = Mathf.Min(u0.y, Mathf.Min(u1.y, u2.y)) * res - 3f;
                float maxV = Mathf.Max(u0.y, Mathf.Max(u1.y, u2.y)) * res + 3f;
                int tx0 = Mathf.Clamp(Mathf.FloorToInt(minU / tileSize), 0, TileGrid - 1);
                int tx1 = Mathf.Clamp(Mathf.FloorToInt(maxU / tileSize), 0, TileGrid - 1);
                int ty0 = Mathf.Clamp(Mathf.FloorToInt(minV / tileSize), 0, TileGrid - 1);
                int ty1 = Mathf.Clamp(Mathf.FloorToInt(maxV / tileSize), 0, TileGrid - 1);
                var triBounds = new Bounds(p0, Vector3.zero);
                triBounds.Encapsulate(p1);
                triBounds.Encapsulate(p2);
                for (int ty = ty0; ty <= ty1; ty++)
                {
                    for (int tx = tx0; tx <= tx1; tx++)
                    {
                        int ti = ty * TileGrid + tx;
                        if (tileUsed[ti]) tileBounds[ti].Encapsulate(triBounds);
                        else
                        {
                            tileBounds[ti] = triBounds;
                            tileUsed[ti] = true;
                        }
                    }
                }
            }

            IslandCount = islandIds.Count;
            TriangleCount = triCount;
            MinTexelWorld = texelCount > 0 ? minTexel : 0.004f;
            AverageTexelWorld = texelCount > 0 ? (float)(texelSum / texelCount) : 0.004f;

            if (bakeMesh == null)
                bakeMesh = new Mesh { name = source.name + "_PaintBake", hideFlags = HideFlags.DontSave };
            bakeMesh.Clear();
            bakeMesh.indexFormat = outPos.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            bakeMesh.vertices = outPos;
            bakeMesh.normals = outNrm;
            bakeMesh.SetUVs(0, outUV);
            bakeMesh.SetUVs(1, outFlow);
            bakeMesh.SetTriangles(outIdx, 0, false);
            bakeMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
        }

        /// <summary>Rasterises the bake mesh into the surface maps (with a 2-texel island gutter).</summary>
        public void Bake(Material bakeMaterial, float laneWidthWorld, float laneVariation, float worldScale)
        {
            if (bakeMesh == null || bakeMaterial == null) return;

            float laneLocal = Mathf.Max(laneWidthWorld / Mathf.Max(worldScale, 1e-5f), 1e-4f);
            float laneCut = Mathf.Lerp(0.62f, 0.52f, laneVariation);

            var cb = new CommandBuffer { name = "Graffiti Surface Bake" };
            var targets = new RenderTargetIdentifier[] { PosMap, NormalMap, FlowMap };
            cb.SetRenderTarget(targets, PosMap);
            cb.ClearRenderTarget(false, true, Color.clear);
            cb.SetGlobalVector(GravityLocalId, BakedGravityLocal);
            cb.SetGlobalFloat(LaneFreqId, 1f / (laneLocal * 1.5f));
            cb.SetGlobalFloat(LaneCutId, laneCut);

            float texel = 2f / resolution;
            for (int ring = 2; ring >= 1; ring--)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        cb.SetGlobalVector(UVOffsetId, new Vector4(dx * texel * ring, dy * texel * ring, 0, 0));
                        cb.DrawMesh(bakeMesh, Matrix4x4.identity, bakeMaterial, 0, 0);
                    }
                }
            }
            cb.SetGlobalVector(UVOffsetId, Vector4.zero);
            cb.DrawMesh(bakeMesh, Matrix4x4.identity, bakeMaterial, 0, 0);
            Graphics.ExecuteCommandBuffer(cb);
            cb.Release();

            BakedLaneWidth = laneWidthWorld;
            BakedLaneVariation = laneVariation;
        }

        public void Dispose()
        {
            foreach (var rt in new[] { paintA, paintB, stateA, stateB, mixA, mixB, Decision, Coats, PosMap, NormalMap, FlowMap })
            {
                if (rt == null) continue;
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
            if (bakeMesh != null) UnityEngine.Object.Destroy(bakeMesh);
            bakeMesh = null;
        }
    }
}
