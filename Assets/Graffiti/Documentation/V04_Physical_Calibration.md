# Interactive Graffiti V0.4: Physical canvas calibration

V0.4 lines up a real painting surface with the virtual Unity canvas. The surface can be an LED wall, a projection screen, a flat wall or a desktop monitor. Once lined up, the tracked PS Move nozzle paints where it physically points.

V0.1–V0.3 are unchanged, and all their features still work:

- GPU aerosol paint, wet paint, drips and drying
- presets and PS Move buttons/LED
- mouse, 3DoF and 6DoF input
- distance and angle spray model
- tracking-loss handling

V0.4 adds one rigid transform between the measured physical canvas and the virtual canvas. It applies no extra axis flips, cursor offsets or nonlinear warps.

**Status:** the software is complete and tested with **simulated** tracking data. **Physical hardware validation has not been done.** It needs a screen with measured dimensions and PSMoveServiceEx with at least 2 calibrated PS3 Eye cameras. On this PC the service reports 0 tracking cameras, so 6DoF calibration cannot run here.

---

## 1. Scenes and tools

| Item | Purpose |
|---|---|
| `Scenes/Graffiti_V04.unity` | Main scene. Built from `Graffiti_V03`, with a physical canvas (8 × 4.5 m by default) and the full calibration system. |
| `Scenes/Calibration_Diagnostics_V04.unity` | 3D inspection scene with no paint engine and an orbit camera. See section 10. |
| Tools > Graffiti > Build V0.4 Scene | Regenerates `Graffiti_V04` from `Graffiti_V03`. Safe to repeat. |
| Tools > Graffiti > Build Calibration Diagnostics | Regenerates the diagnostics scene. Safe to repeat. |
| Tools > Graffiti > Run Calibration Tests | Enters Play Mode and runs `CalibrationDiagnosticSequence` (25 simulated end-to-end checks). Writes `Documentation/CalibrationTestReport.txt`. |
| Tools > Graffiti > Validate Calibration Profiles | Validates every saved profile and the wiring of both V0.4 scenes. Writes `Documentation/CalibrationValidationReport.txt`. |
| Tools > Graffiti > Reset Calibration Defaults | Clears the auto-load of the last profile and resets target layouts, capture settings and thresholds. Saved profiles are never deleted. |

Keys: **F7** calibration/operator panel · **F8** presentation mode · **SPACE** or PS Move **trigger** starts a capture in the wizard. The V0.1–V0.3 keys still work: H UI, C clear, I input mode, F4 PS Move panel, F6 tracking panel. Keyboard shortcuts are ignored while a text field (profile name) has focus, so typing "C" cannot clear the canvas.

## 2. Coordinate systems

All values are in metres unless stated otherwise.

| Space | Definition | Code |
|---|---|---|
| Raw tracking | PSMoveService, centimetres, right-handed, +Z towards the user | `PSMoveControllerState` |
| Normalized tracking | Unity axes, metres: `S = diag(1,1,-1)`, ×0.01. Reused from V0.3. | `TrackingSpace.SourceToLocal*` |
| Unity world | `TrackingSpace.transform` (rigid) maps normalized tracking → world | `TrackingSpace.LocalToWorld*` |
| Physical canvas space | Origin at the canvas centre, +X right, +Y up, +Z into the screen. The visible face looks along −Z. | `PhysicalCanvasDefinition` transform |
| Canvas coordinates | 2D metres from the bottom-left corner: `(x + W/2, y + H/2)` | `CanvasHit.canvasMetres` |
| Paint UV | canvas coordinates / (W, H), matching the wall mesh UVs | `CanvasHit.uv` |
| Display pixels | `DisplayMapping.UvToPixel` (Unity convention, origin bottom-left; `UvToPixelTopLeft` for Windows/image tools) | `DisplayConfigurationManager.Mapping` |

**How a calibration is applied.** Calibration measures the canvas pose in normalized tracking space (`p_t = Rc·q + tc`). The virtual canvas is at `p_w = Rw·q + tw`. The TrackingSpace origin is then set so that one maps onto the other:

```
Ro = Rw · Rc⁻¹        to = tw − Ro · tc
```

Everything downstream is unchanged from V0.3: the nozzle ray, raycast, physical distance/angle model and paint stamping. Calibration observations are stored in normalized tracking space, so a profile stays valid if the Unity scene layout changes.

## 3. Physical canvas (`PhysicalCanvasDefinition`)

It exposes:

