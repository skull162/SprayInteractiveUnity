# Interactive Graffiti — V0.1

Real-time GPU aerosol paint for Unity 6000.6 (URP 17.6, Forward+). The paint sprays as layered aerosol: a dense core, a grainy falloff, micro droplets and overspray. It builds up wet paint, runs into gravity drips, dries, and stays attached to flat walls and curved meshes.

## Liquid melt clear

Clear Canvas melts the actual artwork down the surface on the GPU over 3 s, then resets all paint buffers. C, Delete, the CLEAR button and the PS Move PS-hold use it. Shift+C or Shift+Delete clears instantly. See [Melt_Clear_Transition.md](Melt_Clear_Transition.md).

## V0.4: Physical canvas calibration

V0.4 registers a real screen or wall with the virtual canvas. It covers:

- mouse display mapping
- physical point registration
- ray-based calibration
- validation accuracy
- tracking coverage heatmap
- calibration profiles
- display configuration

All of it is documented in [V04_Physical_Calibration.md](V04_Physical_Calibration.md). Scenes: `Graffiti_V04.unity` and `Calibration_Diagnostics_V04.unity`. Press F7 for the calibration panel and F8 for presentation mode.

## V0.3: 6DoF spatial tracking

The tracked physical nozzle, physical distance and angle spray, tracking diagnostics and the tracking profile are documented in [V03_Spatial_Tracking.md](V03_Spatial_Tracking.md). Scenes: `Graffiti_V03.unity`, `Graffiti_3D_V03.unity` and `PSMove_6DoF_Diagnostics_V03.unity`.

## V0.2: PS Move

PS Move orientation aiming (3DoF), a PS Move diagnostics scene and Mouse / PS Move / Automatic input switching are documented in [V02_PSMove_Integration.md](V02_PSMove_Integration.md). Scenes: `Graffiti_V02.unity` and `PSMove_Diagnostics_V02.unity`.

## Quick start

1. Open `Assets/Graffiti/Scenes/Graffiti_V01.unity` (wall) or `Graffiti_3D_V01.unity` (vehicle + pillar).
2. Press Play.

| Input | Action |
|---|---|
| Mouse | Aim |
| Hold LMB | Spray |
| Wheel | Brush size |
| Shift + Wheel | Virtual spray distance |
| 1–9, 0 | Palette colours |
| C | Clear |
| H | Hide UI (presentation mode) |
| R | Reset brush to preset |
| P | Toggle projection look |
| F1 / F2 | Wall / 3D scene |
| F5 | Run the diagnostic painting sequence |
| 3D scene | Right-drag orbit, Ctrl + Wheel zoom, middle-drag pan, arrows orbit, O auto-orbit |

## Editor menu

- **Tools > Graffiti > Build V0.1 Wall Scene / Build V0.1 3D Scene**: regenerates the scene, materials, textures, meshes, presets, layer and build settings. Safe to run repeatedly.
- **Tools > Graffiti > Rebuild Default Presets**: overwrites the five preset assets with their default values.
- **Tools > Graffiti > Run Diagnostics**: checks shaders, compute kernels, materials, presets, the layer, build settings, every scene reference and UV overlap. Writes `DiagnosticsReport.txt`.
- **Tools > Graffiti > Run Visual Diagnostic Sequence (Play Mode)**: same as F5.

## Architecture

```
Input device ──► ISprayInputProvider ──► SprayController ──► AerosolBrush ──► GraffitiPaintEngine ──► GPU
 (Mouse / Scripted /       SprayInputState      raycast, StrokeInterpolator,   PaintStamp           StampKernel (tiles)
  PS Move later)                                distance model, particles,     queue per surface    SimulateKernel (ping-pong)
                                                cursor                                              PaintSurfaceRenderer overlay
```

