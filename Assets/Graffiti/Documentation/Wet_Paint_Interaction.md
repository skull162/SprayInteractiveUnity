# V0.5: Wet paint interaction and liquid drips

Wet paint now behaves more like real liquid. Colours mix over time where they meet wet, dried paint is covered instead of mixed, and drips have rounded heads, taper, bend slightly and merge into thicker streams.

- **Where it runs:** on the GPU, in the existing `PaintSimulation.compute`.
- **Settings:** the **WET PAINT & DRIP SETTINGS** panel, opened with the **WET PAINT & DRIPS** button in the main Graffiti panel.

## How it works

### Buffers

There are two new GPU buffers per paintable surface, created, cleared and released with the existing buffer set:

- **Mix** (ping-pong, RGBA half): `rgb` is the target pigment that the displayed colour relaxes towards; `a` is the wet age in seconds.
- **Drip Decision** (RGBA float scratch): for each texel, how much liquid leaves this substep and in which direction.

The extra memory is about 32 MB per surface at 2048². It is listed in `PaintBufferSet.MemoryBytes`.

### Passes

Each simulation substep runs two passes (`DecideKernel` → `SimulateKernel`):

1. **Decide.** Each texel chooses one destination for its liquid:
   - normally straight down the baked gravity flow
   - bent slightly by Drip Waviness, coherently across the whole stream width
   - sideways into a narrow gap when Drip Merge Strength pulls a stream edge towards a neighbouring stream

   It never crosses a UV island, falling back to straight down.
2. **Simulate.** Each texel gathers liquid from **all** neighbours that chose it, so colliding streams add their volume together and mass is conserved. Then it applies, in order:
   - pigment merging of the colliding liquid
   - wetness-dependent colour diffusion
   - time-dependent mixing
   - drying

### Mixing over time

When paint meets wet paint, the **target pigment** is the volume-weighted mix of the two:

- **Spraying:** the added paint volume against the wet volume already there.
- **Colliding drips:** the arriving volume against the existing volume.

The underlying paint counts in proportion to how wet it is (Dry Paint Resistance), and Mixing Strength scales its share. The mix is paint-like: halfway between linear and subtractive, so cyan and magenta give a blue-violet.

The *displayed* colour first shows the new paint on top. It then relaxes towards the target with a real time constant of Mixing Duration / 3, which reaches about 95 % at Mixing Duration. This is not an instant interpolation at reduced strength.

### Drying (no silent overrides)

- **Drying Speed** lowers wetness continuously.
- **Wet Paint Lifetime** is a hard upper bound on wet age.
- Whichever happens first ends mixing and flowing.

### Drip shape

- **Rounded heads:** edge texels of a stream run slower than its centre, so the front rounds off (Drip Head Size, Drip Cohesion).
- **Tapered tails:** the trail residue thins with drip age (Drip Taper).
- **Length limit:** drips stop after Drip Max Length.

Surfaces are simulated only while their paint can still be wet. Fully dried surfaces are skipped.

## Live editing of existing paint

With **Live preview on existing paint** on (top of the panel, default on), every panel edit acts on the paint already on the canvas within 0.1 s. This applies to all 22 controls in sections A, B and C, and to both reset buttons.

How it works:

- The `RewetKernel` pass re-liquefies the existing paint of the active target:
  - its wetness is set from Paint Wetness (Paint Wetness 0 keeps it dry)
  - its drip clock and wet age restart
  - its pigment, coverage and volume stay as they are
- The surface's simulation then runs again, so the paint drips, merges, mixes, diffuses and dries under the new values.
- While a slider is dragged, updates are throttled to at most one pass per 0.1 s.
- Paused during the melt clear.
- Only the active target is affected.
- Off = settings apply to new paint only.

Mixing Strength sets how much of the underlying paint enters a mix when paint meets paint. Changing it later does not re-mix colours that already met.

## Panel

The panel follows the existing UI visibility:

- **F8** (presentation mode, the single existing handler) hides it and restores it with its open/closed state kept.
- **H** hides it like the rest of the UI.

It is scrollable when taller than the screen, and the HIDE, RESET MIXING and RESET DRIP SETTINGS buttons change settings only, never the artwork.

### A · Colour mixing

Stored in `GraffitiManager.wetPaint`.

