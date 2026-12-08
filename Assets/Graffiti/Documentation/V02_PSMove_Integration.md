# Interactive Graffiti V0.2 — PS Move integration

V0.2 adds the PS Move Motion Controller as a second input device. The controller's **orientation** (3DoF) aims a virtual spray ray at the canvas; the analog trigger sprays. This is **not position tracking**: true XYZ tracking is planned for V0.3. The V0.1 painting engine, brush, presets, shaders and mouse controls are unchanged; the controller feeds the existing `SprayInputState`.

## Status

| Area | Status |
|---|---|
| Software implementation, scenes, editor tools, automated tests | Done and verified (see Test results) |
| Live connection to PSMoveServiceEx v0.27.8 | Verified: connect, service version, controller list, service stop/restart recovery |
| Live PS Move orientation, trigger and buttons | **Pending.** No PS Move was connected to the service during testing; only an XInput gamepad, which the service exposes as a PSNavi. |

## Setup

1. Start `PSMoveService.exe` from your PSMoveServiceEx installation (`C:\Users\Stutut\Documents\PSMove\PSMSVirtualDeviceManager\PSMoveServiceEx`). Its existing configuration is used unchanged (`127.0.0.1:9512`).
2. Turn the PS Move on (PS button) so that it connects over Bluetooth. In the service log, `PSMoveServiceEx.log`, look for `Device device_id N (PSMove) opened`.
3. In Unity, open `Assets/Graffiti/Scenes/Graffiti_V02.unity` and press Play. The PS Move panel (top right; expand with ▸, F4 toggles it) should show `Link Streaming`.
4. Point at the centre of the wall and press **MOVE** (or Space) to recenter.

Stopping: leave Play Mode; the client stops its worker thread and closes the stream. To stop the service, close the PSMoveService window or end `PSMoveService.exe`.

No drivers, Bluetooth settings or PSMoveServiceEx configuration files were changed.

## Controls

| Input | Action |
|---|---|
| T trigger (analog) | Spray; pressure scales paint emission |
| MOVE | Recenter (canvas centre = current pointing direction) |
| Triangle / Square | Next / previous palette colour |
| Circle / Cross | Larger / smaller brush |
| START | Next brush preset |
| SELECT | Change input mode: PS Move 3DoF → PS Move 6DoF → Mouse. 6DoF is skipped while the service reports no tracking cameras, so it alternates 3DoF ↔ Mouse. |
| PS (hold 1 s) | Clear the canvas. The bulb brightens while held and flashes white when it clears; a short tap does nothing. |
| Space | Recenter (keyboard fallback) |
| I | Cycle input mode: Mouse → PS Move → Automatic |
| F4 | Toggle the PS Move panel |

Clearing needs a 1-second hold so it cannot happen by accident. Hide-UI is on keyboard H and the PS Move panel on F4. Button mappings are editable in the Inspector (`PSMoveInputProvider > Buttons`). Mouse controls are exactly as in V0.1.

## Controller light

`PSMoveLedController` makes the bulb show the selected paint colour, converted from sRGB to linear PWM so it matches the screen.

With tracking cameras present (`trackerCount > 0`) it uses the nearest of the six camera-trackable colours instead, because PSMoveServiceEx suspends optical tracking while an exact RGB override is set. When the stream ends, the bulb is handed back to the service: the override is cleared and the original tracking colour restored.

Toggle and brightness are in the Tracking panel (V0.3) or the Inspector.

## Architecture

```
PSMoveServiceEx ──TCP──► PSMoveClient_CAPI.dll ──P/Invoke──► PSMoveServiceClient (worker thread, IPSMoveBackend)
                                                               │  SimulatedPSMoveBackend (tests, IPSMoveBackend)
                                                               ▼
                                                    PSMoveConnectionManager (lifecycle, freshness, one snapshot per frame)
                                                               ▼
     PSMoveOrientationProcessor ◄── PSMoveInputProvider ──► PSMoveTriggerProcessor, PSMoveButtonMapper
                                                               ▼ ISprayInputProvider
     MouseSprayInputProvider ──► SprayInputRouter ──► SprayController (V0.1) ──► GraffitiPaintEngine (V0.1, unchanged)
```

