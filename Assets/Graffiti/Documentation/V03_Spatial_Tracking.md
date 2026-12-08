# Interactive Graffiti V0.3 — True 6DoF Spatial Spray Tracking

V0.3 adds a third input mode, **PS Move 6DoF**. The spray ray starts at the calibrated physical nozzle, at the controller's optically tracked XYZ position, and points along the controller's tracked orientation. The measured nozzle-to-surface distance and the incidence angle drive the existing V0.1 aerosol brush. The modes from V0.1 (Mouse) and V0.2 (PS Move 3DoF and Automatic) are unchanged and remain selectable.

## Status

| Area | Status |
|---|---|
| Software: backend extension, TrackingSpace, filter, nozzle, physical raycasting, distance/angle model, tracking loss, diagnostics, UI, config, simulator, 3 scenes, editor tools | Implemented, compiled, validated (0 errors) |
| Automated tests | 26/26 EditMode tests pass; 6DoF Play Mode sequence: see *Test results* |
| Live service queries | Verified against PSMoveServiceEx v0.27.8: tracker list = **0 trackers**, tracking space forward = 0°, controller list (PSNavi only) |
| **Physical 6DoF hardware validation** | **PENDING.** No PS3 Eye (or other) tracking camera is connected or recognised: no USB vendor `1415` device, and no tracker in the service log or API. The PS Move was not connected during this session. |

### Optical tracking availability (checked 2026-11-30)

- **Cameras connected:** no. Only virtual cameras are present (NDI, Elgato); no PS3 Eye is visible to Windows.
- **Recognised by the service:** `PSM_GetTrackerList` returns `count = 0`, and the service log has no tracker device.
- **Calibrated:** no. There are no per-tracker configuration files in `%APPDATA%\PSMoveService`.
- **Position availability:** not available. `PSM_GetControllerPosition` only succeeds with a valid optical position.
- **Service option:** `ignore_pose_from_one_tracker` is `true` in `TrackerManagerConfig.json`, so at least **two** calibrated cameras are needed before the service reports a position. Not changed.
- **Service prediction:** `prediction_time` and `ang_prediction_time` are both 0.025 s in the controller config. Local prediction therefore defaults to 0, to avoid predicting twice.

## Position units and coordinate convention

The units are **centimetres**. `PSM_GetControllerPosition` does not state a unit, but the CAPI header labels every related world-space quantity in cm: `MulticamPositionCm`, `RelativePositionCm`, `LinearVelocityCmPerSec`, and tracker `znear`/`zfar` "in cm". `ClientGeometry_CAPI.h` defines `PSM_CENTIMETERS_TO_METERS 0.01`. `TrackingSpace.unitScale` therefore defaults to **0.01 m per unit**. It is configurable, and it must be confirmed on hardware: a 10 cm move should read 0.10 m.

The axes follow PSMoveService world space: right-handed, +X right, +Y up, +Z towards the user. The origin is the calibration mat.

`TrackingSpace` converts with **one rigid transform**. With `S = diag(1, 1, -1)`, the axis mirror into Unity's left-handed frame:

```
local    = S · (p_src · unitScale)                    position, metres
q_local  = S q S  →  Quaternion(-x, -y, +z, w)       orientation (the V0.2 conversion)
q_local' = q_local · Euler(controllerModelOffset)
world    = origin.position + origin.rotation · local
q_world  = origin.rotation · q_local'
```

Position and orientation use the same `S`. The EditMode test `TrackingSpace_PositionAndOrientationUseTheSameBasis` proves `convert(R_src · v) == convert(q) · convert(v)` for 50 random rotations. The origin transform must be rigid (unit scale), and the validator checks this. Full physical screen registration is V0.4; V0.3 uses a manually set origin (Inspector, Tracking panel, or the saved profile).

## Architecture

