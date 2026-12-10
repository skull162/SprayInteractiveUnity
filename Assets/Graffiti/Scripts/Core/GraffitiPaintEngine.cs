using System;
using UnityEngine;

namespace Graffiti
{
    /// <summary>
    /// Device-independent GPU paint engine. Receives world-space aerosol stamps, batches them per surface,
    /// dispatches localized stamp kernels and runs the fixed-rate wet paint / drip simulation.
    /// No per-pixel CPU work, no readbacks, no per-stamp allocations.
    /// </summary>
    public sealed class GraffitiPaintEngine : IDisposable
    {
        public const int MaxStampsPerDispatch = 256;

        readonly ComputeShader compute;
        readonly Material bakeMaterial;
        readonly int stampKernel;
        readonly int simulateKernel;
        readonly int meltKernel;
        readonly int decideKernel;
        readonly int rewetKernel;
        float oversprayReach = 2.4f;

        /// <summary>V0.5 wet paint interaction settings (set by GraffitiManager every frame).</summary>
        public WetPaintSettings WetPaint { get; set; } = new WetPaintSettings();
        readonly ComputeBuffer stampBuffer;
        readonly ComputeBuffer tileBuffer;
        readonly PaintStamp[] batch = new PaintStamp[MaxStampsPerDispatch];
        readonly uint[] tiles = new uint[PaintBufferSet.TileGrid * PaintBufferSet.TileGrid];

        QualityProfile quality;
        float simAccumulator;

        // Statistics (last frame)
        public int StampsLastFrame { get; private set; }
        /// <summary>Total stamps applied since the engine started (diagnostics / tests).</summary>
        public long TotalStamps { get; private set; }
        public int StampDispatchesLastFrame { get; private set; }
        public int TilesLastFrame { get; private set; }
        public int SimStepsLastFrame { get; private set; }
        public int SimulatingSurfaces { get; private set; }
        /// <summary>Melt dispatches in the last frame (0 when no transition is running).</summary>
        public int MeltStepsLastFrame { get; private set; }

        // ----------------------------------------------------------------------------------------------
        // Melt (animated clear) transition
        // ----------------------------------------------------------------------------------------------
        MeltTransitionSettings melt;
        Action meltComplete;
        float meltElapsed;
        float meltSeed;
        readonly System.Collections.Generic.List<PaintableSurface> meltSurfaces = new System.Collections.Generic.List<PaintableSurface>();

        /// <summary>True while the liquid melt clear transition runs (no new paint is deposited).</summary>
        public bool Melting { get; private set; }
        /// <summary>0..1 progress of the running transition.</summary>
        public float MeltProgress => Melting && melt != null ? Mathf.Clamp01(meltElapsed / melt.transitionDuration) : 0f;
        public float MeltElapsed => meltElapsed;

        /// <summary>
        /// Optional scope for clear / melt (multi-target scenes: only the active target's surfaces). Null = all surfaces.
        /// </summary>
        public Func<PaintableSurface, bool> SurfaceFilter { get; set; }

        bool InScope(PaintableSurface s) => SurfaceFilter == null || SurfaceFilter(s);

        /// <summary>True when any in-scope surface holds paint (painted since its last clear).</summary>
        public bool HasPaint
        {
            get
            {
                foreach (var s in PaintableSurface.Active)
                    if (s.buffers != null && !float.IsNegativeInfinity(s.lastPaintTime) && InScope(s)) return true;
                return false;
            }
        }

        /// <summary>True when the given surface holds paint.</summary>
        public static bool SurfaceHasPaint(PaintableSurface s) => s != null && s.buffers != null && !float.IsNegativeInfinity(s.lastPaintTime);

        /// <summary>
        /// Starts the melt transition. Ignored while one is already running (no overlapping transitions).
        /// <paramref name="onComplete"/> runs after every buffer has been cleared.
        /// </summary>
        public bool BeginMelt(MeltTransitionSettings settings, Action onComplete)
        {
            if (Melting) return false;
            melt = settings;
            melt.Validate();
            meltComplete = onComplete;
            meltElapsed = 0f;
            meltSeed = UnityEngine.Random.Range(0f, 97f);
            Melting = true;
            meltSurfaces.Clear();
            foreach (var s in PaintableSurface.Active)
            {
                s.queueCount = 0;
                if (s.buffers == null || float.IsNegativeInfinity(s.lastPaintTime) || !InScope(s)) continue;
                // The original artwork moves to the ping-pong partner buffer and stays untouched there for the whole
                // transition; each frame is rendered from it into the current buffer (no extra memory, no blur build-up).
                s.buffers.Swap();
                meltSurfaces.Add(s);
            }
            return true;
        }