| Folder | Contents |
|---|---|
| `Scripts/Core` | `GraffitiManager` (owner, hotkeys, palette, presets, quality), `GraffitiPaintEngine` (batching, dispatch, simulation scheduling), `PaintableSurface`, `PaintBufferSet` (RenderTextures, UV-space bake, tile culling), `BrushSettings` / `SprayNozzleSettings` / `QualityProfile`, `SprayBrushPreset`, `PaintStamp`, `GraffitiDiagnosticSequence` |
| `Scripts/Input` | `ISprayInputProvider` + `SprayInputState`, `MouseSprayInputProvider`, `ScriptedSprayInputProvider`, `SprayRaycaster`, `SprayController`, `OrbitCameraController` |
| `Scripts/Simulation` | `AerosolBrush` (nozzle model → stamps), `StrokeInterpolator`, `SprayParticleController` |
| `Scripts/Rendering` | `PaintSurfaceRenderer` (overlay renderer), `SprayCursor` |
| `Scripts/UI` | `GraffitiUIController` (built from code, bound live to settings), `PerformanceMonitor` |
| `Scripts/Editor` | `GraffitiSceneBuilder`, `GraffitiAssetBuilder`, `GraffitiDiagnosticTools`, `GraffitiProceduralMeshes`, `GraffitiTextureGenerator` |
| `ComputeShaders` | `PaintSimulation.compute`: `StampKernel` and `SimulateKernel` |
| `Shaders` | `GraffitiPaintOverlay`, `GraffitiSurfaceBake`, `GraffitiSprayParticle`, `GraffitiSprayCursor`, `GraffitiCommon.hlsl` |
| `Tests` | EditMode tests: frame-rate-independent emission, gap-free interpolation, distance model, determinism, stamp layout |

### GPU buffers (per paintable surface, UV space, default 2048²)

| Texture | Format | Channels |
|---|---|---|
| Paint A/B | RGBA16F | rgb = linear pigment, a = coverage |
| State A/B | RGBA16F | r = paint volume/thickness, g = wetness, b = drip travel age, a = drip-trail flag |
| PosMap | RGBA32F | object-space position; w = covered + per-lane drip speed variation |
| NormalMap | RGBA8 | object-space normal; a = drip-lane strength |
| FlowMap | RGBA16F | gravity direction projected into each triangle's UV frame (length = slope), texel world size, UV island id |

The surface maps are rasterised once by drawing the mesh in UV space with a 2-texel gutter. They are re-baked only when the object rotates or the drip width or variation changes.

### Stamping (aerosol brush)

`StampKernel` runs only on the 32×32 UV tiles whose object-space bounds intersect the frame's stamps. It is batched up to 256 stamps per dispatch, with no full-texture passes and no readbacks. For each texel it uses the baked object-space position, so the spray is measured in world metres on the plane perpendicular to the spray axis. As a result the brush is undistorted on curved meshes, crosses UV seams correctly, and elongates naturally at grazing angles. Back-facing texels are rejected.

Layers:
- **A. Dense core**: the boundary is perturbed by surface-anchored fbm noise plus a per-stamp angular wobble.
- **B. Aerosol falloff**: deposited through a mostly static per-texel grain, so accumulated mist stays speckled instead of becoming an airbrush blur.
- **C. Micro droplets**: seeded per stamp, with a Gaussian radial distribution and mostly small sizes plus rare large ones. Their count follows emitted spray time.
- **D. Overspray**: sparse low-alpha speckles out to `oversprayRadius`.

Colours are composited with "over" blending, so overlapping colours stay vivid instead of turning muddy.

Emission is time based. Each frame's spray time is split across the interpolated samples, so paint per second doesn't depend on frame rate or stroke speed. Moving fast spreads the same paint thinner, and holding still builds density, thickness and wetness. The aim ray is interpolated and re-raycast for each sample, so fast strokes have no gaps, even on curved geometry. Leaving the surface, invalid input or releasing the trigger resets interpolation.

### Wet paint and drips

`SimulateKernel` runs at a fixed rate (20/30/60 Hz by quality, or `simulationRateOverride`), with automatic sub-steps when drips move faster than one texel per step. It is skipped entirely once every surface has dried.

- Paint whose volume exceeds the **drip threshold** inside a **drip lane** starts moving downhill along the baked gravity direction. Lanes are a gravity-aligned noise field; lane width, spacing and per-lane speed give drips of varied width, length and speed.
- Lane centres flow faster than lane edges, which gives drip heads a rounded or pointed shape.
- A running drip leaves a residue trail and stops when its volume runs out, its lifetime (`maxDripLifetime`) expires, or the paint dries. Flow slows as wetness drops.
- Flow is mass conserving (gather formulation) and never crosses UV islands or leaves covered texels.
- Pigment colour is carried with the paint. Fresh paint on an old trail restarts its clock.
- Gravity is projected per triangle, so drips follow curved panels. Nearly horizontal surfaces such as roofs don't drip.

### Rendering

`PaintSurfaceRenderer` adds a hidden child renderer that shares the mesh and uses `Graffiti/PaintOverlay`: transparent, depth-tested, polygon offset. The original material is untouched and stays visible where there's no paint.

The overlay adds:
- wet gloss and environment reflection that fade as the paint dries
- relief derived from paint thickness, so drips and build-up catch highlights
- a wet sheen on ridges
- an optional subtle emission
- a projection look (on by default) that keeps pigment readable regardless of scene lighting