| File (`Assets/Graffiti/Scripts/...`) | Role |
|---|---|
| `Input/PSMove/PSMoveNative.cs` | P/Invoke declarations and blittable structs for the official v0.27.8 CAPI |
| `Input/PSMove/PSMoveServiceClient.cs` | `IPSMoveBackend` implementation. All CAPI calls run on one background thread: connect, list controllers, stream, poll every 2 ms. Exponential reconnect backoff (0.5 → 5 s). Button presses are latched between frames. |
| `Input/PSMove/SimulatedPSMoveBackend.cs` | Deterministic controller for tests and demos. Supports scripted poses, `PlayPath` gestures, disconnect and frozen-stream simulation. Its samples are always flagged `simulated`. |
| `Input/PSMove/PSMoveControllerState.cs` | Sample struct, link states, button flags, `IPSMoveBackend` |
| `Input/PSMove/PSMoveConnectionManager.cs` | Owns the backend. Publishes snapshots, detects stale data, counts connection epochs, logs only state transitions. |
| `Input/PSMove/PSMoveOrientationProcessor.cs` | Coordinate conversion, validation, sign continuity, smoothing, recenter, aim mapping |
| `Input/PSMove/PSMoveTriggerAndButtons.cs` | Trigger hysteresis and pressure curve; button-to-action mapping |
| `Input/PSMove/PSMoveInputProvider.cs` | `ISprayInputProvider` for the PS Move: virtual nozzle origin, canvas-bound aim, actions |
| `Input/SprayInputRouter.cs` | Mouse / PS Move / Automatic source selection |
| `UI/PSMoveDiagnosticsPanel.cs`, `UI/GraffitiUIKit.cs` | Collapsible PS Move status and settings panel |
| `Rendering/PSMoveOrientationVisualizer.cs` | 3D visualisation for the diagnostics scene |
| `Editor/GraffitiV02Builder.cs` | Scene builders, plugin import settings, validator |
| `Plugins/PSMove/x86_64/PSMoveClient_CAPI.dll` | Official CAPI from the PSMoveServiceEx v0.27.8 release (byte-identical to the copy installed with the service; Apache-2.0, see `PSMoveServiceEx_LICENSE.txt`) |

### Why native interop (Option A)

- **Release match.** The installed service is v0.27.8.0 (protocol `0.9-alpha 9.0.0`). The repository contained the matching official CAPI headers, and its DLL is identical to the one shipped with the service. It is x64, and the C runtime is linked statically, so it depends only on Windows system DLLs.
- **ABI.** The header specifies `__cdecl`. Struct layouts follow MSVC x64 rules: C `bool` is 1 byte, enums are 4 bytes, and `long long` is 8-byte aligned. The validator checks `sizeof` and key offsets: `PSMPSMoveEx` 592, `PSMControllerEx` 48, `PSMControllerList` 484. The struct layout was also checked against live service data: the controller list decoded with the correct type and serial.
- **Memory ownership.** Every call fills caller-owned structs, so no native memory is ever freed by Unity.
- **Threading.** The CAPI is not thread safe, so all calls come from the single worker thread. Unity only copies the latest sample under a short lock. The worker is stopped on Play Mode exit, application quit and before any assembly reload.

No bridge application was needed.

## Coordinate conversion

PSMoveService reports orientation quaternions as `(w, x, y, z)` in a right-handed frame: +X right, +Y up (gravity-aligned by the IMU filter), +Z towards the user. Unity is left-handed: +X right, +Y up, +Z forward.

The two frames differ by the mirror `S = diag(1, 1, -1)`. A rotation `R` therefore becomes `S·R·S`; for a quaternion this mirrors the rotation axis and reverses the rotation sense:

```
unity = Quaternion(x: -x_src, y: -y_src, z: +z_src, w: w_src)
```

Incoming quaternions are:
- rejected if they contain NaN or infinity, or have zero norm
- normalized
- kept on the same hemisphere as the previous sample (sign continuity)

The controller's pointing (bulb) axis is local **-Z** in the source frame, which converts to Unity **+Z**. This is the axis the earlier AirPaint V0.3 calibration measured on this setup (`calibration_v03.json`). It is configurable (`Forward Axis`), together with an optional controller-local rotation offset.

EditMode tests confirm the expected directions using hand-derived source quaternions:
- A right-handed yaw towards +X moves the aim right.
- A pitch towards +Y moves the aim up.

Physical confirmation is the first hardware test below.

## Aiming (3DoF virtual nozzle)

Each frame, the aim is computed fresh from the current quaternion; nothing accumulates over time.