| Parameter | Range | Default | Effect |
|---|---|---|---|
| Enable Colour Mixing | on/off | on | Off = legacy behaviour (new paint covers; drips replace colour by volume) |
| Mixing Strength | 0–1 | 0.65 | How much of the wet paint underneath goes into the mix (0 = new paint keeps its colour) |
| Mixing Duration | 0.1–10 s | 3.0 | Time for the visible colour to reach the mixed colour |
| Wet Paint Lifetime | 1–60 s | 12 | Maximum time paint stays wet |
| Colour Diffusion | 0–1 | 0.35 | Soft pigment exchange between neighbouring wet texels |
| Drip Merge Strength | 0–1 | 0.75 | Sideways pull of stream edges into narrow gaps (streams join), and pigment merging of colliding liquid |
| Dry Paint Resistance | 0–1 | 1.0 | How strongly dried paint resists mixing (1 = dry paint is simply covered) |

### B · Liquid

These are the existing brush parameters, moved from Advanced Spray Settings. Their ranges, defaults, presets and serialized values are unchanged:

- Enable Dripping
- Paint Wetness
- Paint Viscosity
- Drip Threshold
- Drip Speed
- Drip Lifetime
- Drip Width
- Drip Variation
- Drying Speed
- Gravity Strength

### C · Advanced drip shape (collapsible)

| Parameter | Range | Default | Effect |
|---|---|---|---|
| Drip Max Length | 0.05–2 m | 0.5 | Distance a drip may travel |
| Drip Head Size | 0.5–3× | 1.2 | Rounder, heavier heads; less residue left on the trail |
| Drip Taper | 0–1 | 0.65 | Trail thins along the drip |
| Drip Waviness | 0–1 | 0.15 | Slight sideways bending of the path |
| Drip Cohesion | 0–1 | 0.7 | Stream holds together: smoother path, rounder head, less residue |

Advanced Spray Settings keeps the 12 appearance controls only:

- Brush Hardness, Core Density, Aerosol Spread, Noise Strength
- Droplet Density, Droplet Size
- Overspray, Overspray Radius
- Surface Gloss, Emission
- Aerosol Particles, Spray Cursor

## Recommended settings for realistic liquid paint

The defaults above. For heavier, wetter installations, use:

- Mixing Duration 4 s
- Drip Merge Strength 0.85
- Drip Head Size 1.5
- Drip Taper 0.7
- Drip Waviness 0.12
- Paint Viscosity 0.8–1.2

## Test results (run 2026-12-09 in Graffiti_V04, Editor, scripted input; desktop canvas profile 0.53 × 0.30 m, 2048² paint)

**Unit tests:** 66 / 66 pass.

**Time-dependent mixing** (cyan dab on a wet magenta patch). Linear RGB at the dab centre, read from the paint texture:

| Case | 0 s | 0.5 s | 1 s | 2 s | 3 s | 5 s |
|---|---|---|---|---|---|---|
| Mixing Duration 0.5 s | 0.06, 0.70, 0.97 | 0.05, 0.51, 0.80 | 0.04, 0.48, 0.78 | 0.04, 0.46, 0.74 | 0.04, 0.45, 0.71 | settled |
| Mixing Duration 3 s | 0.06, 0.81, 1.05 | 0.06, 0.69, 0.95 | 0.05, 0.62, 0.89 | 0.05, 0.54, 0.81 | 0.04, 0.48, 0.74 | 0.04, 0.46, 0.72 |
| Mixing Duration 8 s | 0.07, 0.82, 1.07 | 0.06, 0.76, 1.00 | 0.06, 0.72, 0.96 | 0.05, 0.64, 0.88 | 0.05, 0.57, 0.81 | 0.05, 0.53, 0.77 (still moving) |
| Lower layer dry | 0.06, 0.84, 1.09 | — | — | — | — | 0.03, 0.84, 1.09 (covered, not mixed) |
| Mixing off (legacy) | 0.07, 0.84, 1.08 | unchanged | | | | 0.07, 0.84, 1.08 |

**Drip merging** (cyan line above a magenta line, counting the streams that cross a row between the lines):

| Drip Merge Strength | Streams | Mean width |
|---|---|---|
| 0 | 54 | 9.9 texels |
| 1 | 43 | 12.2 texels |

