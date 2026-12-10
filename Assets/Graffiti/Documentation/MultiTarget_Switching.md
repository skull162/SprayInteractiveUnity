# Multi-target painting: Wall, Train, Plane

Scene: `Assets/Graffiti/Scenes/Graffiti_V05_MultiTarget.unity`. It is built from `Graffiti_V04`, which is unchanged.

## Using it

| Control | Action |
|---|---|
| WALL / TRAIN / PLANE selector (bottom centre) | Switch target. The active target is highlighted, and the buttons are locked while switching. |
| **F9 / F10 / F11** | Wall / Train / Plane |
| Operator panel (F7) › VIEW › PAINT TARGETS | Same buttons, curtain timing, "Clear affects the active target only", and CLEAR ALL TARGETS (instant operator reset) |
| CLEAR, C, Delete, PS Move PS-hold | Melt-clear the **active** target only |

A switch request is refused while a switch, a melt clear or the calibration wizard is running. The reason shows under the selector.

## How switching works (`TargetSwitchManager`)

All three targets share the same stage position. The train and plane side surfaces sit where the wall canvas is, so the spray ray, cursor and PS Move aiming keep working.

Each switch runs these steps:

1. Painting is suspended, the stroke ends, spray particles stop, stamps queued that frame are discarded, and a fresh trigger press is required.
2. The ink curtain covers the screen.
3. Behind the curtain:
   - only the new target is shown
   - its camera framing is applied: the wall keeps the calibrated display output, while the train and plane use their `Camera Anchor`
   - Clear and melt are scoped to the new target
4. The curtain drains away and painting resumes after a fresh trigger press.

The same reusable sequence serves all six target pairs.

## Transition (`TargetTransitionController` + `Graffiti/TargetTransition` shader)

The transition is one full-screen overlay quad in the melt's visual language:

- **Cover:** dark liquid ink runs down, with drip lanes and a glowing rim in the current spray colour.
- **Hold:** the next target's name shows while the screen is covered.
- **Reveal:** the ink drains away in streams.

Defaults: 0.5 s cover, 0.18 s hold and 0.6 s reveal, 1.28 s in total. The overlay is disabled, at zero cost, when no transition is running.

## Paint state per target

Inactive targets are **hidden, not disabled**: their renderers and colliders are off, while their `PaintableSurface`s stay enabled. Each target therefore keeps its own GPU paint buffers. Its artwork survives switching, and nothing is reallocated per switch.

Clear and melt use `GraffitiPaintEngine.SurfaceFilter`, so they affect only the active target. `GraffitiManager.ClearAllTargets()` clears everything.

Memory: each target surface has its own buffer set at the quality resolution (2048² on Medium). Three targets use about three times the paint memory of one.

## Replacing the placeholder train or plane

The train and plane are procedural placeholders:

- `Prefabs/Targets/Target_Train.prefab` and `Target_Plane.prefab`
- meshes in `Prefabs/Meshes/Mesh_TrainBody`, `Mesh_TrainEnds` and `Mesh_PlaneFuselage`

To use a real model:

1. Open the prefab and replace the paintable body's mesh, or add your model as a child.
2. Give each paintable part:
   - a `PaintableSurface` with the paint overlay material `M_PaintOverlay`
   - a `MeshCollider`
   - a **non-overlapping UV0 layout** (or UV1, via `uvChannel`)
   - the `Paintable` layer
3. Keep the visible side roughly at z = 0, centred around y ≈ 2.5, and move `Camera Anchor` to frame it.
4. Do not run **Tools › Graffiti › Rebuild Train/Plane Target** afterwards: it regenerates the placeholder prefab. **Build Multi Target Scene** also rebuilds both prefabs.

## Tools

- **Tools › Graffiti › Build Multi Target Scene** rebuilds the scene and both prefabs.
- **Rebuild Train Target** and **Rebuild Plane Target** rebuild one prefab each.
- **Validate Target Switching** writes `TargetSwitchingValidationReport.txt`.
- **Run Target Switching Tests** runs the Play Mode test and writes `TargetSwitchingTestReport.txt`.

All of these are safe to repeat.

## Test results (2026-12-09, Editor, simulated/scripted input)

**Validation:** 0 errors.

**Play Mode test: 17 / 17 passed.**

- Wall, train and plane are each paintable; the spray hits the active target's surface.
- All six pairs pass: Wall→Train, Train→Plane, Plane→Wall, Wall→Plane, Plane→Train, Train→Wall. For each:
  - it takes 1.28 s and exactly one target is visible
  - 0 stamps land during the transition with the trigger held, and 0 after it until a fresh press
  - a second request during the switch is refused
- Each target keeps its artwork across 6 further switches.
- Clear affects the active target only. The melt clear works on the train, and switching is refused while it runs. Clear-all empties every target.
- 6 rapid switches: RenderTextures 41 → 41, no leaks.

Screenshots: `Screenshots/Target_Train.png`, `Target_Plane.png` and `Target_Transition.png`.

**Not tested here:**

- Real PS Move hardware on the train and plane. Mouse and 3DoF aiming go through the camera, so they follow the new framing.
- 6DoF: the physical calibration registers the wall canvas, so 1:1 physical alignment applies to the Wall only.

## Known limitations

- The train and plane are simple procedural placeholders: no windows, doors or detailed nose.
- The calibration wizard refuses to start unless the Wall is active.
- The F9–F11 keys were not automation-tested: the Editor drops injected keys when unfocused. The buttons and API were tested.
