using UnityEngine;

namespace Graffiti
{
    /// <summary>
    /// Turns spray input (any <see cref="ISprayInputProvider"/>) into stamps for the paint engine:
    /// raycasts paintable surfaces, interpolates strokes, applies the nozzle distance model and
    /// drives the aerosol particles and the spray cursor.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class SprayController : MonoBehaviour
    {
        public GraffitiManager manager;
        public Camera aimCamera;
        [Tooltip("Component implementing ISprayInputProvider (mouse by default).")]
        public MonoBehaviour inputProviderBehaviour;
        public SprayRaycaster raycaster = new SprayRaycaster();
        public SprayParticleController particles;
        public SprayCursor cursor;
        [Tooltip("Stamp spacing as a fraction of the brush radius.")]
        [Range(0.05f, 1f)] public float stampSpacing = 0.2f;
        [Tooltip("Brush size multiplier per mouse wheel notch.")]
        public float sizeStep = 1.12f;
        [Tooltip("Hue degrees per metre of stroke when hue cycling is enabled.")]
        public float hueCycleRate = 160f;
        [Tooltip("Distance / angle model used when the input reports a physically tracked nozzle (6DoF). " +
                 "Mouse and 3DoF input use the V0.1 virtual distance model.")]
        public PhysicalSprayModel physicalSpray = new PhysicalSprayModel();
        [Tooltip("V0.4: calibrated physical canvas. Tracked (6DoF) hits on its surface are verified against the " +
                 "mathematical ray-plane intersection and rejected outside the canvas / beyond its max spray distance.")]
        public Graffiti.Calibration.PhysicalCanvasDefinition physicalCanvas;
        [Tooltip("When set (calibration wizard, mouse display mapping), nothing is painted; artwork is untouched.")]
        public bool paintingSuspended;


        [Header("PS Move Dropout Simulation")]
        public bool simulatePSMoveDropout = false;

        [Range(0.1f, 5f)]
        public float dropoutInterval = 0.7f;

        [Range(0.01f, 2f)]
        public float dropoutDuration = 0.15f;

        readonly AerosolBrush brush = new AerosolBrush();
        readonly StrokeInterpolator interpolator = new StrokeInterpolator();
        readonly StrokeInterpolator.Sample[] samples = new StrokeInterpolator.Sample[96];
        ISprayInputProvider provider;
        ISprayInputProvider overrideProvider;
        float lastReportedDistance = -1f;

        public SprayInputState LastInput { get; private set; }
        public bool IsSpraying { get; private set; }
        public bool HasAim { get; private set; }
        public SprayHit LastHit { get; private set; }
        public string Status { get; private set; } = "Idle";
        public AerosolBrush Brush => brush;
        /// <summary>True when the last frame used the physical (tracked nozzle) model.</summary>
        public bool PhysicalMode { get; private set; }
        public float LastDistance { get; private set; }
        public float LastRadius { get; private set; }
        public float LastIncidenceDegrees { get; private set; }
        public float LastElongation { get; private set; } = 1f;
        public float LastAmountScale { get; private set; } = 1f;
        public ISprayInputProvider ActiveProvider => overrideProvider ?? provider;
        /// <summary>Last analytic canvas intersection for tracked input (valid only when PhysicalMode and the ray met the canvas plane).</summary>
        public Graffiti.Calibration.CanvasHit LastCanvasHit { get; private set; }
        /// <summary>Distance between the collider hit and the analytic ray-plane hit (mm); NaN when not compared.</summary>
        public float LastPlaneColliderDeltaMm { get; private set; } = float.NaN;

        void Awake()
        {
            provider = inputProviderBehaviour as ISprayInputProvider;
            if (provider == null) provider = GetComponent<MouseSprayInputProvider>();
            if (provider == null) provider = gameObject.AddComponent<MouseSprayInputProvider>();
            if (aimCamera == null) aimCamera = Camera.main;
            if (manager == null) manager = GetComponent<GraffitiManager>();
        }

        /// <summary>
        /// Replaces the primary input device (used by <c>SprayInputRouter</c>). Ends the current stroke so the
        /// switch can never bridge two devices with a paint line; artwork and brush settings are untouched.
        /// </summary>
        public void SetPrimaryProvider(ISprayInputProvider p)
        {
            if (p == null || p == provider) return;
            provider = p;
            interpolator.Reset();
            IsSpraying = false;
            if (particles != null) particles.SetEmitting(false);
        }

        public ISprayInputProvider PrimaryProvider => provider;

        /// <summary>Temporarily route input from another provider (diagnostics). Pass null to restore.</summary>
        public void SetOverrideProvider(ISprayInputProvider p)
        {
            overrideProvider = p;
            interpolator.Reset();
        }

        public float VirtualDistance
        {
            get => ActiveProvider is IVirtualDistanceProvider v ? v.VirtualDistance : manager.nozzle.defaultDistance;
            set
            {
                if (ActiveProvider is IVirtualDistanceProvider v) v.VirtualDistance = manager.nozzle.ClampDistance(value);
                if (provider is IVirtualDistanceProvider p && p != ActiveProvider) p.VirtualDistance = manager.nozzle.ClampDistance(value);
            }
        }

        void Update()
        {
            if (manager == null || !manager.IsReady)
            {
                Status = manager != null && !string.IsNullOrEmpty(manager.InitError) ? manager.InitError : "Engine not ready";
                return;
            }
            if (aimCamera == null) aimCamera = Camera.main;

            var active = ActiveProvider;
            var nozzle = manager.nozzle;
            var settings = manager.brush;
            var state = active != null && active.IsAvailable ? active.ReadState(aimCamera, nozzle) : SprayInputState.Invalid;
            LastInput = state;

            if (state.brushSizeDelta != 0f)
            {
                settings.brushSize = Mathf.Clamp(settings.brushSize * Mathf.Pow(sizeStep, state.brushSizeDelta), 0.01f, 0.6f);
                manager.NotifySettingsChanged();
            }

            if (state.virtualNozzle && !Mathf.Approximately(state.sprayDistance, lastReportedDistance))
            {
                lastReportedDistance = state.sprayDistance;
                manager.NotifySettingsChanged();
            }

            SprayHit hit = default;
            bool hasAim = state.valid && raycaster.Cast(state.aimRay, out hit);
            bool physical = !state.virtualNozzle;
            LastPlaneColliderDeltaMm = float.NaN;
            if (state.valid && physical && physicalCanvas != null)
            {
                bool planeOk = physicalCanvas.IntersectRay(state.aimRay.origin, state.aimRay.direction, out var ch);
                LastCanvasHit = ch;
                if (hasAim && hit.surface != null && hit.surface == physicalCanvas.surface)
                {
                    if (planeOk) LastPlaneColliderDeltaMm = Vector3.Distance(ch.world, hit.point) * 1000f;
                    // No paint behind the controller, outside the calibrated canvas or beyond the effective distance.
                    if (!planeOk || (physicalCanvas.enforceBounds && (!ch.inside || ch.distance > physicalCanvas.maxEffectiveSprayDistance + physicalSpray.fadeDistance)))
                        hasAim = false;
                }
            }

            bool isPSMove = active != null &&
                active.ProviderName.StartsWith("PS Move");

            bool dropout = simulatePSMoveDropout &&
                isPSMove &&
                Mathf.Repeat(
                    Time.unscaledTime,
                    dropoutInterval + dropoutDuration
                ) < dropoutDuration;

            if (dropout)
                hasAim = false;

            HasAim = hasAim;

            if (hasAim) LastHit = hit;

            float distance = 0f;
            PhysicalMode = physical;
            PhysicalSprayModel.Result phys = default;
            float cursorRadius;
            if (physical)
            {
                // Tracked nozzle: measured distance and incidence drive the brush (true 6DoF).
                distance = hasAim ? hit.distance : 0f;
                phys = hasAim ? physicalSpray.Evaluate(distance, state.aimRay.direction, hit.normal, settings.brushSize) : default;
                cursorRadius = hasAim ? phys.radius : physicalSpray.RadiusAt(physicalSpray.referenceDistance, settings.brushSize);
                LastIncidenceDegrees = phys.incidenceDegrees;
                LastElongation = hasAim ? phys.elongation : 1f;
                LastAmountScale = hasAim ? phys.amountScale : 0f;
            }
            else
            {
                if (hasAim) distance = state.sprayDistance;
                cursorRadius = AerosolBrush.RadiusAt(settings, nozzle, hasAim ? distance : nozzle.defaultDistance);
                LastIncidenceDegrees = 0f;
                LastElongation = 1f;
                LastAmountScale = 1f;
            }
            LastDistance = distance;
            LastRadius = cursorRadius;

            // During the melt clear transition input is still read (cursor, tracking, buttons) but nothing is deposited.
            // After a clear the trigger must be seen released once before painting resumes (any input device).
            if (awaitingTriggerRelease && !state.trigger) awaitingTriggerRelease = false;
            bool spraying = !paintingSuspended && !manager.IsClearing && !awaitingTriggerRelease && hasAim && state.trigger && !state.blockedByUI && state.pressure > 0.001f && (!physical || phys.amountScale > 1e-4f);
            IsSpraying = spraying;

            if (manager.IsClearing) Status = $"Clearing canvas (melt {manager.ClearProgress * 100f:F0}%)";
            else if (!state.valid) Status = $"{active?.ProviderName ?? "No input"}: no signal";
            else if (state.blockedByUI) Status = $"{active.ProviderName}: UI";
            else if (!hasAim) Status = $"{active.ProviderName}: off surface";
            else Status = spraying ? $"{active.ProviderName}: SPRAYING on {hit.surface.name}" : $"{active.ProviderName}: aiming at {hit.surface.name}";

            if (cursor != null)
            {
                bool show = hasAim && !state.blockedByUI && manager.showCursor;
                cursor.Show(show, hit.point, hit.normal, cursorRadius, manager.CurrentColor);
            }

            if (!spraying)
            {
                // Invalid input, leaving the surface or releasing the trigger ends the stroke: no bridging.
                interpolator.Reset();
                if (particles != null) particles.SetEmitting(false);
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            float emit = dt * state.pressure;
            float radius = cursorRadius;
            int n = interpolator.Build(state.aimRay, hit.point, hit.surface, distance, emit, radius * stampSpacing, samples);
            int maxDroplets = manager.Quality.maxDropletsPerStamp;
            float strokeStart = interpolator.StrokeLength;

            for (int i = 0; i < n; i++)
            {
                var sample = samples[i];
                SprayHit h;
                if (i == n - 1) h = hit;
                else if (!raycaster.Cast(sample.ray, out h) || h.surface != hit.surface) continue;

                Color color = manager.CurrentColor;
                if (settings.hueCycle)
                {
                    Color.RGBToHSV(color, out float hh, out float ss, out float vv);
                    hh = Mathf.Repeat(hh + (strokeStart + i * radius * stampSpacing) * hueCycleRate / 360f, 1f);
                    color = Color.HSVToRGB(hh, Mathf.Max(ss, 0.85f), vv);
                }

                PaintStamp stamp;
                if (physical)
                {
                    // Each interpolated sample has its own nozzle origin and direction (translation strokes).
                    var p = physicalSpray.Evaluate(h.distance, sample.ray.direction, h.normal, settings.brushSize);
                    if (p.amountScale <= 1e-4f) continue;
                    // Oblique stamps: the elongated halo reaches further across the surface (reach ~ 1/cos) and
                    // further along the spray axis (depth ~ tan) than a perpendicular stamp.
                    float cosEff = Mathf.Max(Vector3.Dot(-p.axis, h.normal), 0.05f);
                    float tanEff = Mathf.Sqrt(Mathf.Max(1f - cosEff * cosEff, 0f)) / cosEff;
                    stamp = brush.BuildPhysical(h.point, p.axis, p.t, p.radius, sample.amount * p.amountScale, p.elongation * 1.1f,
                                                1f + 1.8f * tanEff, color, settings, nozzle, maxDroplets);
                }
                else
                {
                    stamp = brush.Build(h.point, sample.ray.direction, sample.distance, sample.amount, color, settings, nozzle, maxDroplets);
                }
                manager.Engine.Queue(h.surface, stamp, Time.time);
            }

            if (particles != null)
            {
                Vector3 nozzlePos = state.virtualNozzle ? hit.point - state.aimRay.direction * distance : state.aimRay.origin;
                particles.SetEmitting(settings.particles);
                particles.Emit(nozzlePos, hit.point, radius * settings.aerosolSpread, manager.CurrentColor, dt, manager.Quality.particleScale);
            }
        }

        GraffitiManager subscribed;

        void OnEnable()
        {
            if (manager == null) manager = GetComponent<GraffitiManager>();
            subscribed = manager;
            if (subscribed != null)
            {
                subscribed.ClearStarted += OnClearStarted;
                subscribed.Cleared += OnCleared;
            }
        }

        void OnClearStarted()
        {
            interpolator.Reset();
            IsSpraying = false;
            if (particles != null) particles.SetEmitting(false);
            RequireFreshTrigger();
        }

        /// <summary>After a clear the trigger must be released and pressed again before painting resumes.</summary>
        void OnCleared()
        {
            interpolator.Reset();
            RequireFreshTrigger();
        }

        bool awaitingTriggerRelease;

        /// <summary>Ends any stroke and requires the trigger to be released and pressed again (any input device).</summary>
        public void RequireFreshTrigger()
        {
            interpolator.Reset();
            awaitingTriggerRelease = true;
            (ActiveProvider as IFreshActivation)?.RequireFreshActivation();
            if (provider != ActiveProvider) (provider as IFreshActivation)?.RequireFreshActivation();
        }

        void OnDisable()
        {
            if (subscribed != null)
            {
                subscribed.ClearStarted -= OnClearStarted;
                subscribed.Cleared -= OnCleared;
                subscribed = null;
            }
            interpolator.Reset();
            if (particles != null) particles.SetEmitting(false);
        }
    }
}