        /// <summary>Emergency stop: ends the transition immediately and clears everything.</summary>
        public void AbortMelt()
        {
            if (!Melting) return;
            Melting = false;
            meltComplete = null;
            ClearSurfaces(meltSurfaces);
            meltSurfaces.Clear();
        }
        public QualityProfile Quality => quality;

        static class Ids
        {
            public static readonly int Paint = Shader.PropertyToID("_Paint");
            public static readonly int State = Shader.PropertyToID("_State");
            public static readonly int PaintIn = Shader.PropertyToID("_PaintIn");
            public static readonly int StateIn = Shader.PropertyToID("_StateIn");
            public static readonly int PaintOut = Shader.PropertyToID("_PaintOut");
            public static readonly int StateOut = Shader.PropertyToID("_StateOut");
            public static readonly int PosMap = Shader.PropertyToID("_PosMap");
            public static readonly int NormalMap = Shader.PropertyToID("_NormalMap");
            public static readonly int FlowMap = Shader.PropertyToID("_FlowMap");
            public static readonly int Stamps = Shader.PropertyToID("_Stamps");
            public static readonly int Tiles = Shader.PropertyToID("_Tiles");
            public static readonly int StampCount = Shader.PropertyToID("_StampCount");
            public static readonly int Resolution = Shader.PropertyToID("_Resolution");
            public static readonly int TileSize = Shader.PropertyToID("_TileSize");
            public static readonly int TilesPerRow = Shader.PropertyToID("_TilesPerRow");
            public static readonly int BlocksPerTileRow = Shader.PropertyToID("_BlocksPerTileRow");
            public static readonly int WorldScale = Shader.PropertyToID("_WorldScale");
            public static readonly int FlowRate = Shader.PropertyToID("_FlowRate");
            public static readonly int Hardness = Shader.PropertyToID("_Hardness");
            public static readonly int CoreDensity = Shader.PropertyToID("_CoreDensity");
            public static readonly int AerosolDensity = Shader.PropertyToID("_AerosolDensity");
            public static readonly int NoiseStrength = Shader.PropertyToID("_NoiseStrength");
            public static readonly int NoiseScale = Shader.PropertyToID("_NoiseScale");
            public static readonly int Grain = Shader.PropertyToID("_Grain");
            public static readonly int DropletOpacity = Shader.PropertyToID("_DropletOpacity");
            public static readonly int OversprayRadius = Shader.PropertyToID("_OversprayRadius");
            public static readonly int OversprayFalloff = Shader.PropertyToID("_OversprayFalloff");
            public static readonly int OversprayRandom = Shader.PropertyToID("_OversprayRandom");
            public static readonly int VolumeGain = Shader.PropertyToID("_VolumeGain");
            public static readonly int WetGain = Shader.PropertyToID("_WetGain");
            public static readonly int MaxVolume = Shader.PropertyToID("_MaxVolume");
            public static readonly int Dt = Shader.PropertyToID("_Dt");
            public static readonly int DryRate = Shader.PropertyToID("_DryRate");
            public static readonly int DripThreshold = Shader.PropertyToID("_DripThreshold");
            public static readonly int Residue = Shader.PropertyToID("_Residue");
            public static readonly int DripSpeed = Shader.PropertyToID("_DripSpeed");
            public static readonly int Viscosity = Shader.PropertyToID("_Viscosity");
            public static readonly int Lifetime = Shader.PropertyToID("_Lifetime");
            public static readonly int EnableDrips = Shader.PropertyToID("_EnableDrips");
            public static readonly int Variation = Shader.PropertyToID("_Variation");
            public static readonly int Gravity = Shader.PropertyToID("_Gravity");
            public static readonly int Mix = Shader.PropertyToID("_Mix");
            public static readonly int MixIn = Shader.PropertyToID("_MixIn");
            public static readonly int MixOut = Shader.PropertyToID("_MixOut");
            public static readonly int Decision = Shader.PropertyToID("_Decision");
            public static readonly int DecisionOut = Shader.PropertyToID("_DecisionOut");
            public static readonly int Coats = Shader.PropertyToID("_Coats");
            public static readonly int CoatsIn = Shader.PropertyToID("_CoatsIn");
            public static readonly int DripMode = Shader.PropertyToID("_DripMode");
            public static readonly int CoatsNeeded = Shader.PropertyToID("_CoatsNeeded");
            public static readonly int CoatGap = Shader.PropertyToID("_CoatGap");
            public static readonly int CoatMin = Shader.PropertyToID("_CoatMin");
            public static readonly int LayerResistance = Shader.PropertyToID("_LayerResistance");
            public static readonly int MixEnabled = Shader.PropertyToID("_MixEnabled");
            public static readonly int MixStrength = Shader.PropertyToID("_MixStrength");
            public static readonly int MixDuration = Shader.PropertyToID("_MixDuration");
            public static readonly int WetLifetime = Shader.PropertyToID("_WetLifetime");
            public static readonly int Diffusion = Shader.PropertyToID("_Diffusion");
            public static readonly int MergeStrength = Shader.PropertyToID("_MergeStrength");
            public static readonly int DryResistance = Shader.PropertyToID("_DryResistance");
            public static readonly int MaxLength = Shader.PropertyToID("_MaxLength");
            public static readonly int HeadSize = Shader.PropertyToID("_HeadSize");
            public static readonly int Taper = Shader.PropertyToID("_Taper");
            public static readonly int Waviness = Shader.PropertyToID("_Waviness");
            public static readonly int Cohesion = Shader.PropertyToID("_Cohesion");
            public static readonly int RewetLevel = Shader.PropertyToID("_RewetLevel");
            public static readonly int MeltProgress = Shader.PropertyToID("_MeltProgress");
            public static readonly int MeltTime = Shader.PropertyToID("_MeltTime");
            public static readonly int MeltDisp = Shader.PropertyToID("_MeltDisp");
            public static readonly int MeltTrail = Shader.PropertyToID("_MeltTrail");
            public static readonly int MeltVariation = Shader.PropertyToID("_MeltVariation");
            public static readonly int MeltDroplets = Shader.PropertyToID("_MeltDroplets");
            public static readonly int MeltDistortion = Shader.PropertyToID("_MeltDistortion");
            public static readonly int MeltThickness = Shader.PropertyToID("_MeltThickness");
            public static readonly int MeltDrain = Shader.PropertyToID("_MeltDrain");
            public static readonly int MeltSeed = Shader.PropertyToID("_MeltSeed");
            public static readonly int MeltGravityObj = Shader.PropertyToID("_MeltGravityObj");
        }