1. Take the filtered pointing direction and measure **yaw** (about world up) and **pitch** relative to the recentered reference direction.
2. Normalize: `aim = angle / aimRange × sensitivity`, with optional per-axis inversion and an optional radial dead zone (default off).
3. Map `aim` linearly onto the tangent plane of the target.
   - **With a canvas target** (V0.2 scene: the wall): the direction from the virtual nozzle origin to the canvas centre is the reference, and ±1 reaches the canvas bounds with 2% overscan.
   - **Without one:** the camera view is used.
4. Cast a ray from the virtual nozzle origin (the camera position by default, or the `Nozzle Origin` transform).

Roll never moves the cursor. Defaults: aim range ±28° yaw / ±18° pitch, sensitivity 1. There is no clamping, so pointing past the canvas leaves the surface: painting stops, the cursor hides and the stroke interpolation resets (V0.1 behaviour).

Recenter stores the current pointing direction as the reference. It does not touch the painting or the brush settings.

Smoothing modes:
- **Raw:** no filtering.
- **Smoothed:** exponential quaternion slerp, time constant up to 120 ms.
- **Adaptive** (default): the time constant shrinks as angular speed rises, so fast gestures don't lag.

Only this one filter is applied; the service's own prediction settings are untouched.

## Trigger

| Setting | Default |
|---|---|
| Dead zone | 0.04 |
| Activation threshold | 0.12 |
| Release threshold | 0.07 (hysteresis) |
| Pressure at activation | 0.25 |
| Response exponent | 1.2 |
| Binary mode | off |

Pressure multiplies the existing emission (`emit = dt × pressure`), so it scales paint deposition without changing the brush settings and stays frame-rate independent.

After any (re)connection, stale-stream recovery or input switch, the trigger must be released and pressed again before it sprays.

## Connection lifecycle

| State | Meaning |
|---|---|
| Disconnected | Backend not running |
| Connecting | First connection attempt |
| Connected | Service reachable, but no PS Move streaming (controller off, or only other device types listed) |
| Streaming | Fresh samples with a valid orientation |
| DataStale | No new sample for more than 250 ms (frozen pose); never paints |
| Reconnecting | Service lost or unreachable; retrying with backoff |
| Error | The client library could not be loaded |

Behaviour on failure:
- A lost controller, lost service, invalid orientation or stale data makes the provider invalid immediately, which stops spraying, hides the cursor and resets the stroke.
- In Automatic mode the router falls back to the mouse after 1 s.
- The mouse then also requires a fresh button press, so a held button never starts a line.

## Scenes and menu

- `Assets/Graffiti/Scenes/Graffiti_V02.unity` is a copy of the V0.1 wall scene with the PS Move rig added (`Graffiti System/PS Move Input`) and the PS Move panel on the UI canvas. `Graffiti_V01.unity` is unchanged.
- `Assets/Graffiti/Scenes/PSMove_Diagnostics_V02.unity` contains no paint simulation. It shows:
  - the raw-converted and processed controller models, with XYZ axes and forward indicators
  - the spray ray
  - a target board covering the aim frustum, with a grid, a centre target and four corner targets
  - the trigger and pressure bars, button indicators, an instructions overlay and the full status panel
- Menu commands (all idempotent):
  - **Tools > Graffiti > Build V0.2 Scene** and **Build PS Move Diagnostics** regenerate the scenes and fix the plugin import settings.
  - **Validate PS Move Integration** checks the DLL, its architecture and import settings, library load, ABI sizes and offsets, the service process and port, and scene wiring. It writes `PSMoveValidationReport.txt`.

## Test results (2026-11-30)

Environment: Unity 6000.6.8f1 Editor, RTX 4090, Direct3D 12, PSMoveServiceEx v0.27.8.0.

### Actual hardware and service tests

| # | Test | Result |
|---|---|---|
| 1 | Service unavailable at startup | PASS: Reconnecting with backoff 0.5 → 5 s, one log line, 576 FPS, mouse fallback |
| 2 | Service running, no PS Move | PASS: `Connected`; list `#0 PSNavi`, rejected as not a PS Move; service version `0.9-alpha 9.0.0` read live |
| 13 | Service killed and restarted while Unity runs | PASS: Reconnecting → Connected, no Unity restart, 0 errors |
| — | Native library load and ABI | PASS: client version `0.9-alpha 9.0.0`; struct sizes and offsets match the header |
| 3–12, 14 | Live PS Move orientation, trigger, buttons, recenter, corners, continuous and fast motion, disconnect while spraying, reconnection | **PENDING**: no PS Move was connected to the service |