```
PSMoveServiceEx ─CAPI─► PSMoveServiceClient (V0.2 worker thread, extended: position + physics stream flags,
                         PSM_GetControllerPosition, PSM_GetControllerPhysicsData, PSM_GetTrackerList, tracking space)
                         SimulatedPSMoveBackend (extended: 6DoF poses, tracking loss, jumps, pose paths) — SIMULATED
        │
PSMoveConnectionManager (requestPosition / requestPhysics; V0.2 scenes keep them off)
        │
PSMove6DoFInputProvider ── TrackingSpace (source → Unity world, rigid)
        │                └─ PoseFilter (Raw / One Euro, jump rejection, optional prediction)
        │                └─ NozzleCalibration (offset, rotation, forward axis) → physical nozzle ray
        │                └─ TrackedController visual (+ raw-pose ghost), TrackingDiagnostics, SprayRayVisualizer
        ▼ ISprayInputProvider (virtualNozzle = false)
SprayInputRouter (Mouse / PS Move 3DoF / Automatic / PS Move 6DoF)
        ▼
SprayController (V0.1) ── PhysicalSprayModel (distance cone, fade, incidence, elongation cap)
        ▼
AerosolBrush.BuildPhysical → GraffitiPaintEngine / PaintSimulation.compute (V0.1; stamp +reachScale/+depthScale)
```

### Nozzle (future spray-can enclosure)

The nozzle is defined in controller-local Unity axes: +Z is the bulb/pointing direction and +Y is the button face.

```
NozzleWorldPosition  = ControllerWorldPosition + ControllerWorldRotation · localOffset
NozzleWorldRotation  = ControllerWorldRotation · Euler(localEuler)
NozzleWorldDirection = NozzleWorldRotation · forwardAxis
```

- **Default offset:** (0, 0, 2.5 cm), the front surface of the bulb rather than the tracked sphere centre.
- **Adjusting it:** in the Tracking panel (offset in cm; pitch and yaw) or the Inspector.
- **Persistence:** it is saved with the tracking profile.

### Physical spray model (`SprayController.physicalSpray`)

- **Radius:** `r(d) = brushSize · (r0 + d·tan α) / (r0 + d_ref·tan α)`, clamped to [`minRadius`, `maxRadius`]. It equals the preset brush size at the reference distance (0.25 m), so the V0.1 presets keep their character.
- **Close/mid/far curves:** `t(d)` maps 0.05 m → 0, 0.25 m → 0.5 and 1.5 m → 1 onto the existing V0.1 curves (density, overspray, core, spread). The V0.1 look is unchanged; only its input is now a measured distance.
- **Distance fade:** beyond `maxDistance` (1.5 m), paint fades smoothly to zero over `fadeDistance` (0.2 m).
- **Angle:** `amount ×= cos θ ^ angleFalloff × grazing fade`, where the fade runs from 72° to 84° and nothing is deposited beyond that.
- **Elongated footprint:** the stamp shader measures distance in the plane perpendicular to the spray axis, so an oblique axis automatically produces an ellipse stretched by 1/cos θ along the projected spray direction.
  - **Cap:** elongation is capped at `maxElongation` (3.5) by tilting the effective stamp axis towards the normal.
- **Engine extension:** this is the only change to the paint engine. Two per-stamp fields keep elongated halos from being culled: `reachScale` (≈ elongation) and `depthScale` (1 + 1.8·tan θ). Both are 1 for V0.1 and 3DoF stamps, which are therefore processed exactly as before. The stamp is 96 bytes and the shader struct was updated to match.
- **Units:** all lengths are world metres, and the engine works in each surface's object space using the baked position map. UV layout, texture resolution and canvas size therefore never change the physical footprint, and curved and seamed meshes are handled by the V0.1 world-space brush.

### Filtering

`PoseFilter` offers two modes:
- **Raw**
- **One Euro** (Casiez et al. 2012), on position (minimum cutoff 30 → 0.8 Hz by the smoothing setting) and orientation (quaternion slerp with an angular-speed-driven cutoff)

Responsiveness (the One Euro beta) releases smoothing during fast motion. In tests, lag stays under 3 cm at 2 m/s.

Optional prediction defaults to 0 ms because the service already predicts. A sample that jumps more than 0.25 m or 60° is treated as a glitch: the stroke breaks and the filter restarts at the new pose, so no smeared line is drawn. Filter history resets after any tracking loss or reconnection. Raw and filtered poses are both available: the white ghost shows the raw pose and the grey controller the filtered one.

### Tracking states