        // Internal calibration constants (deposit units). Tuned with the diagnostic sequence.
        const float BaseFlowRate = 40f;
        const float VolumeGain = 0.15f;
        const float WetGain = 0.07f;
        const float MaxVolume = 12f;
        const float TrailResidue = 0.22f;

        public GraffitiPaintEngine(ComputeShader compute, Shader bakeShader, QualityProfile quality)
        {
            if (compute == null) throw new ArgumentNullException(nameof(compute));
            if (bakeShader == null) throw new ArgumentNullException(nameof(bakeShader));
            this.compute = compute;
            this.quality = quality;
            bakeMaterial = new Material(bakeShader) { hideFlags = HideFlags.DontSave };
            stampKernel = compute.FindKernel("StampKernel");
            simulateKernel = compute.FindKernel("SimulateKernel");
            meltKernel = compute.FindKernel("MeltKernel");
            decideKernel = compute.FindKernel("DecideKernel");
            rewetKernel = compute.FindKernel("RewetKernel");
            stampBuffer = new ComputeBuffer(MaxStampsPerDispatch, PaintStamp.Stride, ComputeBufferType.Structured);
            tileBuffer = new ComputeBuffer(tiles.Length, sizeof(uint), ComputeBufferType.Structured);
        }

        public static bool IsSupported(out string reason)
        {
            if (!SystemInfo.supportsComputeShaders)
            {
                reason = "Compute shaders are not supported on this GPU / graphics API.";
                return false;
            }
            if (!SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGBHalf))
            {
                reason = "Random-write ARGBHalf render textures are not supported.";
                return false;
            }
            reason = null;
            return true;
        }

        public void SetQuality(QualityProfile profile)
        {
            if (profile.resolution == quality.resolution)
            {
                quality = profile;
                return;
            }
            quality = profile;
            foreach (var s in PaintableSurface.Active) s.ReleaseRuntime();
        }