- width and height (m)
- centre, orientation and surface normal
- the four corners (BL/BR/TL/TR)
- display resolution (canvas pixels) and aspect ratio
- maximum effective spray distance

Presets:

- desktop 24" (0.531 × 0.299 m)
- 2 × 1.125 m
- 4 × 2.25 m LED wall
- 8 × 4.5 m wall
- custom: any size from 0.05 to 50 m, any aspect ratio (tested 16:9, 5:4, 1:1 and portrait)

The size is **never** applied as transform scale. The surface mesh is rebuilt in place with the same UVs and topology, and the engine re-bakes its position maps (`GraffitiPaintEngine.RebakeGeometry`). This keeps the physical spray footprint undistorted and keeps existing artwork in canvas UV.

`IntersectRay` computes the mathematical ray-plane hit:

- outputs: world point, canvas space, canvas metres, UV, distance and incidence angle
- `inside` flag
- rejects rays that start behind the visible face, point away from it, or run parallel to it

`SprayController.physicalCanvas` uses it for tracked (6DoF) input:

- the collider hit is compared with the analytic hit (`LastPlaneColliderDeltaMm`, measured 0.000 mm)
- painting is blocked outside the canvas or beyond the maximum distance plus the fade distance
- painting is blocked when tracking is invalid (V0.3 behaviour)
- `paintingSuspended` pauses painting during calibration without touching the artwork

## 4. Calibration methods

### Mode A: Mouse-assisted setup (display mapping only)

- Drag the red corner handles to set the output rectangle on the display, for example a projector image that is smaller than the window. Drag a target ring to move it.
- The canvas keeps its aspect ratio (letter- or pillar-box), so the pixels per metre are equal on both axes.
- The test step switches to mouse painting so you can paint across the whole output.
- The profile is labelled **DisplayMappingOnly**. The panel states "display mapping only - NOT a physical 6DoF registration".

### Mode B: Physical point registration