| State | Condition | Paints |
|---|---|---|
| Disconnected | No controller stream | no |
| ConnectedWithoutOpticalTracking | Streaming, but position not requested, tracking disabled, or 0 trackers reported by the API | no |
| SearchingForTracking | Optical tracking available; position never valid since the stream started | no |
| OrientationTracked | Orientation valid and the API reports the bulb is being seen, but position is not yet valid | no |
| PositionTracked | Position valid, orientation invalid | no |
| **FullyTracked** | Position valid (`bIsPositionValid` **and** `PSM_GetControllerPosition` success) **and** orientation valid, with a fresh sample | **yes** |
| TrackingLost | Was fully tracked, now position invalid (or a jump was rejected) | no |
| DataStale | No new sample within 250 ms | no |

Leaving FullyTracked behaves as follows:
- **Immediate effects:** deposition and particles stop, the cursor hides, and the stroke interpolation resets.
- **Recovery:** the filter resets, a stroke break is forced, and a fresh trigger press is required (configurable; on by default).

6DoF mode never falls back to 3DoF or the mouse by itself. You select fallback explicitly (Tracking panel or **I**).

## Diagnostics

- **Tracking panel (F6, bottom right):** shows the input mode, link and 6DoF state, controller ID, controller local and world position and orientation, nozzle position and direction, hit and UV, distance in cm, incidence, elongation, brush radius, deposition factor, sample rate and age, and a local quality estimate. That estimate is computed from the validity ratio and jitter; it is **not** a hardware confidence value, because the API exposes none. Further readouts: jitter in mm and degrees, valid and invalid samples, dropouts, losses, rejected jumps, and the tracker list from the API.
- **Panel settings section:** tracking origin, nozzle offset and rotation, filtering, the physical spray parameters, display toggles, profile save/load, and the coverage test.
- **Trajectory:** a fixed-size buffer of 2,048 samples, green where valid and red where invalid.
- **Coverage test:** a voxel grid (default 2.4 × 1.6 × 1.6 m at 0.2 m) records valid and invalid samples per region, coloured green to red, with CSV export to `persistentDataPath/Graffiti`.
- **Tracker frusta:** drawn only from tracker poses and fields of view reported by the API. Nothing is fabricated: with 0 trackers, none are drawn.

## Persistent configuration