        int ResolutionFor(PaintableSurface s)
        {
            return s.resolutionOverride > 0 ? Mathf.ClosestPowerOfTwo(s.resolutionOverride) : quality.resolution;
        }

        /// <summary>Allocates and bakes the surface buffers if needed.</summary>
        public void EnsureSurface(PaintableSurface s, BrushSettings settings, Material defaultOverlay)
        {
            if (s.buffers != null) return;
            var mesh = s.MeshFilter != null ? s.MeshFilter.sharedMesh : null;
            if (mesh == null) return;

            s.buffers = new PaintBufferSet(ResolutionFor(s), s.name);
            s.buffers.BuildBakeMesh(mesh, s.uvChannel, s.transform, Physics.gravity.sqrMagnitude > 0 ? Physics.gravity : Vector3.down);
            s.buffers.Bake(bakeMaterial, settings.dripWidth, settings.dripVariation, s.WorldScale);
            s.bakedRotation = s.transform.rotation;
            var overlayMat = s.overlayMaterial != null ? s.overlayMaterial : defaultOverlay;
            if (overlayMat != null)
                s.overlay = new PaintSurfaceRenderer(s, overlayMat);
            s.overlay?.Update(s.buffers, s.uvChannel);
        }

        /// <summary>
        /// Re-bakes the position / normal / flow maps after the surface mesh changed shape in place (same UV layout,
        /// e.g. a new physical canvas size). The paint and state buffers are kept: existing artwork is preserved.
        /// </summary>
        public void RebakeGeometry(PaintableSurface s, BrushSettings settings)
        {
            if (s == null || s.buffers == null || s.MeshFilter == null || s.MeshFilter.sharedMesh == null) return;
            s.buffers.BuildBakeMesh(s.MeshFilter.sharedMesh, s.uvChannel, s.transform, Physics.gravity.sqrMagnitude > 0 ? Physics.gravity : Vector3.down);
            s.buffers.Bake(bakeMaterial, settings.dripWidth, settings.dripVariation, s.WorldScale);
            s.bakedRotation = s.transform.rotation;
        }

        /// <summary>Queues a world-space stamp; it is applied on the GPU during the next <see cref="Tick"/>.</summary>
        public void Queue(PaintableSurface s, PaintStamp worldStamp, float time)
        {
            Transform t = s.transform;
            float scale = Mathf.Max(s.WorldScale, 1e-5f);
            worldStamp.position = t.InverseTransformPoint(worldStamp.position);
            worldStamp.axis = t.InverseTransformDirection(worldStamp.axis).normalized;
            worldStamp.radius /= scale;
            worldStamp.dropletSize /= scale;
            s.Enqueue(worldStamp);
            s.lastPaintTime = time;
        }

        public void Tick(float deltaTime, float time, BrushSettings settings, Material defaultOverlay)
        {
            StampsLastFrame = 0;
            StampDispatchesLastFrame = 0;
            TilesLastFrame = 0;
            SimStepsLastFrame = 0;
            SimulatingSurfaces = 0;

            var surfaces = PaintableSurface.Active;

            // Re-bake when drip lane settings change or the object was rotated.
            for (int i = 0; i < surfaces.Count; i++)
            {
                var s = surfaces[i];
                if (s.buffers == null)
                {
                    if (s.queueCount > 0) EnsureSurface(s, settings, defaultOverlay);
                    if (s.buffers == null) continue;
                }
                bool laneChanged = !Mathf.Approximately(s.buffers.BakedLaneWidth, settings.dripWidth) ||
                                   !Mathf.Approximately(s.buffers.BakedLaneVariation, settings.dripVariation);
                bool rotated = s.trackRotation && Quaternion.Angle(s.bakedRotation, s.transform.rotation) > 2f;
                if (rotated)
                {
                    s.buffers.BuildBakeMesh(s.MeshFilter.sharedMesh, s.uvChannel, s.transform, Physics.gravity.sqrMagnitude > 0 ? Physics.gravity : Vector3.down);
                    s.bakedRotation = s.transform.rotation;
                }
                if (laneChanged || rotated)
                    s.buffers.Bake(bakeMaterial, settings.dripWidth, settings.dripVariation, s.WorldScale);
            }

            MeltStepsLastFrame = 0;
            if (Melting)
            {
                // Transition: no stamps, no drip simulation - only the melt flow on painted surfaces.
                for (int i = 0; i < surfaces.Count; i++) surfaces[i].queueCount = 0;
                TickMelt(deltaTime);
                for (int i = 0; i < surfaces.Count; i++)
                {
                    var s = surfaces[i];
                    if (s.buffers != null) s.overlay?.Update(s.buffers, s.uvChannel);
                }
                return;
            }

            SetStampConstants(settings);
            for (int i = 0; i < surfaces.Count; i++)
                FlushStamps(surfaces[i]);

            Simulate(deltaTime, time, settings);

            for (int i = 0; i < surfaces.Count; i++)
            {
                var s = surfaces[i];
                if (s.buffers != null) s.overlay?.Update(s.buffers, s.uvChannel);
            }
        }

