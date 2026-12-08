# Interactive Graffiti (Spray)

Real-time GPU aerosol spray painting in **Unity 6 (`6000.6.8f1`)** with **URP (`17.6.0`)**.

Paint sprays as layered aerosol—a dense core, grainy falloff, micro droplets, and overspray—accumulates wetness, runs into gravity-driven drips on both flat walls and curved 3D meshes, dries with surface relief, and clears via a GPU liquid-melt transition. The project also includes native **PlayStation Move** 3DoF/6DoF tracking, **physical canvas calibration**, and **multi-target switching**.

![Interactive Graffiti UI Spraying](Assets/Graffiti/Documentation/Screenshots/03_ui_spraying.png)

## Features

- **GPU Aerosol & Drip Simulation (`V0.1`)**: Compute-shader stamping (`StampKernel` with 32×32 UV-tile culling, up to 256 stamps per dispatch) and fixed-rate ping-pong simulation (`SimulateKernel`). Supports flat walls, curved 3D meshes, 5 editable brush presets (`Taguar Neon`, `Fine Tag`, `Fat Cap`, `Soft Mist`, `Splatter`), and wet gloss/relief rendering.
- **Liquid Melt Canvas Clear**: Clearing the canvas (`C` / `Delete` / `CLEAR` button / PS Move `PS` hold) runs `MeltKernel` on the GPU to liquefy and drain the painted artwork under gravity over 3 seconds before resetting the buffers. (`Shift+C` / `Shift+Delete` clears instantly.)
- **PS Move Integration (`V0.2`)**: Direct P/Invoke integration with `PSMoveServiceEx` via `PSMoveClient_CAPI.dll` (no external bridge app required), providing 3DoF orientation aiming, analog trigger pressure, button actions, controller bulb colour sync, and Mouse / PS Move / Automatic input switching.
- **6DoF Spatial Tracking (`V0.3`)**: Optically tracked nozzle pose through `TrackingSpace`, `PoseFilter` (Raw / One Euro filter with jump rejection), `NozzleCalibration`, physical distance and incidence-angle spray falloff, and tracking-loss recovery.
- **Physical Canvas Calibration (`V0.4`)**: Registers a physical screen, monitor, or projection wall to the virtual Unity canvas using mouse-assisted display mapping, physical point registration (rigid Horn fit), or ray-based calibration (Levenberg–Marquardt), with saved calibration profiles and validation diagnostics.
- **Multi-Target Switching**: Switch between `Wall`, `Train`, and `Plane` targets (`F9` / `F10` / `F11` or the bottom target selector) behind an animated ink-curtain transition while preserving each target's GPU paint buffers.

<details>
<summary>3D vehicle & melt transition preview</summary>

| 3D Vehicle Painting | Liquid Melt Clear (2.0 s) |
|---|---|
| ![3D Vehicle Painted](Assets/Graffiti/Documentation/Screenshots/04_vehicle_painted.png) | ![Liquid Melt Transition](Assets/Graffiti/Documentation/Screenshots/Melt_2.0s.png) |

</details>

## Requirements