- Hold the nozzle tip (or a calibrated probe) at the 5 targets: bottom-left, bottom-right, top-right, top-left, centre. Extra targets can be added.
- **Probe standoff** (spacer distance, 0–10 cm): a fragile LED or monitor surface never has to be touched. The model point is then `((u-.5)W, (v-.5)H, −standoff)`.
- The probe offset is the V0.3 nozzle offset. It can be adjusted in the CANVAS tab or the tracking panel.
- Solver: a weighted rigid fit (Horn's unit-quaternion method), so the axes are always orthonormal and det = +1. Weights are the inverse capture variance. The **configured size is fixed**: no scale is fitted, so a wrong size shows up as a residual or a size-mismatch error and is never silently absorbed.

### Mode C: Ray-based calibration

- Aim the nozzle at each target from **2 positions** (configurable 1–6) that are at least 25 cm apart. A second ray from (almost) the same place is rejected with a message.
- Solver: Levenberg–Marquardt over the 6 pose parameters. It minimises the perpendicular ray-to-target distance `|(I − d dᵀ)(R q + t − o)|²`, with a penalty for targets behind the nozzle.
- Initialisation: least-squares triangulation of each target, then a rigid fit. Fallbacks are the current calibration, then a depth search.
- Rejections:
  - too few rays (< 8)
  - a single viewpoint (origin spread < 25 cm)
  - collinear targets
  - fewer than 3 targets
  - ill-conditioned normal equations
  - an **ambiguous solution**: a different start (rotated 180° in-plane or about the vertical) converges to a different pose with similar cost
  - predicted uncertainty above the limit (25 mm by default)
- Uncertainty: `σ² (JᵀJ)⁻¹`, with σ² = SSR/(2m − 6) and a 1 mm noise floor. It is propagated to the canvas corners (worst 1σ in mm) and to the rotation (degrees).

### Checks (both physical modes)

| Problem | Detection |
|---|---|
| Invalid screen dimensions | outside 0.05–50 m |
| Duplicate points | same target twice, or two captures closer than 5 cm |
| Insufficient separation | measured spread < 25 % of the target spread (frozen tracking, wrong unit scale) |
| Collinear targets | no target more than 10 % of the short side away from the main line |
| Incorrect corner order | one of the 8 corner relabelings fits ≥ 3× better; a 180° order fits perfectly but makes the canvas upside down (`expectUpright`) |
| Mirrored coordinates | flat points mirrored left/right equal a canvas turned 180°, so the solution faces *away* from the controller. A tracking handedness error looks the same. |
| Reversed surface normal | the operator is in front, but the nozzle pointed away from the screen |
| Size mismatch | measured/configured spread differs by more than 6 % |
| Outliers | leave-one-out: the point whose removal makes the rest most consistent is dropped if its residual is > 40 mm. At least 4 points are always kept, and a removal that would leave the rest collinear is never allowed. |
| Excessive residual | RMS > 30 mm (configurable) |

## 5. Wizard (`CalibrationWizard`, WIZARD tab)

1. Select the method (A / B / C)
2. Physical screen size and output resolution
3. Check PS Move 6DoF tracking (blocks until `FullyTracked`)
4. Check the nozzle offset and orientation (the live ray should leave the tip)
5. First target shown
6. Stable capture (hold still, then pull the trigger or press SPACE)
7. Repeat for the remaining targets
8. Solve. On success it is applied immediately; on failure the reason is shown, and **RETRY POINT** jumps to the worst point.
9. Independent validation targets: 4 edge midpoints and 4 interior points, none used for solving
10. Accuracy report
11. Save the profile
12. Paint (the router switches to PS Move 6DoF)

Buttons: Previous, Next, Retry point, Cancel, Reset, Save profile, Save as new, Load profile, ◀/▶ target.

- **Cancel** restores the previous calibration.
- **Reset** discards the session.
- Painting is suspended while the wizard runs (except in the mouse test step).
- Neither cancel nor any other step erases artwork (test K14).

**QUICK CHECK** re-measures 3 targets against the current calibration. Use it after loading a profile or whenever you suspect the screen or cameras moved.

## 6. Targets (`CalibrationTargetRenderer`)

Targets are scene geometry 4 mm in front of the canvas. They are never written to the paint texture. Each has:

- an outer ring
- a high-contrast crosshair
- a number
- a "3/5 Top-right" label for the active target

States:

| State | Look |
|---|---|
| Pending | red (configurable) |
| Active | larger, pulsing, white crosshair, progress arc that turns from yellow to green with stability, live "stability %" |
| Captured | green, with a white-to-green success pulse |
| Outlier | orange |

Targets are hidden whenever the wizard is idle. The optional preview grid comes from the VIEW tab.

## 7. Stable capture (`StableSampleCapture`, `CalibrationManager.capture`)

Defaults:

| Setting | Default |
|---|---|
| Minimum samples | 20 |
| Still window | 0.8 s |
| Max position std | 4 mm |
| Max angular std | 0.8° |
| Stale timeout | 150 ms |
| Max speed | 6 cm/s, measured over a 150 ms baseline |
| Max single step | 3 cm |
| Timeout | 20 s |

- Invalid or stale tracking, a position jump or moving too fast **restarts** the window, with the reason shown.
- Jitter keeps the window sliding until the hand settles.
- Only **new** tracker samples are counted. The render loop runs faster than the tracker, and duplicates would under-state the jitter.
- Result: a median-based robust mean (samples beyond 2.5 robust σ are dropped). It records the sample count, rejected samples, position std (mm) and angular std (°).
- Any point can be re-captured without restarting.

## 8. Accuracy diagnostics (`CalibrationValidation`)

For each validation target, the nozzle ray is intersected with the calibrated plane. The report gives:

- expected position, actual spray intersection, horizontal / vertical / total error (mm) and pixel error
- mean, RMS and maximum error over all targets

Thresholds are `AccuracyThresholds`: **RMS ≤ 20 mm, max ≤ 50 mm**. These are proposed targets, not hardware guarantees. A failing calibration is reported as `FailedThreshold` and never as successful, even if it is saved.

## 9. Tracking coverage (`CanvasCoverageDiagnostics`, VIEW tab)

The canvas is divided into a grid (9 × 5 by default). Turn on recording, then sweep the nozzle over the canvas. Each cell records:

- valid samples and invalid/lost frames
- dropouts (valid → lost)
- position jitter: RMS of the second difference / √6, so steady motion does not count as jitter
- orientation jitter
- mean sample age
- min/max controller distance

Heatmap colours:

| Colour | Meaning |
|---|---|
| Green | good |
| Yellow | jitter > 2 mm or > 0.35°, or age > 60 ms |
| Red | > 20 % invalid or > 2 dropouts |
| Grey | < 15 samples |

**ADD VALIDATION ERRORS** attaches the measured physical hit error to the cell containing each validation target. This keeps tracking-coverage problems (yellow/red cells) separate from calibration errors (millimetres per target).

## 10. Display configuration (`DisplayConfigurationManager`, DISPLAY tab)

- **Canvas output (1:1)**: an orthographic camera fitted to the canvas, so the canvas fills the configured output rectangle. A black background camera fills the letter/pillar-box. Camera scripts such as orbit are paused.
- **Scene camera**: the original V0.3 perspective camera, restored exactly.
- Windowed / borderless / exclusive fullscreen, resolution and display index (multi-monitor via `Display.Activate`). **Apply window settings** works in player builds; the Editor's Game view ignores it and says so.
- Output rectangle editable with the mouse (Mode A), with aspect preservation. The canvas is never stretched.
- Out of scope: projector warping, edge blending and 3D projection mapping.

## 11. Profiles (`CalibrationProfile`, `CalibrationProfileStore`, PROFILES tab)

**Location:** `Application.persistentDataPath/Graffiti/CalibrationProfiles/<name>.json`. On this machine that is `C:\Users\Stutut\AppData\LocalLow\DefaultCompany\My project\Graffiti\CalibrationProfiles`. Exports go to `…\Exports`, and imports are read from `…\Import` (imported files move to `Import\imported`).

Each profile stores:

- name, installation, created/modified (UTC), config version
- controller serial, tracking convention and unit scale, tracker fingerprints (id, pose)
- canvas size, pixels and max spray distance
- virtual canvas pose, canvas pose in tracking space, resulting tracking origin
- nozzle offset, rotation and axis, probe standoff
- display index, resolution, fullscreen mode, output mode and output rectangle
- method, targets, all observations and validation observations
- residual RMS/max, predicted uncertainty, validation report
- validation status, and a SIMULATED flag

Operations: create/save, save as new (unique name), load, rename, delete (press DELETE twice within 5 s), export and import.

- **Never silently overwrites.** Saving under an existing name that is not the loaded profile is refused. Overwriting the loaded profile keeps a `.bak`. Import always creates a new name.
- **Validation on load.** Hard errors (bad size, non-finite poses, invalid quaternion, unknown method, future version) reject the profile. Recoverable values (display index, output rectangle, standoff) are corrected and listed. Unreadable files are reported and left untouched.
- **Change warnings on load.** You are warned about:
  - a different controller serial
  - a changed camera count
  - a tracking camera moved by more than 2 cm or 2°
  - a changed nozzle offset (controller mounting)
  - a changed tracking convention or unit scale
  - a different virtual canvas pose

  A moved *physical screen* cannot be sensed, so the panel asks for a **QUICK CHECK** after loading.
- The last used profile is loaded automatically on start (`autoLoadLastProfile`).

## 12. Operator panel (F7)

**Status block:**

- profile, canvas size, aspect ratio and pixels
- controller link (SIMULATED is labelled) and camera count
- 6DoF state
- calibration validity: not calibrated / display mapping only / registered, not validated / validated / FAILED thresholds
- nozzle position (tracking space)
- live hit (canvas metres and UV), distance and incidence
- analytic-vs-collider delta
- mean/RMS/max validation error
- coverage summary
- profile messages and warnings

**Buttons:** START CALIBRATION, QUICK CHECK, FULL (6DoF), HIDE, PRESENT.

**Tabs:**

| Tab | Contents |
|---|---|
| WIZARD | the 12 steps (section 5) |
| CANVAS | dimensions, tracking-origin adjustment, nozzle offset |
| PROFILES | profile operations (section 11) |
| DISPLAY | output configuration (section 10) |
| VIEW | calibration grid, coverage heatmap and recording, physical spray ray, 3D diagnostics |

**PRESENT (F8)** hides every operator panel and all diagnostic geometry. The participant sees only the painting. F7 brings the panel back.

## 13. Calibration_Diagnostics_V04

Orbit camera: right-drag to orbit, Ctrl+wheel to zoom, middle-drag to pan. The scene shows:

- Unity world origin (large axes) and tracking origin (small axes)
- a 4 × 2.25 m physical canvas with its own axes (+X red, +Y green, +Z blue into the screen)
- the controller: filtered pose (grey), raw pose (white ghost), nozzle and yellow spray ray
- red/green targets and cyan captured points or rays
- magenta residual and validation error vectors
- the solved canvas outline (turquoise) with its axes, the coverage heatmap, and the tracking and calibration panels

![Diagnostics](Screenshots/V04_Calibration_Diagnostics.png)

![Wizard](Screenshots/V04_Wizard_Capture.png)

![Mouse display mapping](Screenshots/V04_Mouse_DisplayMapping.png)

## 14. Test results (actually run on this machine, 2026-12-01)

**Edit-mode unit tests:** `test run --mode editor --filter Graffiti.Tests`. **63 / 63 passed**: 35 new calibration tests and 28 existing V0.1–V0.3 tests. All are deterministic, using seeded simulated measurements:

- coordinate chain without extra flips, UV layout, corner mapping (5:4 canvas)
- ray-plane intersection with distance, incidence, outside/behind/parallel/away cases
- known translation, known rotation, 6 sizes/aspect ratios, probe standoff, 3 mm noise
- outlier rejection (the collinear-subset bug found and fixed), mirrored, wrong order, 180° order, reversed normal
- invalid inputs (size, count, duplicates, same target twice, collinear, size mismatch, frozen), excessive residual
- ray calibration exact and noisy, degenerate (single viewpoint, too few rays, one target), weak geometry → uncertainty or ambiguity rejection
- validation statistics (mean/RMS/max/pixel), stable capture (robust mean, tracking loss and stale restart, fast movement)
- coverage classification
- display mapping (aspect preserved, round trip, mouse-adjusted viewport)
- profile round trip, no-overwrite/rename/delete-confirm/export/import, invalid values rejected or corrected
- applying a calibration maps measured onto virtual canvas points

**Play-mode sequence** in `Graffiti_V04` (`CalibrationTestReport.txt`): **25 / 25 passed**. The data is **SIMULATED**: 1 mm / 0.08° noise per sample. The hidden true canvas was offset by 11 / −7 / 16 cm and (1.5°, −3°, 0.8°) from the scene's default.

| Check | Result |
|---|---|
| Point registration (wizard, 2 cm standoff) | corner error 0.10 mm, angle 0.001°, residual RMS 0.09 mm |
| Validation (8 independent targets) | mean 0.1 mm, RMS 0.2 mm, max 0.3 mm |
| Paints where the nozzle points | hit error 0.03 mm; paint alpha 1.00 at the target, 0.00 at 15 % away |
| Analytic ray-plane vs Unity collider | 0.000 mm |
| Outside canvas / behind canvas | 0 stamps / no intersection |
| Tracking loss during capture | window restarted (progress 0.44 → 0), completed after recovery |
| Fast movement | no capture |
| Cancel | previous calibration restored; paint checksum 883.7 → 883.7, 0 stamps |
| Ray calibration (2 × 5 rays) | corner error 0.28 mm, angle 0.004°, predicted ±1.1 mm / ±0.015° |
| Same-position second ray | rejected |
| Mouse mode | painting paused while editing; 130.0 / 130.0 px/m (no stretch); mouse test painting labelled display-only |
| Profile save → load | 0.000 mm; overwrite without permission refused |
| Resize to 3 × 2.4 m (5:4) | artwork kept (alpha 1.00 → 1.00), rays map to the new size |

**Regression in `Graffiti_V04`:** the V0.3 6DoF sequence passes **18 / 18**. This includes D2/D3, the oblique-footprint tests left unconfirmed in V0.3. It also covers translation, rotation, distance, angle, tracking loss, the fresh-trigger rule, 3DoF/mouse routing and the V0.1 paint sequence.

**Diagnostics scene scenario:** simulated 3 mm point noise and 12 mm aiming noise gave residual RMS 3.1 mm and validation RMS 14.0 mm / max 21.8 mm (PASS). The coverage grid showed 30 good, 4 unstable, 5 lost and 6 untested cells with 12 dropouts.

**Performance:**

- Solve time is 0.27 ms (points) and 1.6 ms (rays) in the Editor, on demand only.
- Nothing runs per frame in normal painting except a cheap canvas intersection for tracked input. Capture, coverage and target rendering are idle unless active.
- The V0.1 paint sequence inside the V0.4 scene averaged **316.6 FPS** (3.16 ms) in the Editor.

**Not tested (no hardware):** everything in section 15. No physical measurement in this document is real hardware data. The validation report and profiles are flagged `simulated` whenever the simulator was used.

## 15. Physical hardware validation procedure (operator)

1. Measure the visible image area of the screen with a tape measure (width and height, mm). Do not use the bezel or the nominal diagonal.
2. F7 → START CALIBRATION → choose B (points) or C (rays) → enter the size in step 2. Set the canvas pixel resolution. Run Mode A first if the projector image does not fill the window.
3. Check that PSMoveServiceEx reports at least 2 calibrated cameras and that step 3 shows `FullyTracked` over the whole painting area.
4. Check the nozzle offset: in step 4, point at the canvas centre from about 50 cm. The yellow ray must leave the physical nozzle tip. Adjust the offset in the CANVAS tab.
5. Capture the 5 targets. In Mode B, use the probe tip with a spacer and enter its thickness as the probe standoff. In Mode C, aim from two positions at least 25 cm apart.
6. Solve. Note the residual RMS/max (Mode B) or the predicted uncertainty (Mode C).
7. Validate with the 8 independent targets from a normal painting distance (50–100 cm).
8. Test all four corners with spray strokes.
9. Test the edges (midpoints): paint must stop at the edge.
10. Test the centre.
11. Spray near (10–20 cm) and far (1–1.5 m): the footprint grows and the position stays on target.
12. Spray at an angle (45–60°): an elongated footprint on target.
13. Cover the bulb: painting stops immediately and resumes only after a fresh trigger press.
14. Save the profile.
15. Restart the application.
16. Check that the profile auto-loads (or load it).
17. Run QUICK CHECK. If the error is out of limits, recalibrate: the screen or cameras moved.

Record the reported mean/RMS/max errors per target, the coverage summary, the camera count and the screen size. Report them separately from the simulated results above.

## 16. Known limitations

- **No hardware validation yet.** This PC has 0 PS3 Eye cameras, so 6DoF (and therefore Modes B and C) cannot run on real hardware here. Mode A works with the mouse.
- Flat, rectangular canvases only. Curved or 3D surfaces, projector keystone/warp and edge blending are out of scope.
- Display mapping is one axis-aligned rectangle per display. Multi-display output is configured but was only checked in the Editor; it is applied in player builds.
- A moved physical screen cannot be detected automatically. Camera movement is detected from the service's tracker poses, which require the cameras to be calibrated in PSMoveServiceEx. Use QUICK CHECK.
- Mirrored-label errors and tracking handedness errors produce the same geometric signature and are reported as one issue (section 4).
- Ray calibration accuracy depends on the orientation accuracy of the PS Move IMU. The predicted uncertainty assumes the residuals are representative.
- The operator panel is drawn on the same output as the canvas. Use presentation mode (F8) for participants. A separate operator monitor is not implemented.
- With a 16:9 canvas, an Editor Game view that is not 16:9 shows pillar or letter boxes by design (no stretching).

## 17. Files

**New:**

- `Scripts/Calibration/`:
  - CalibrationMath.cs (CanvasPose, eigen/solve, Horn fit, ray-plane)
  - CanvasCalibrationSolver.cs (point and ray solvers, checks)
  - CalibrationValidation.cs (thresholds, validation report, StableSampleCapture)
  - PhysicalCanvasDefinition.cs
  - CalibrationManager.cs
  - CalibrationSolver.cs
  - CalibrationWizard.cs
  - CalibrationProfile.cs (profile and store)
  - CalibrationProfileManager.cs
  - CalibrationTargetRenderer.cs
  - CanvasCoverageDiagnostics.cs (with CoverageGrid)
  - DisplayConfigurationManager.cs (with DisplayMapping)
  - CalibrationOperatorPanel.cs
  - CalibrationDiagnosticSequence.cs
- `Scripts/Editor/GraffitiV04Builder.cs`
- `Tests/CalibrationTests.cs`
- `Scenes/Graffiti_V04.unity`, `Scenes/Calibration_Diagnostics_V04.unity`
- `Documentation/V04_Physical_Calibration.md`, `CalibrationTestReport.txt`, `CalibrationValidationReport.txt`
- 3 screenshots
- `Materials/M_CoverageCell.mat`

**Modified, small and additive:**

- `Input/SprayController.cs`: `physicalCanvas` ray-plane/bounds check and `paintingSuspended`
- `Core/GraffitiPaintEngine.cs`: `RebakeGeometry`
- `Core/GraffitiManager.cs` and `Input/SprayInputRouter.cs`: shortcuts ignored while typing
- `UI/GraffitiUIKit.cs`: `TextInputFocused`
- `Editor/GraffitiV03Builder.cs`: shared helpers made `internal` for reuse

Earlier V0.4-session fixes (PS Move buttons): `PSMoveConnectionManager.ConsumePressed`, both PS Move providers, and SELECT skipping 6DoF without cameras in `SprayInputRouter`.

**Backup:** `Backups/Spray_V03_backup_2026-12-01.zip`, taken before V0.4.