        void SetWetPaintConstants()
        {
            var w = WetPaint ?? (WetPaint = new WetPaintSettings());
            compute.SetFloat(Ids.MixEnabled, w.enableColorMixing ? 1f : 0f);
            compute.SetFloat(Ids.MixStrength, w.mixingStrength);
            compute.SetFloat(Ids.MixDuration, w.mixingDuration);
            compute.SetFloat(Ids.WetLifetime, w.wetPaintLifetime);
            compute.SetFloat(Ids.Diffusion, w.colorDiffusion);
            compute.SetFloat(Ids.MergeStrength, w.dripMergeStrength);
            compute.SetFloat(Ids.DryResistance, w.dryPaintResistance);
            compute.SetFloat(Ids.MaxLength, w.dripMaxLength);
            compute.SetFloat(Ids.HeadSize, w.dripHeadSize);
            compute.SetFloat(Ids.Taper, w.dripTaper);
            compute.SetFloat(Ids.Waviness, w.dripWaviness);
            compute.SetFloat(Ids.Cohesion, w.dripCohesion);
            compute.SetFloat(Ids.DripMode, w.dripMode == DripMode.Layered ? 1f : 0f);
            compute.SetFloat(Ids.CoatsNeeded, w.coatsToDrip);
            compute.SetFloat(Ids.CoatGap, w.coatGap);
            compute.SetFloat(Ids.CoatMin, w.minCoatThickness);
            compute.SetFloat(Ids.LayerResistance, w.layeredDripResistance);
        }

        void SetStampConstants(BrushSettings b)
        {
            SetWetPaintConstants();
            compute.SetFloat(Ids.FlowRate, BaseFlowRate * b.flowRate);
            compute.SetFloat(Ids.Hardness, Mathf.Clamp(b.hardness, 0f, 0.98f));
            compute.SetFloat(Ids.CoreDensity, b.coreDensity);
            compute.SetFloat(Ids.AerosolDensity, 0.12f * Mathf.Sqrt(Mathf.Max(b.coreDensity, 0.05f)));
            compute.SetFloat(Ids.NoiseStrength, b.noiseStrength);
            compute.SetFloat(Ids.NoiseScale, 2.2f);
            compute.SetFloat(Ids.Grain, 0.85f);
            compute.SetFloat(Ids.DropletOpacity, 0.95f);
            compute.SetFloat(Ids.OversprayRadius, b.oversprayRadius);
            compute.SetFloat(Ids.OversprayFalloff, b.oversprayFalloff);
            compute.SetFloat(Ids.OversprayRandom, b.oversprayRandomness);
            // Same formula as OversprayReach() in the shader: tile culling must cover the whole mist.
            oversprayReach = b.oversprayRadius * (1f + 0.4f * b.oversprayRandomness) * (1f + 0.5f * b.oversprayFalloff);
            compute.SetFloat(Ids.VolumeGain, VolumeGain);
            compute.SetFloat(Ids.WetGain, WetGain);
            compute.SetFloat(Ids.MaxVolume, MaxVolume);
        }

