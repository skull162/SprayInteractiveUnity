# Unity → Resolume (NDI)

Unity sends its output to Resolume as an **NDI** source. There is no plugin to install in Unity: the `NdiOutput` component calls the NDI runtime that NDI Tools installs (`NDI_RUNTIME_DIR_V6`). This machine has NDI 6 Tools.

It works with Unity 6 and DirectX 12.

## Why not Spout / KlakSpout

Spout shares textures only between **DirectX 11** applications. This project renders with **DirectX 12**, so KlakSpout cannot share the texture.

NDI has no such restriction, and Resolume Arena supports it natively.

## Use

1. Open `Graffiti_V04` or `Graffiti_V05_MultiTarget` and press Play, or run a build. Sending starts automatically (`sendOnStart`).
2. In **Resolume Arena** › Sources › **NDI**, drag **`<COMPUTER NAME> (Graffiti Unity)`** into a clip slot. In the multi-target scene the source is called `(Graffiti Unity MultiTarget)`.
3. Operator panel **F7 › DISPLAY › RESOLUME OUTPUT (NDI)**:

| Control | What it does |
|---|---|
| Send to Resolume (NDI) | Starts or stops the stream. |
| CLEAN CANVAS (no UI) | **Default.** Only the painting, from a hidden copy of the output camera at the NDI resolution, with no panels, cursor or UI. Follows calibration framing and Wall/Train/Plane switching. |
| GAME VIEW (with UI) | Exactly what the Game window shows, including UI. |
| NDI width / height | Output resolution for Clean Canvas (default 1920 × 1080). Match your Resolume composition. |
| NDI max fps | Frame rate limit (default 60). |
| Flip vertically | Only if a receiver shows the picture upside down. It is not needed for Resolume: tested. |

The status line in the panel shows the source name, the number of receivers and the sending frame rate.

Inspector (`Resolume Output (NDI)` object): `sourceName`, `mode`, `sourceCamera`, `resolution`, `maxFps`, `flipVertical`, `sendOnStart`.

## How it works

The output is captured each frame:

- **Clean canvas:** a hidden camera copied from the output camera every frame renders into a render texture. The UI layer is excluded.
- **Game view:** `ScreenCapture.CaptureScreenshotIntoRenderTexture`.

The frame is then flipped to NDI's top-down row order with a GPU blit, read back from the GPU **asynchronously** (no stall), and copied into one of three pinned buffers. A background thread sends it with `NDIlib_send_send_video_async_v2`.

Frames are dropped, never queued, if the network or receiver is slower than the game. Everything is released when sending stops.

## Test results (2026-12-09, Graffiti_V04, Editor, DX12)

The stream was received back inside Unity with the NDI receive API, the same way Resolume receives it.

| Check | Result |
|---|---|
| Sender | Running, via `NDI 6 Tools\Runtime\Processing.NDI.Lib.x64.dll` |
| Discovery | Listed on the network as `DESKTOP-SN1N48R (Graffiti Unity)` |
| Clean canvas, 1920 × 1080 | Picture the right way up: cyan mark at (0.22, 0.18) top-left, magenta at (0.78, 0.82) bottom-right, as painted |
| Game view, 1648 × 926 (Editor window) | Right way up, same positions |
| Frame rate | 1088 frames sent, 56–57 fps |
| Cost | 1.48 → 2.19 ms per frame (Clean Canvas, 1080p) |

Not tested here:

- Receiving in Resolume itself; please confirm on your side.
- A player build.
- The NDI output in the multi-target scene. It uses the same component, so it was not tested separately.

## Notes

- **NDI Tools or the NDI Runtime must be installed** on the PC that runs Unity. Resolume can be on the same PC or any PC on the network.
- **Use a wired network** when Resolume runs on another computer.
- **Latency** is typically 1–3 frames. **On the same PC**, Resolume decodes locally.