Bloom and camera post-processing are off.

## Presets (`Assets/Graffiti/Presets`, editable ScriptableObjects)

| Preset | Character |
|---|---|
| Taguar Neon (default) | Saturated, dense irregular core, droplets, moderate overspray, strong wet build-up, natural drips |
| Fine Tag | Narrow, dense, low overspray; handwriting and signatures |
| Fat Cap | Wide, heavy, very wet, strong dripping |
| Soft Mist | Wide aerosol, low core density, fine droplets |
| Splatter | Concentrated droplets of many sizes, little continuous core |

## Spray distance model

`SprayNozzleSettings` maps distance (min 5 cm, max 55 cm by default) to multipliers on radius, density, overspray and aerosol spread, plus the core fraction:

- **Close**: narrow, dense, sharp, little overspray.
- **Far**: wide, thin, soft, more overspray.

Mouse input uses a virtual distance (Shift + Wheel). A tracked device such as PS Move reports a real nozzle pose; `SprayController` then uses the measured nozzle-to-hit distance and direction with the same model.

## Adding a new input device (e.g. PS Move)

1. Implement `ISprayInputProvider` on a MonoBehaviour. Fill `SprayInputState` with `aimRay`, `nozzlePosition`/`nozzleRotation`, `trigger`, `pressure` (0–1) and `valid`, and set `virtualNozzle = false`.
2. Assign it to `SprayController.inputProviderBehaviour`.

Nothing else changes: the engine never sees the device. Low-rate trackers should be interpolated to the render frame rate before reporting, because the emission model assumes per-frame poses.

## Measured results (this machine)

Unity 6000.6.8f1 Editor, Game view fixed at 1920×1080, vsync off, NVIDIA RTX 4090, Direct3D 12.

The run below was a continuous 5-second Fat Cap zig-zag (stamps, drips and particles active), then 3 seconds of drip-only simulation:

| Quality | Painting | Dripping |
|---|---|---|
| Low (1024², 20 Hz) | 582 FPS (1.72 ms), GPU ≈ 0.44 ms | 597 FPS |
| Medium (2048², 30 Hz) | 557 FPS (1.80 ms), GPU ≈ 0.46 ms | 586 FPS |
| High (4096², 60 Hz) | 571 FPS (1.75 ms), GPU ≈ 0.40 ms | 589 FPS |

Notes:
- GPU time is FrameTimingManager's per-frame value averaged over the window. Simulation ticks run on only a fraction of frames at these frame rates.
- The full diagnostic sequence averaged 558 FPS. Worst single frames (10–125 ms) coincided with Editor capture commands.
- These are Editor measurements; a player build was not profiled.
- Approximate GPU memory per surface: about 240 MB at 2048², about 960 MB at 4096².

Automated checks run:
- 5/5 EditMode tests pass.
- Run Diagnostics: 0 errors and 0 warnings across both scenes.
- Three F1/F2 scene-switch round trips: no RenderTexture growth and no console errors.

Screenshots: `Documentation/Screenshots/`.

## Known limitations (V0.1)

- **Occlusion.** Paint reaches every front-facing texel within the spray cone and depth tolerance. A thin object directly behind another paintable part of the same mesh could receive overspray; there's no shadow-map occlusion.
- **Drips.** Drips move one texel per sub-step along the rounded gravity direction (8-neighbour). On slanted UV layouts they follow a slight staircase, and they never wobble sideways. Lanes come from a noise field, so drips don't merge or split.
- **Bake timing.** Gravity is baked per surface. Rotating objects re-bake automatically at runtime (more than 2°), which costs one UV raster; skinned or deforming meshes aren't supported.
- **Mesh requirements.** Meshes need non-overlapping paint UVs. Set `PaintableSurface.uvChannel = 1` for lightmap UVs. Diagnostics reports overlap. Non-uniform object scale isn't supported.
- **Quality changes clear paint.** Changing quality reallocates the buffers.
- **Placeholder vehicle.** The vehicle is a procedural rounded body because no car model was in the project. Any imported model with clean UVs works.
- **Mouse and hotkeys not machine-tested.** Their logic follows the standard Input System pattern, but they weren't verified with simulated devices: the unfocused Editor's Game view filtered synthetic pointer positions and keys. The same spray pipeline was verified through `ScriptedSprayInputProvider`. Manual mouse testing is still required.
- **Out of scope for V0.1:** PS Move hardware, tracking calibration, projector calibration, multi-projector blending, networking and image export.