        void FlushStamps(PaintableSurface s)
        {
            if (s.queueCount == 0) return;
            var buffers = s.buffers;
            if (buffers == null)
            {
                s.queueCount = 0;
                return;
            }

            compute.SetTexture(stampKernel, Ids.Paint, buffers.Paint);
            compute.SetTexture(stampKernel, Ids.State, buffers.State);
            compute.SetTexture(stampKernel, Ids.Mix, buffers.Mix);
            compute.SetTexture(stampKernel, Ids.Coats, buffers.Coats);
            compute.SetTexture(stampKernel, Ids.PosMap, buffers.PosMap);
            compute.SetTexture(stampKernel, Ids.NormalMap, buffers.NormalMap);
            compute.SetTexture(stampKernel, Ids.FlowMap, buffers.FlowMap);
            compute.SetBuffer(stampKernel, Ids.Stamps, stampBuffer);
            compute.SetBuffer(stampKernel, Ids.Tiles, tileBuffer);
            compute.SetInt(Ids.Resolution, buffers.resolution);
            compute.SetInt(Ids.TileSize, buffers.TileSize);
            compute.SetInt(Ids.TilesPerRow, PaintBufferSet.TileGrid);
            compute.SetInt(Ids.BlocksPerTileRow, buffers.BlocksPerTileRow);
            compute.SetFloat(Ids.WorldScale, s.WorldScale);

            int offset = 0;
            while (offset < s.queueCount)
            {
                int n = Mathf.Min(MaxStampsPerDispatch, s.queueCount - offset);
                Array.Copy(s.queue, offset, batch, 0, n);
                offset += n;

                // Conservative object-space bounds of everything this batch can touch.
                Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 max = -min;
                for (int i = 0; i < n; i++)
                {
                    ref var st = ref batch[i];
                    float reach = st.radius * Mathf.Max(Mathf.Max(3.6f, 3.4f * st.spread), 1.2f * oversprayReach) * Mathf.Max(st.reachScale, 1f) + 0.05f / Mathf.Max(s.WorldScale, 1e-5f);
                    Vector3 r = new Vector3(reach, reach, reach);
                    min = Vector3.Min(min, st.position - r);
                    max = Vector3.Max(max, st.position + r);
                }

                int tileCount = 0;
                for (int ti = 0; ti < tiles.Length; ti++)
                {
                    if (!buffers.tileUsed[ti]) continue;
                    var tb = buffers.tileBounds[ti];
                    Vector3 tmin = tb.min, tmax = tb.max;
                    if (tmax.x < min.x || tmin.x > max.x || tmax.y < min.y || tmin.y > max.y || tmax.z < min.z || tmin.z > max.z)
                        continue;
                    tiles[tileCount++] = (uint)ti;
                }
                if (tileCount == 0) continue;

                stampBuffer.SetData(batch, 0, 0, n);
                tileBuffer.SetData(tiles, 0, 0, tileCount);
                compute.SetInt(Ids.StampCount, n);
                int blocks = buffers.BlocksPerTileRow * buffers.BlocksPerTileRow;
                compute.Dispatch(stampKernel, tileCount, blocks, 1);

                StampDispatchesLastFrame++;
                TilesLastFrame += tileCount;
            }
            StampsLastFrame += s.queueCount;
            TotalStamps += s.queueCount;
            s.queueCount = 0;
        }