### Simulated tests (`SimulatedPSMoveBackend` in the real V0.2 scene; not hardware results)

All 22 checks pass:
- streaming and Auto switching to the PS Move
- recenter aims at the canvas centre (UV 0.50, 0.50)
- all four canvas corners reachable (UV 0.00/1.00)
- pointing past the canvas stops painting
- a fresh trigger press sprays, and light pressure is lower (0.27 against 1.00)
- releasing the trigger stops spraying
- Triangle/Square colour cycling and Circle/Cross brush size
- a held button acts once
- Move recenters
- a fast sweep paints continuously (1,299 stamps in 1.6 s)
- disconnect stops spraying immediately
- reconnecting with the trigger held does not spray
- a frozen stream becomes DataStale and does not paint
- Auto falls back to the mouse after 1 s
- manual Mouse and PS Move modes

Diagnostics-scene pose test:

| Pose | Board UV |
|---|---|
| Yaw ±28° | 1.00 / 0.00 |
| Pitch ±18° | 1.00 / 0.00 |
| Yaw 10°, pitch 5°, roll 60° | (0.68, 0.64); expected without roll (0.679, 0.639) |

### Automated

- **EditMode tests:** 16/16 pass. The 11 new V0.2 tests cover:
  - conversion round trip
  - yaw and pitch direction from hand-derived source quaternions
  - rejection of invalid samples and sign continuity
  - recenter, edge reach and roll independence
  - smoothing
  - trigger hysteresis, pressure and fresh-press re-arming
  - button edge dispatch
  - ABI sizes
  - frozen-stream detection
  - **zero allocations** over 10,000 samples on the per-sample path
- **V0.1 regression:** the 9-stroke diagnostic sequence in `Graffiti_V01` matches the V0.1 reference (screenshot `V02_03`), 489 FPS. In `Graffiti_V02` with the live service backend running it averaged 543 FPS at 1920×1080 (GPU ≈ 0.42 ms), 0 errors (screenshot `V02_04`).
- **Repeated Play Mode:** about 10 enter/exit cycles across the three scenes, with 0 errors. 0 PS Move clients or worker threads remain after leaving Play Mode.

## Hardware validation still to do

1. Run `PSMoveService.exe` and turn the PS Move on until the service log shows `(PSMove) opened`.
2. Open `PSMove_Diagnostics_V02` and press Play. The panel should show `Link Streaming` with a sample rate and a battery level.
3. Point at the pink centre target and press **MOVE**. Then check:
   - yaw right moves the dot right
   - pitch up moves it up
   - roll does not move it
   - all four cyan corners are reachable

   If an axis is reversed, report it. (Invert X/Y in the panel are temporary workarounds.)
4. Squeeze the trigger slowly: the bar fills and SPRAY appears. Press each button once and check that its indicator flashes once.
5. Open `Graffiti_V02`, press Play, recenter on the wall and paint:
   - light versus full trigger
   - all corners
   - a fast swipe
   - Triangle/Square/Circle/Cross
6. While spraying, turn the controller off. Painting must stop at once; with Input = Auto the mouse takes over after about 1 s. Turn it back on: painting resumes only after you release and press the trigger again.

## Known limitations

- **No position tracking (3DoF).** Moving the controller sideways without rotating it does not move the cursor. V0.3 adds optical XYZ tracking.
- **Yaw drift.** The PS Move has no calibrated magnetometer here (the config's magnetometer basis is zero), so yaw can drift slowly; press MOVE to recenter.
- **Controller choice.** The first PS Move reported by the service is used. A specific ID can be set (`PSMoveConnectionManager.controllerId`); only one controller is supported (by design for V0.2).
- **Button timing.** Button presses shorter than one 2 ms poll can be missed. Presses between Unity frames are latched and not lost.
- **Editor-only input-to-application latency.** Not measured end-to-end, because the CAPI does not document `DataFrameLastReceivedTime` units. The panel shows the sample rate and the sample age measured when each new frame arrives.
- **Unity Editor stability.** The Editor crashed three times during domain reloads across V0.1 and V0.2 work. Every crash stack was inside Unity's own code (GameView, UIElements, Visual Studio discovery), including two crashes before the PS Move plugin existed. As a precaution, PS Move worker threads are stopped before every assembly reload.
- **Not done:** a player build was not made or profiled in this session.