The profile is stored at `Application.persistentDataPath/Graffiti/tracking_config.json`; on this machine that is `C:\Users\Stutut\AppData\LocalLow\DefaultCompany\My project\Graffiti\`. It holds:
- the input mode
- service host, port and controller
- the tracking origin, unit scale and axis convention
- the controller model offset
- the nozzle calibration
- the filter settings
- the spray distance and angle model
- the tracking-loss behaviour and stale timeout

On load, values are validated and clamped, and corrections are reported. An unreadable file is renamed `.invalid-<time>` rather than overwritten. A save writes to a temporary file and keeps the previous profile as `.bak`. Profiles are saved only on request (the panel's **Save profile** button); scene and Inspector values are the defaults.

## Scenes and menu

- **`Graffiti_V03.unity`:** a copy of `Graffiti_V02` with the TrackingSpace origin at (0, 0, -2), a tracked controller, the 6DoF provider, diagnostics, ray visualizer, Tracking panel, config binder and 6DoF test sequence. The router defaults to PS Move 6DoF.
- **`Graffiti_3D_V03.unity`:** a copy of `Graffiti_3D_V01` (the curved vehicle and pillar) with the full PS Move rig (3DoF and 6DoF) and the origin at (0, 0, -2.5).
- **`PSMove_6DoF_Diagnostics_V03.unity`:** contains no paint engine. It has:
  - a ground grid, and world-origin and tracking-origin axes
  - the raw and filtered controller, nozzle, spray ray, hit point, surface-normal and distance line
  - a reference wall, a curved test surface and the trajectory
  - both panels and an orbit camera (right-drag)

  The diagnostic camera is never the spray origin.
- **Menu (all idempotent):**
  - **Tools > Graffiti > Build V0.3 Scene**, **Build V0.3 3D Scene** and **Build 6DoF Diagnostics** rebuild the scenes from their sources.
  - **Validate Tracking Setup** checks ABI sizes, scene wiring, a rigid origin, unit scale and that the earlier scenes are preserved. It writes `TrackingValidationReport.txt`.
  - **Run 6DoF Tests** opens Graffiti_V03, enters Play Mode and runs the sequence, writing `SixDoFTestReport_Wall.txt` (or `_3D` in the 3D scene).

## Controls (additions)

- **I:** cycle the input mode (Mouse → PS Move 3DoF → Automatic → PS Move 6DoF).
- **F6:** toggle the Tracking panel. **F4:** toggle the V0.2 PS Move panel. **H:** presentation mode, which also hides the tracking geometry, ray and trajectory.
- **Controller buttons:**
  - **SELECT:** change mode (3DoF → 6DoF → Mouse). 6DoF is skipped while there are no tracking cameras.
  - **START:** next preset.
  - **PS held 1 s:** clear the canvas.
  - **△ / □:** colour. **○ / ✕:** brush size. **MOVE:** recenter (3DoF only).
- **Light:** the bulb follows the paint colour (see V02_PSMove_Integration.md, *Controller light*).
- **No-camera fallback:** if 6DoF is selected but the service reports no tracking cameras, the scene switches once to PS Move 3DoF and says so. It never does this mid-stroke, and choosing 6DoF manually afterwards is respected.

## Test results (2026-11-30)

Environment: Unity 6000.6.8f1 Editor, RTX 4090, Direct3D 12, PSMoveServiceEx v0.27.8.

### Automated EditMode tests: 26/26 pass

The ten new tracking tests cover:
- rigid-basis consistency over 50 random rotations
- units, axes and origin rotation
- nozzle offset and rotation maths
- the spray cone (radius slope `tan α`, clamps, close/mid/far mapping, distance fade)
- angle behaviour (incidence, 1/cos elongation, the cap and its axis direction, grazing and back-facing rejection)
- One Euro (pass-through, convergence, jump rejection, lower lag with responsiveness)
- config validation, round trip, `.bak` creation and setting aside an invalid file
- simulator source encoding (m → cm, +Z mirror)
- V0.3 ABI sizes: PhysicsData 56, TrackerList 2344, stamp 96

The 16 V0.1 and V0.2 tests also still pass.

### 6DoF Play Mode sequence (simulated tracking, real pipeline, measured from the GPU paint buffer)

| Test | Result |
|---|---|
| A1 translation: hit follows nozzle at constant orientation | PASS, max \|hit − nozzle\| 0.00 mm over about 600 frames |
| A2 translation stroke continuous | PASS, min coverage 0.99 |
| B1 rotation in place: hit = nozzle + d·tan(yaw) | PASS, max error 0.00 mm, nozzle drift 0.00 mm |
| C1 radius grows with distance | PASS. Model / painted radius: 8 cm → 3.2 / 3.3 cm; 25 cm → 9.0 / 11.2; 60 cm → 20.8 / 26.9; 120 cm → 41.1 / 43.5 |
| C2 pigment density falls with distance | PASS. Core coverage 0.99 / 0.96 / 0.82 at 25 / 60 / 120 cm |
| C3 nothing beyond max + fade (180 cm) | PASS: 0 stamps, 0 paint |
| D1 perpendicular footprint round | PASS, aspect 1.01 |
| D2 60° footprint elongated along the spray direction | See note |
| D3 oblique spray deposits less per area | See note |
| D4 grazing 86° deposits nothing | PASS: 0 stamps, 0 paint |
| E1 tracking loss stops painting on the next frame | PASS |
| E2 no stamps while lost | PASS: 0 stamps in 600 ms |
| F1 recovery with trigger held does not paint | PASS: 0 stamps |
| F2 no connecting line across the loss | PASS: max coverage 0.000 between the loss and resume points |
| F3 painting before and after intact | PASS |
| H1 V0.2 3DoF mode still recenters and paints | PASS |
| H2 mouse mode selectable | PASS |
| H3 V0.1 diagnostic sequence on the same engine | PASS: 11,032 stamps, 546 FPS |

**Notes on D2 and D3.** Two root causes were found and fixed after the first runs:
1. **Drips skewed the footprint.** Drips from the 0.3 s bursts extended the footprint downwards. The footprint-geometry tests now run with the drip simulation disabled; drips are tested separately.
2. **The oblique halo was clipped.** The shader's along-axis depth tolerance clipped the far half of the oblique overspray halo, which is the dimension that should be longest. The new per-stamp `depthScale` fixes this.

A direct GPU stamp probe gave a width ratio of **1.97** at 60°, against the geometric 2.0. The sequence run that confirms the `depthScale` fix through the full pipeline is the only result still outstanding (see *Pending runs*). The final D2/D3 numbers are written to `SixDoFTestReport_Wall.txt` by **Tools > Graffiti > Run 6DoF Tests**.

Test G (curved geometry in `Graffiti_3D_V03`) is implemented but **not yet executed**: see *Pending runs*.

### Live service checks (actual hardware/service, no PS Move streaming)

- The service is reachable, version `0.9-alpha 9.0.0`.
- `PSM_GetTrackerList` succeeded: **0 trackers**. `PSM_GetTrackingSpaceSettings` succeeded: forward 0°.
- With no PS Move connected, the 6DoF state is Disconnected and nothing is painted.
- Frame rate in the V0.3 scene with the live backend: about 445–550 FPS at 1920×1080 in the Editor.

### Pending runs

The Editor crashed during a reload; this is the fifth such crash across V0.1 to V0.3, always inside Unity's own code. On restart it stopped at Unity's "Scene Backup Detected" dialog, which the CLI cannot answer on Unity 6000.6. The automatic backup was moved to `Backups/SceneCrashBackup_20261130_2106/`. Still to run after the dialog is dismissed:
1. Re-run **Run 6DoF Tests** (wall) to confirm D2 and D3 with the `depthScale` fix.
2. Run **Run 6DoF Tests** in `Graffiti_3D_V03` (test G).
3. Take screenshots of the 6DoF diagnostics scene and of 6DoF painting.

## Physical hardware validation procedure (pending: needs ≥2 calibrated PS3 Eye cameras)

1. Connect two or more PS3 Eye cameras. Run PSMoveService and calibrate them with PSMoveConfigTool: camera calibration, then tracking-space calibration on the mat, then controller colour calibration.
2. Turn the PS Move on and wait until the service log shows `(PSMove) opened`.
3. Open `PSMove_6DoF_Diagnostics_V03` and press Play. The Tracking panel must show `trackers (API) ≥ 2` and `6DoF FullyTracked` (green).
4. **Units:** move the controller exactly 10 cm to the right. The local position must change by about 0.10 m in +X. If it changes by 1.0 or 0.001, adjust `unitScale`.
5. **Left/right without rotating:** the controller moves sideways and the ray stays parallel.
6. **Forward/back:** the distance changes and the hit stays fixed.
7. **Up/down.**
8. **Rotate around each axis without moving:** the ray swings and the position stays fixed. A reversed axis means the axis convention is wrong; report it rather than inverting by hand.
9. Set the tracking origin (panel sliders) so the virtual wall lines up with your physical setup. Point at the wall centre.
10. In `Graffiti_V03`, spray at about 5 cm (small and dense) and at about 1 m (wide and soft); check the panel's distance readout.
11. Spray at about 60° to the wall: the footprint should be elongated along the spray direction.
12. Run **Start coverage** in the panel and sweep the whole working volume; the red voxels show where tracking fails. **Export coverage** writes a CSV.
13. Cover the bulb with your hand while spraying: the state turns TrackingLost (red) and painting stops at once with no line.
14. Uncover the bulb: nothing paints until you release and press the trigger again.

## Known limitations

- **Hardware 6DoF not validated.** There are no tracking cameras, so the position units, axis convention and latency all still need hardware confirmation. Every V0.3 test result in this document is simulated data, except the live service queries.
- **Tracking confidence.** The API exposes none; the panel's quality value is a local estimate. Per-tracker visibility (`PSMRawTrackerData.ValidTrackerBitmask`) is not read, because it needs the raw tracker stream and its large union struct. "Optical: seen / not seen" uses the API's `bIsCurrentlyTracking`.
- **Tracking origin.** It is set manually (position plus yaw on the panel; full rotation in the Inspector). Screen and object registration is V0.4.
- **Footprint shape.** The oblique footprint is a symmetric ellipse. It does not model the near/far asymmetry of a real spray cone on a slanted surface (wider on the far side).
- **Mid-stroke tracking jumps.** A large jump (over 0.25 m or 60°) breaks the stroke even if tracking is otherwise valid.
- **Diagnostics allocation.** Diagnostic strings allocate about 10 times per second while the panels are visible. The per-sample input path is allocation-free (V0.2 test).
- **Editor stability.** The Unity 6000.6.8f1 Editor crashed during domain reloads and Play Mode entry five times across V0.1–V0.3, always in Unity code, including twice before any native plugin existed. No crash pointed at project code, but the cause is unknown.