        void Simulate(float deltaTime, float time, BrushSettings b)
        {
            // Surfaces are simulated only while paint can still be wet: drying time (bounded by the wet lifetime when
            // mixing is on) + drip lifetime. Fully dried surfaces are skipped.
            float dryTime = 1f / Mathf.Max(b.dryingSpeed, 0.01f);
            if (WetPaint != null && WetPaint.enableColorMixing) dryTime = Mathf.Min(dryTime, WetPaint.wetPaintLifetime);
            float activeWindow = dryTime + b.maxDripLifetime + 1f;
            var all = PaintableSurface.Active;
            for (int i = 0; i < all.Count; i++)
                if (all[i].buffers != null && time - all[i].lastPaintTime <= activeWindow) SimulatingSurfaces++;

            float tick = 1f / Mathf.Max(quality.simulationRate, 1f);
            simAccumulator = Mathf.Min(simAccumulator + deltaTime, tick * 3f);
            int ticks = 0;
            while (simAccumulator >= tick && ticks < 2)
            {
                simAccumulator -= tick;
                ticks++;
            }
            if (ticks == 0) return;

            float maxSpeed = b.dripSpeed * Mathf.Max(b.gravityStrength, 0.01f) * (1f + b.dripVariation) / (1f + b.viscosity);

            compute.SetFloat(Ids.DryRate, b.dryingSpeed);
            compute.SetFloat(Ids.DripThreshold, b.dripThreshold);
            compute.SetFloat(Ids.Residue, TrailResidue);
            compute.SetFloat(Ids.DripSpeed, b.dripSpeed);
            compute.SetFloat(Ids.Viscosity, b.viscosity);
            compute.SetFloat(Ids.Lifetime, b.maxDripLifetime);
            compute.SetFloat(Ids.EnableDrips, b.enableDrips ? 1f : 0f);
            compute.SetFloat(Ids.Variation, b.dripVariation);
            compute.SetFloat(Ids.Gravity, b.gravityStrength);

            var surfaces = PaintableSurface.Active;
            for (int i = 0; i < surfaces.Count; i++)
            {
                var s = surfaces[i];
                var buffers = s.buffers;
                if (buffers == null || time - s.lastPaintTime > activeWindow) continue;

                float texelsPerSecond = maxSpeed / Mathf.Max(buffers.MinTexelWorld, 1e-5f);
                int substeps = Mathf.Clamp(Mathf.CeilToInt(texelsPerSecond * tick / 0.9f), 1, 6);
                float dt = tick / substeps;
                compute.SetFloat(Ids.Dt, dt);
                compute.SetInt(Ids.Resolution, buffers.resolution);
                compute.SetFloat(Ids.WorldScale, s.WorldScale);
                foreach (int kernel in new[] { decideKernel, simulateKernel })
                {
                    compute.SetTexture(kernel, Ids.PosMap, buffers.PosMap);
                    compute.SetTexture(kernel, Ids.NormalMap, buffers.NormalMap);
                    compute.SetTexture(kernel, Ids.FlowMap, buffers.FlowMap);
                }
                compute.SetTexture(decideKernel, Ids.DecisionOut, buffers.Decision);
                compute.SetTexture(simulateKernel, Ids.Decision, buffers.Decision);
                compute.SetTexture(simulateKernel, Ids.Coats, buffers.Coats);
                compute.SetTexture(decideKernel, Ids.CoatsIn, buffers.Coats);
                int groups = Mathf.CeilToInt(buffers.resolution / 8f);

                for (int k = 0; k < ticks * substeps; k++)
                {
                    // Pass 1: every texel decides where its liquid goes (one destination).
                    compute.SetTexture(decideKernel, Ids.StateIn, buffers.State);
                    compute.SetTexture(decideKernel, Ids.MixIn, buffers.Mix);
                    compute.Dispatch(decideKernel, groups, groups, 1);
                    // Pass 2: gather from all neighbours that chose this texel; mixing, diffusion, drying.
                    compute.SetTexture(simulateKernel, Ids.PaintIn, buffers.Paint);
                    compute.SetTexture(simulateKernel, Ids.StateIn, buffers.State);
                    compute.SetTexture(simulateKernel, Ids.MixIn, buffers.Mix);
                    compute.SetTexture(simulateKernel, Ids.PaintOut, buffers.PaintNext);
                    compute.SetTexture(simulateKernel, Ids.StateOut, buffers.StateNext);
                    compute.SetTexture(simulateKernel, Ids.MixOut, buffers.MixNext);
                    compute.Dispatch(simulateKernel, groups, groups, 1);
                    buffers.Swap();
                    SimStepsLastFrame++;
                }
            }
        }

