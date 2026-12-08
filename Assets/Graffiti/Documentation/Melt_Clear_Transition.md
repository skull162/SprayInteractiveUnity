# Liquid melt canvas clear

Clearing the canvas no longer wipes the artwork instantly. The actual painted artwork liquefies, melts down the surface under gravity and drains away. The default duration is 3 s. Afterwards every paint buffer is reset.

## Using it

| Command | Result |
|---|---|
| CLEAR (C) button, **C**, **Delete**, PS Move **PS held 1 s**, operator panel CLEAR (MELT), any code calling `GraffitiManager.ClearCanvas()` | Animated melt clear (default) |
| **Shift+C** / **Shift+Delete**, operator panel INSTANT CLEAR, `ClearCanvasInstant()` | Instant clear (emergency / developer). It also aborts a running melt. |

During the melt:

- No paint is deposited and spray particles stop.
- Controller input, tracking, calibration, colour, brush and preset are untouched.
- Further clear commands are ignored, so transitions never overlap.

After the melt, painting resumes only after the trigger has been **released and pressed again**. This applies to every input device.

Future automatic session resets should call `GraffitiManager.ClearCanvas()` to get the animated clear. Events:

- `ClearStarted`: the melt began.
- `Cleared`: the canvas is actually clean.

## Settings

The settings are in **GraffitiManager › Melt Transition Settings** (Inspector) and in the **operator panel (F7) › VIEW** tab. The participant UI is unchanged.

| Setting | Default | Effect |
|---|---|---|
| Enable Melt Transition | on | off = every clear is instant |
| Transition Duration | 3 s | the look scales with the duration |
| Melt Speed | 1 | overall flow speed |
| Gravity Strength | 1 | flow speed |
| Liquid Viscosity | 0.45 | slower flow, longer trails |
| Flow Variation | 0.75 | how differently regions and drip lanes melt |
| Drip Length | 1 | trail length behind flowing paint |
| Droplet Density | 0.6 | how strongly trails break into droplets |
| Horizontal Distortion | 0.35 | sideways liquid wobble |
| Liquid Thickness | 1 | thick paint flows faster and leaves longer streams |

## How it works (GPU)

`MeltKernel` in `ComputeShaders/PaintSimulation.compute` is dispatched by `GraffitiPaintEngine` once per painted surface per frame, and only while the transition runs.

- **No extra memory, no blur build-up.** At the start, the original artwork moves into the existing ping-pong partner buffer and stays untouched there. Every frame is computed directly from it with one bilinear sample per tap, written into the displayed buffer. Nothing reads and writes the same texture. Because nothing is resampled repeatedly, there is no smearing, and the result depends only on elapsed time, so it looks the same at any frame rate.
- **Flow.** Each texel gathers paint from upstream along the surface's baked gravity flow map, so it is surface-aware on curved meshes, and near-horizontal areas barely move.
- **Speed.** The displacement combines:
  - a staged time curve: creep (0–0.4 s), melt (0.4–1.8 s), drain (1.8–3 s)
  - broad region noise across the flow
  - narrow drip lanes that run ahead with rounded tips
  - per-blob noise anchored to where the paint started, so shapes stretch and deform instead of sliding rigidly
  - paint thickness: thick paint is faster; in stage 1 only thick paint creeps
- **Trails and droplets.** Paint that has already passed a texel leaves a viscous trail. Trails are long inside drip lanes and short elsewhere, thin out during drainage, and break into droplets that stay on the wall. Each trail uses 16 jittered taps, which avoids banding and ghost copies.
- **Liquid look.** A subtle sideways wobble varies along each stream. Liquid paint is marked wet, so the existing overlay renders it glossy.
- **Never across islands.** Sources are rejected when they are in another UV island, too far away on the 3D surface, or **not uphill** of the destination (gravity in object space).
- **Drainage and reset.** Paint leaves through the bottom edge. In the last ~20 % the remaining pigment drains. At 3 s `ClearAll()` resets pigment, wetness, volume and drip data.
- The wall, environment, UI and camera are never touched: only the paint RenderTextures change.

## Test results (run 2026-12-03, Graffiti_V04, Editor)

**Test artwork.** It was painted deterministically through the real spray pipeline (scripted input), and it contains:

- thick strokes and thin strokes
- 7 overlapping neon colours
- splatter
- real V0.1 drips
- a large filled block

It was painted on the **desktop-monitor canvas (0.53 × 0.30 m)** from the auto-loaded calibration profile.

**Visual checkpoints** (screenshots in `Screenshots/Melt_*.png`):

| Time | What the frame shows |
|---|---|
| 0.0 s | original |
| 0.5 s | glossy liquefaction, shapes intact |
| 1.0 s | drips forming, artwork readable |
| 2.0 s | draping streams of different lengths, colours recognisable |
| 2.6 s | last thin streams draining |
| 3.0 s | clean wall |

The wall never moved.

**Curved surfaces** (`Graffiti_3D_V03`, `Melt3D_*.png`): paint runs down the car body and the pillar following the surface.

**Functional checks: 10 / 12 passed automatically.** Passed:

- animated default
- repeated clears ignored
- 0 stamps and no spray during the melt with the trigger held
- canvas checksum exactly 0 afterwards, `Cleared` raised once
- 1 dispatch per surface per frame, 0 when idle
- fresh trigger required after the reset, then normal painting
- instant clear aborts the melt
- PS Move PS-hold uses the animated clear
- 5 consecutive melts: RenderTextures 27 → 27, GPU memory unchanged
- colour and preset preserved

Not verified automatically: **C, Delete and Shift+Delete**. While the Unity window is unfocused, the Editor drops injected keyboard events. These keys call the same `ClearCanvas` / `ClearCanvasInstant` methods that the passing checks verified. Please press them once in Play Mode.

**Unit tests:** 66 / 66 pass. That is the 63 existing tests plus 3 for the melt curves and settings.

**Regression:**

- V0.3 6DoF sequence: 18 / 18 on two consecutive runs. One earlier run had a single F2 failure right after a runtime canvas resize, which did not reproduce.
- V0.4 calibration sequence: 25 / 25.
- Both sequences were run on the 8 × 4.5 m canvas: they are written for that size and fail by design on the 0.53 m monitor profile.

**Performance:** frame time was 1.8 ms idle and 2.1–2.7 ms during the melt (Editor, 2048² paint textures). No extra work runs when no melt is active.

## Known limitations

- On curved meshes the back-trace runs in a straight UV line. On large, folded UV islands a few faint specks can appear near island edges late in the melt (seen on the car's front). They drain by the end.
- The melt uses the paint texture's resolution. Very thin lines (1–2 texels) break up into droplets early.
- The existing V0.1 drip system draws wide, flat-ended drips on very small canvases such as the 0.53 m monitor profile. This is unrelated to the melt and visible in the 0.0 s frame.