So merging produces fewer, thicker streams. Drips that reach the magenta line flow on and blend into it (see `Screenshots/WetPaint_Default.png`).

**Live editing of existing paint: 6 / 6 pass.**

The paint had dried and stopped (drip area unchanged at 106k texels over 1.5 s). Then:

| Edit | Result |
|---|---|
| Lower Drip Threshold, raise Drip Speed in the panel | It drips again: 106k → 159k texels in 3 s |
| Same edit with Live preview off | No change (194.4k → 194.4k) |
| Shorten Mixing Duration 10 s → 0.5 s on a frozen half-mix | The mix finishes: green 0.55 → 0.41 |
| 30 slider changes in 1.7 s | 16 live passes (throttled) |
| Any live update | Paint checksum unchanged (no artwork lost) |

**Integration: 7 / 7 pass.**

- The WET PAINT & DRIPS button opens the panel.
- The panel does not overlap the PS Move or calibration panels.
- F8 hides the panel and restores it.
- The resets keep the artwork (paint checksum unchanged).
- Painting is unaffected while the panel is hidden.
- The melt clear still works.
- The simulated PS Move (3DoF) still paints.

**Console:** 0 errors.

**Performance** (same scene, same two heavy dripping lines, 5 s of simulation, Editor):

| | Frame time | GPU |
|---|---|---|
| Before | 1.46 ms average | 0.46 ms |
| After | 1.50 ms average (worst 4.3 ms) | 0.46 ms |

The second pass costs one extra full-texture dispatch per simulation substep, only while a surface holds wet paint.

## Known limitations

- **No real hardware.** The PS Move was tested with the simulated controller only. The mouse path was tested through the same scripted provider the mouse uses.
- **Keys not automation-tested.** F8 was tested through its handler (`SetPresentationMode`): the Editor drops injected keys when unfocused.
- **Few drips reach the lower line.** In the two-line test only a small share of the lower line is hit, so the collision blend is local by design.
- **Mixing works on display colour.** Paint has no separate pigment layers, so a fully mixed texel cannot "unmix".
- **Drip heads are shaped at texel scale.** On a very small canvas (the 0.53 m monitor profile) drips are a few texels wide, so heads are subtle; they show more on larger canvases.

## Drip mode: Classic / Layered (stacked paint only)

Panel: **WET PAINT & DRIPS › B · LIQUID › DRIP MODE**. Settings live in `GraffitiManager › Wet Paint`.

| Setting | Default | What it does |
|---|---|---|
| Layered: only stacked paint drips | off (Classic) | **Classic:** any spot over the Drip Threshold may drip. **Layered:** a single coat never starts a drip, however long it is sprayed. Only spots with coats stacked on top of each other can drip. |
| Coats needed to drip | 2 | Number of coats on a spot before it may drip. 2 means paint over paint. |
| Coat gap | 0.5 s | How long a spot must go without paint before new paint on it counts as a new coat. Shorter means quick back-and-forth passes already stack. |
| Min coat thickness | 0.40 | Liquid a pass must leave on a spot for it to count as a coat. Light overspray or dusting never counts. |
| Stacked drip resistance | 1.3× | Extra multiplier on the Drip Threshold for stacked paint. Higher means stacked paint needs more volume before it drips. |

**How it works**

- Each texel keeps a coat counter: completed coats, the volume of the current coat, and the time since real paint last landed there. Overspray specks don't reset that clock. The counter is stored in `PaintBufferSet.Coats`, RGBA16F, 8 bytes per texel.
- A drip may only **start** where `coats ≥ Coats needed`.
- Drips that are already running are unaffected, so a drip from stacked paint still runs down over single-coat paint below it.
- Switching the mode with live preview on applies immediately to the paint already on the wall.
- **RESET DRIP SETTINGS** restores the four parameters but keeps the chosen mode.

**Test (Graffiti_V04, 2026-12-09)**

- Setup: one heavy coat (3 s), compared with two 1 s coats 1.2 s apart. Yellow, wetness 1.6, drip pixels counted below each stroke after 7 s.
- Screenshots: `Screenshots/DripMode_Classic.png`, `Screenshots/DripMode_Layered.png`.

| Mode | Single heavy coat | Two stacked coats |
|---|---|---|
| Classic | 2832 px (drips) | 5682 px |
| Layered | **10 px (no drips)** | 4340 px (drips) |