        void TickMelt(float deltaTime)
        {
            // Clamp the step so a hitch cannot skip the animation; the look itself depends only on elapsed time.
            meltElapsed += Mathf.Min(Mathf.Max(deltaTime, 0f), 0.05f);
            float D = melt.transitionDuration;
            float sNorm = Mathf.Clamp01(meltElapsed / D);
            if (meltElapsed >= D)
            {
                Melting = false;
                ClearSurfaces(meltSurfaces);                 // stage 4: full reset of pigment, wetness, volume, drips
                meltSurfaces.Clear();
                var done = meltComplete;
                meltComplete = null;
                done?.Invoke();
                return;
            }

            float flow = melt.meltSpeed * melt.gravityStrength / (1f + 0.8f * melt.liquidViscosity);
            float heights = MeltTransitionSettings.Displacement(sNorm) * flow;
            compute.SetFloat(Ids.MeltProgress, sNorm);
            compute.SetFloat(Ids.MeltTime, meltElapsed * 3f / D);
            compute.SetFloat(Ids.MeltVariation, melt.flowVariation);
            compute.SetFloat(Ids.MeltDroplets, melt.dropletDensity);
            compute.SetFloat(Ids.MeltThickness, melt.liquidThickness);
            compute.SetFloat(Ids.MeltDrain, MeltTransitionSettings.Drain(sNorm));
            compute.SetFloat(Ids.MeltSeed, meltSeed);

            for (int i = 0; i < meltSurfaces.Count; i++)
            {
                var s = meltSurfaces[i];
                var b = s.buffers;
                if (b == null) continue;
                compute.SetInt(Ids.Resolution, b.resolution);
                compute.SetFloat(Ids.MeltDisp, heights * b.resolution);
                compute.SetFloat(Ids.WorldScale, s.WorldScale);
                Vector3 gObj = s.transform.InverseTransformDirection(Physics.gravity.sqrMagnitude > 0 ? Physics.gravity : Vector3.down).normalized;
                compute.SetVector(Ids.MeltGravityObj, gObj);
                compute.SetFloat(Ids.MeltTrail, melt.dripLength * 0.09f * b.resolution * (1f + 0.5f * melt.liquidViscosity));
                compute.SetFloat(Ids.MeltDistortion, melt.horizontalDistortion * 0.006f * b.resolution);
                compute.SetTexture(meltKernel, Ids.PosMap, b.PosMap);
                compute.SetTexture(meltKernel, Ids.FlowMap, b.FlowMap);
                compute.SetTexture(meltKernel, Ids.PaintIn, b.PaintNext);   // original artwork (untouched)
                compute.SetTexture(meltKernel, Ids.StateIn, b.StateNext);
                compute.SetTexture(meltKernel, Ids.PaintOut, b.Paint);      // displayed frame
                compute.SetTexture(meltKernel, Ids.StateOut, b.State);
                int groups = Mathf.CeilToInt(b.resolution / 8f);
                compute.Dispatch(meltKernel, groups, groups, 1);
                MeltStepsLastFrame++;
            }
        }

        /// <summary>Clears every in-scope surface (all surfaces when no <see cref="SurfaceFilter"/> is set).</summary>
        public void ClearAll()
        {
            foreach (var s in PaintableSurface.Active)
                if (InScope(s)) ClearSurface(s);
        }

        /// <summary>
        /// Live preview: re-liquefies the existing paint of every in-scope surface (wetness = level, drip clock and wet age
        /// restarted) and wakes its simulation, so changed liquid / mixing / drip settings act on it right away.
        /// Pigment, coverage and volume stay as they are. One full-texture dispatch per painted surface. Returns the
        /// number of surfaces affected (0 while the melt clear runs).
        /// </summary>
        public int RewetExisting(float level, float time)
        {
            if (Melting) return 0;
            SetWetPaintConstants();
            int n = 0;
            foreach (var s in PaintableSurface.Active)
            {
                var b = s.buffers;
                if (b == null || float.IsNegativeInfinity(s.lastPaintTime) || !InScope(s)) continue;
                compute.SetInt(Ids.Resolution, b.resolution);
                compute.SetFloat(Ids.RewetLevel, level);
                compute.SetTexture(rewetKernel, Ids.PosMap, b.PosMap);
                compute.SetTexture(rewetKernel, Ids.Paint, b.Paint);
                compute.SetTexture(rewetKernel, Ids.State, b.State);
                compute.SetTexture(rewetKernel, Ids.Mix, b.Mix);
                int groups = Mathf.CeilToInt(b.resolution / 8f);
                compute.Dispatch(rewetKernel, groups, groups, 1);
                s.lastPaintTime = time;                  // keeps the surface inside the simulation window
                n++;
            }
            return n;
        }

        /// <summary>Drops stamps queued this frame but not yet applied (e.g. when painting is suspended mid-frame).</summary>
        public void DiscardQueuedStamps()
        {
            foreach (var s in PaintableSurface.Active) s.queueCount = 0;
        }

        /// <summary>Clears every surface regardless of the scope (operator "clear all targets").</summary>
        public void ClearEverySurface()
        {
            if (Melting) AbortMelt();
            foreach (var s in PaintableSurface.Active) ClearSurface(s);
        }

        void ClearSurfaces(System.Collections.Generic.List<PaintableSurface> list)
        {
            foreach (var s in list) if (s != null) ClearSurface(s);
        }

        static void ClearSurface(PaintableSurface s)
        {
            s.queueCount = 0;
            s.buffers?.Clear();
            s.lastPaintTime = float.NegativeInfinity;
        }

        public void Dispose()
        {
            foreach (var s in PaintableSurface.Active) s.ReleaseRuntime();
            stampBuffer?.Release();
            tileBuffer?.Release();
            if (bakeMaterial != null) UnityEngine.Object.Destroy(bakeMaterial);
        }
    }
}