- **Unity**: `6000.6.8f1` (URP `17.6.0`, Input System `1.20.1`, uGUI `2.6.0`)
- **Platform**: Windows (x86_64). Mouse and keyboard painting works out of the box without extra hardware.
- **Optional Hardware (PS Move / 6DoF)**:
  - PlayStation Move Motion Controller + [PSMoveServiceEx](https://github.com/PSMoveService/PSMoveService) (`PSMoveClient_CAPI.dll` v0.27.8 is included at `Assets/Graffiti/Plugins/PSMove/x86_64/PSMoveClient_CAPI.dll`; Apache-2.0, see `PSMoveServiceEx_LICENSE.txt`).
  - Two or more calibrated tracking cameras (e.g., PS3 Eye) connected to `PSMoveServiceEx` for optical 6DoF position tracking and physical calibration.

## Getting Started

1. Clone this repository:
   ```bash
   git clone <your-repo-url>
   cd Spray
   ```
2. Open the project in **Unity Hub** using **Unity `6000.6.8f1`**.
3. Open a scene from `Assets/Graffiti/Scenes/` (for example, `Graffiti_V01.unity`, `Graffiti_3D_V01.unity`, or `Graffiti_V04.unity`).
4. Press **Play** and paint with the mouse (or connect a PS Move controller via `PSMoveServiceEx`).

## Scenes

| Scene | Purpose |
|---|---|
| `Assets/Graffiti/Scenes/Graffiti_V01.unity` | Flat wall aerosol & drip painting |
| `Assets/Graffiti/Scenes/Graffiti_3D_V01.unity` | 3D vehicle body & pillar painting with orbit camera |
| `Assets/Graffiti/Scenes/Graffiti_V02.unity` | Wall scene with PS Move 3DoF input & diagnostics panel |
| `Assets/Graffiti/Scenes/PSMove_Diagnostics_V02.unity` | 3D PS Move orientation visualizer & diagnostics |
| `Assets/Graffiti/Scenes/Graffiti_V03.unity` | 6DoF spatial tracking wall scene |
| `Assets/Graffiti/Scenes/Graffiti_3D_V03.unity` | 6DoF spatial tracking 3D scene |
| `Assets/Graffiti/Scenes/PSMove_6DoF_Diagnostics_V03.unity` | 6DoF tracking diagnostics & trajectory visualization |
| `Assets/Graffiti/Scenes/Graffiti_V04.unity` | Main calibrated physical-canvas scene |
| `Assets/Graffiti/Scenes/Calibration_Diagnostics_V04.unity` | 3D calibration inspection scene |

## Controls

### Mouse & Keyboard

| Input | Action |
|---|---|
| Mouse | Aim spray ray |
| Hold Left Mouse Button | Spray |
| Mouse Wheel | Brush size |
| `Shift` + Mouse Wheel | Virtual spray distance |
| `1`–`9`, `0` | Select palette colour |
| `C` / `Delete` | Liquid melt clear canvas |
| `Shift+C` / `Shift+Delete` | Instant clear canvas |
| `H` | Toggle UI (presentation mode) |
| `R` | Reset brush to current preset |
| `P` | Toggle projection look |
| `I` | Cycle input mode (`Mouse` / `PS Move` / `Automatic`) |
| `Space` | Recenter PS Move 3DoF aim / capture in calibration wizard |
| `F1` / `F2` | Switch V0.1 Wall / 3D scene |
| `F4` / `F6` / `F7` | Toggle PS Move / Tracking / Calibration operator panels |
| `F8` | Calibration presentation mode |
| `F9` / `F10` / `F11` | Switch target (`Wall` / `Train` / `Plane`) |
| `F5` | Run visual diagnostic painting sequence |
| 3D Scene Camera | Right-drag orbit, `Ctrl` + Wheel zoom, middle-drag pan, arrow keys orbit, `O` auto-orbit |

### PS Move Controller

| Input | Action |
|---|---|
| `T` Trigger (analog) | Spray (pressure scales emission) |
| `MOVE` | Recenter 3DoF pointing direction |
| `Triangle` / `Square` | Next / previous palette colour |
| `Circle` / `Cross` | Larger / smaller brush |
| `START` | Next brush preset |
| `SELECT` | Cycle PS Move 3DoF / 6DoF / Mouse |
| `PS` (hold 1 s) | Liquid melt clear canvas |

## Project Structure

```text
Assets/
└── Graffiti/
    ├── ComputeShaders/   # PaintSimulation.compute (StampKernel, SimulateKernel, MeltKernel)
    ├── Documentation/    # Detailed technical docs, test reports, and screenshots
    ├── Materials/        # Surface and debug materials
    ├── Plugins/PSMove/   # PSMoveClient_CAPI.dll (x86_64) and Apache-2.0 license
    ├── Prefabs/Meshes/   # Procedural wall, car body, and pillar meshes
    ├── Presets/          # 5 SprayBrushPreset ScriptableObjects
    ├── Scenes/           # V0.1–V0.4 and diagnostic scenes
    ├── Scripts/
    │   ├── Calibration/  # Physical canvas definition, solvers, wizard, display mapping
    │   ├── Core/         # GraffitiManager, GraffitiPaintEngine, PaintableSurface, PaintBufferSet
    │   ├── Editor/       # Scene/asset builders, validators, and diagnostic menu tools
    │   ├── Input/        # Input providers, router, raycaster, camera controller, PS Move CAPI
    │   ├── Rendering/    # PaintSurfaceRenderer overlay, SprayCursor, visualizers
    │   ├── Simulation/   # AerosolBrush, PhysicalSprayModel, StrokeInterpolator, particles
    │   ├── Targets/      # Multi-target switching and ink-curtain transition
    │   ├── Tracking/     # 6DoF TrackingSpace, PoseFilter, NozzleCalibration, diagnostics
    │   └── UI/           # Runtime UI, performance monitor, PS Move & tracking panels
    ├── Shaders/          # URP overlay, surface bake, cursor, particles, target transition
    ├── Tests/            # EditMode unit tests (Graffiti.Tests.asmdef)
    └── Textures/         # Concrete, spray dot, and weathered paint textures
```

## Editor Tools & Tests

- **Editor Menu (`Tools > Graffiti`)**:
  - `Build V0.1 Wall Scene` / `Build V0.1 3D Scene` / `Build V0.2 Scene` / `Build V0.3 Scene` / `Build V0.3 3D Scene` / `Build V0.4 Scene` (plus diagnostic scene builders)
  - `Rebuild Default Presets`
  - `Run Diagnostics`, `Validate PS Move Integration`, `Validate Tracking Setup`, `Validate Calibration Profiles`
  - `Run Visual Diagnostic Sequence (Play Mode)`, `Run 6DoF Tests`, `Run Calibration Tests`
- **Unit Tests**: Open **Window > General > Test Runner** in Unity and run the **EditMode** test suite (`Assets/Graffiti/Tests/`).

## Documentation

Detailed technical documentation is located in [`Assets/Graffiti/Documentation/`](Assets/Graffiti/Documentation/):

- [`README.md`](Assets/Graffiti/Documentation/README.md) — Core architecture, GPU buffers, aerosol brush, drips, and V0.1 benchmarks
- [`V02_PSMove_Integration.md`](Assets/Graffiti/Documentation/V02_PSMove_Integration.md) — Native CAPI integration, coordinate conversion, and 3DoF aiming
- [`V03_Spatial_Tracking.md`](Assets/Graffiti/Documentation/V03_Spatial_Tracking.md) — 6DoF tracking space, One Euro filtering, physical spray model, and tracking states
- [`V04_Physical_Calibration.md`](Assets/Graffiti/Documentation/V04_Physical_Calibration.md) — Display mapping, point & ray calibration solvers, and validation
- [`Melt_Clear_Transition.md`](Assets/Graffiti/Documentation/Melt_Clear_Transition.md) — GPU liquid melt clear algorithm and settings
