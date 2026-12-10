using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

namespace Graffiti.Output
{
    public enum NdiSourceMode
    {
        /// <summary>The painting only: a hidden copy of the output camera, no UI. Best for projection / LED mapping.</summary>
        CleanCanvas,
        /// <summary>Exactly what the Game window shows, including UI overlays.</summary>
        GameView
    }

    /// <summary>
    /// Sends the Unity output to Resolume (or any NDI receiver) as an NDI source.
    ///
    /// Pipeline (no CPU stall on the main thread):
    ///   render (clean camera RT, or screen capture) -> GPU blit to an output RT (orientation fixed)
    ///   -> AsyncGPUReadback (RGBA32) -> copy into one of 3 pinned buffers -> worker thread
    ///   -> NDIlib_send_send_video_async_v2 (a buffer stays untouched until the next send, as NDI requires).
    /// Frames are dropped, never queued up, when the receiver or readback is slower than the game.
    /// Uses the installed NDI runtime (NDI Tools / NDI Runtime); nothing is bundled.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public class NdiOutput : MonoBehaviour
    {
        [Tooltip("Start sending when the scene starts.")]
        public bool sendOnStart = true;
        [Tooltip("Name shown in Resolume under Sources > NDI (prefixed with this computer's name).")]
        public string sourceName = "Graffiti Unity";
        public NdiSourceMode mode = NdiSourceMode.CleanCanvas;
        [Tooltip("Camera to mirror in Clean Canvas mode (empty = main camera).")]
        public Camera sourceCamera;
        [Tooltip("Output resolution sent to Resolume (Clean Canvas mode; Game View uses the screen size).")]
        public Vector2Int resolution = new Vector2Int(1920, 1080);
        [Range(1, 120)] public int maxFps = 60;
        [Tooltip("Flip the picture vertically (only if the receiver shows it upside down).")]
        public bool flipVertical;

        public bool IsSending { get; private set; }
        public int Connections { get; private set; }
        public long FramesSent => framesSent;
        public float SendFps { get; private set; }
        public string Status { get; private set; } = "Stopped";
        public string FullSourceName { get; private set; } = "";

        IntPtr sender;
        IntPtr namePtr;
        Camera captureCam;
        RenderTexture camRT, screenRT, outRT;
        byte[][] buffers;
        GCHandle[] handles;
        int width, height;
        int writeIndex;
        volatile int lastSentIndex = -1;
        readonly ConcurrentQueue<int> queue = new ConcurrentQueue<int>();
        readonly AutoResetEvent signal = new AutoResetEvent(false);
        Thread worker;
        volatile bool running;
        long framesSent;
        float nextFrameTime;
        int pendingReadbacks;
        long fpsFrames;
        float fpsTime;
        Coroutine loop;
        static int ndiUsers;

        void Start()
        {
            if (sendOnStart) StartSending();
        }

        void OnDisable() => StopSending();
        void OnApplicationQuit() => StopSending();

        public void SetSending(bool on)
        {
            if (on) StartSending();
            else StopSending();
        }

        public bool StartSending()
        {
            if (IsSending) return true;
            if (!NdiNative.TryLoad(out string err))
            {
                Status = err;
                Debug.LogWarning("[NDI] " + err);
                return false;
            }
            if (ndiUsers++ == 0 && !NdiNative.NDIlib_initialize())
            {
                ndiUsers--;
                Status = "NDI could not start (unsupported CPU?)";
                Debug.LogWarning("[NDI] " + Status);
                return false;
            }
            namePtr = NdiNative.Utf8(string.IsNullOrWhiteSpace(sourceName) ? "Graffiti Unity" : sourceName);
            var create = new NdiNative.SendCreate { p_ndi_name = namePtr, p_groups = IntPtr.Zero, clock_video = false, clock_audio = false };
            sender = NdiNative.NDIlib_send_create(ref create);
            if (sender == IntPtr.Zero)
            {
                Status = "NDI sender could not be created";
                Debug.LogWarning("[NDI] " + Status);
                Marshal.FreeHGlobal(namePtr);
                namePtr = IntPtr.Zero;
                if (--ndiUsers == 0) NdiNative.NDIlib_destroy();
                return false;
            }
            FullSourceName = Environment.MachineName.ToUpperInvariant() + " (" + sourceName + ")";
            running = true;
            worker = new Thread(SendLoop) { IsBackground = true, Name = "NDI sender" };
            worker.Start();
            IsSending = true;
            Status = "Sending";
            fpsTime = Time.unscaledTime;
            fpsFrames = framesSent;
            loop = StartCoroutine(CaptureLoop());
            Debug.Log($"[NDI] Sending '{FullSourceName}' ({mode}) via {NdiNative.LoadedFrom}");
            return true;
        }

        public void StopSending()
        {
            if (!IsSending) return;
            IsSending = false;
            if (loop != null) StopCoroutine(loop);
            loop = null;
            running = false;
            signal.Set();
            worker?.Join(1000);
            worker = null;
            if (sender != IntPtr.Zero)
            {
                NdiNative.NDIlib_send_flush_async(sender, IntPtr.Zero);   // release the last async frame
                NdiNative.NDIlib_send_destroy(sender);
                sender = IntPtr.Zero;
            }
            if (namePtr != IntPtr.Zero) Marshal.FreeHGlobal(namePtr);
            namePtr = IntPtr.Zero;
            if (--ndiUsers == 0) NdiNative.NDIlib_destroy();
            while (queue.TryDequeue(out _)) { }
            FreeBuffers();
            ReleaseTextures();
            Connections = 0;
            Status = "Stopped";
        }

        // -------------------------------------------------------------------------------------------------
        // Capture (main thread)
        // -------------------------------------------------------------------------------------------------

        IEnumerator CaptureLoop()
        {
            var eof = new WaitForEndOfFrame();
            while (IsSending)
            {
                yield return eof;
                if (!IsSending) yield break;
                if (Time.unscaledTime < nextFrameTime) continue;
                nextFrameTime = Time.unscaledTime + 1f / Mathf.Max(1, maxFps);
                if (pendingReadbacks > 2) continue;                      // GPU readback lagging: drop this frame
                CaptureFrame();
                UpdateStats();
            }
        }

        void LateUpdate()
        {
            // Keep the hidden capture camera identical to the output camera (framing changes with calibration,
            // display mode and target switching).
            if (!IsSending || mode != NdiSourceMode.CleanCanvas) return;
            var src = sourceCamera != null ? sourceCamera : Camera.main;
            if (src == null) return;
            EnsureCaptureCamera();
            EnsureRT(ref camRT, resolution.x, resolution.y, "NDI Camera RT", true);
            captureCam.CopyFrom(src);
            captureCam.rect = new Rect(0, 0, 1, 1);
            captureCam.targetDisplay = 0;
            captureCam.cullingMask = src.cullingMask & ~(1 << 5);          // never the UI layer
            captureCam.depth = src.depth - 1;
            captureCam.targetTexture = camRT;
            captureCam.enabled = true;
        }

        void CaptureFrame()
        {
            RenderTexture source;
            bool flipNeeded;
            if (mode == NdiSourceMode.GameView)
            {
                EnsureRT(ref screenRT, Screen.width, Screen.height, "NDI Screen RT", false);
                ScreenCapture.CaptureScreenshotIntoRenderTexture(screenRT);
                source = screenRT;
                // Screen captures arrive upside down on APIs whose UV origin is at the top (D3D11/12, Vulkan, Metal).
                flipNeeded = SystemInfo.graphicsUVStartsAtTop;
            }
            else
            {
                if (camRT == null) return;
                source = camRT;
                flipNeeded = false;
            }
            if (captureCam != null) captureCam.enabled = mode == NdiSourceMode.CleanCanvas;

            EnsureRT(ref outRT, source.width, source.height, "NDI Output RT", false);
            // NDI frames are top-down (row 0 = top); Unity readbacks are bottom-up (row 0 = bottom): flip once here.
            bool flip = !flipNeeded ^ flipVertical;
            if (flip) Graphics.Blit(source, outRT, new Vector2(1f, -1f), new Vector2(0f, 1f));
            else Graphics.Blit(source, outRT);

            EnsureBuffers(outRT.width, outRT.height);
            pendingReadbacks++;
            AsyncGPUReadback.Request(outRT, 0, TextureFormat.RGBA32, OnReadback);
        }

        unsafe void OnReadback(AsyncGPUReadbackRequest req)
        {
            pendingReadbacks = Mathf.Max(0, pendingReadbacks - 1);
            if (!IsSending || req.hasError || buffers == null) return;
            if (req.width != width || req.height != height) return;     // resized since the request
            var data = req.GetData<byte>();
            if (data.Length < width * height * 4) return;
            // Pick a buffer that is neither queued nor the one NDI may still be reading (last async send).
            int idx = writeIndex;
            for (int i = 0; i < 3; i++)
            {
                int cand = (writeIndex + i) % 3;
                if (cand != lastSentIndex && !Queued(cand)) { idx = cand; break; }
            }
            writeIndex = (idx + 1) % 3;
            UnsafeUtility.MemCpy((void*)handles[idx].AddrOfPinnedObject(), NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(data), width * height * 4);
            while (queue.Count > 0 && queue.TryDequeue(out _)) { }          // keep only the newest frame
            queue.Enqueue(idx);
            signal.Set();
        }

        bool Queued(int idx)
        {
            foreach (var q in queue) if (q == idx) return true;
            return false;
        }

        void UpdateStats()
        {
            float now = Time.unscaledTime;
            if (now - fpsTime >= 1f)
            {
                SendFps = (framesSent - fpsFrames) / (now - fpsTime);
                fpsFrames = framesSent;
                fpsTime = now;
                Status = Connections > 0 ? $"Sending · {Connections} receiver(s) · {SendFps:F0} fps" : $"Sending · no receiver yet · {SendFps:F0} fps";
            }
        }

        // -------------------------------------------------------------------------------------------------
        // Worker thread: NDI send (never touches Unity APIs)
        // -------------------------------------------------------------------------------------------------

        void SendLoop()
        {
            var frame = new NdiNative.VideoFrameV2();
            int lastConnCheck = Environment.TickCount;
            while (running)
            {
                signal.WaitOne(100);
                if (!running) break;
                if (Environment.TickCount - lastConnCheck > 500)
                {
                    Connections = NdiNative.NDIlib_send_get_no_connections(sender, 0);
                    lastConnCheck = Environment.TickCount;
                }
                if (!queue.TryDequeue(out int idx)) continue;
                frame.xres = width;
                frame.yres = height;
                frame.FourCC = NdiNative.FourCC_RGBA;
                frame.frame_rate_N = maxFps * 1000;
                frame.frame_rate_D = 1000;
                frame.picture_aspect_ratio = width / (float)Mathf.Max(1, height);
                frame.frame_format_type = NdiNative.FrameFormatProgressive;
                frame.timecode = NdiNative.TimecodeSynthesize;
                frame.p_data = handles[idx].AddrOfPinnedObject();
                frame.line_stride_in_bytes = width * 4;
                frame.p_metadata = IntPtr.Zero;
                frame.timestamp = 0;
                NdiNative.NDIlib_send_send_video_async_v2(sender, ref frame);
                lastSentIndex = idx;
                Interlocked.Increment(ref framesSent);
            }
        }

        // -------------------------------------------------------------------------------------------------
        // Resources
        // -------------------------------------------------------------------------------------------------

        void EnsureCaptureCamera()
        {
            if (captureCam != null) return;
            var go = new GameObject("NDI Capture Camera") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            captureCam = go.AddComponent<Camera>();
        }

        static void EnsureRT(ref RenderTexture rt, int w, int h, string name, bool depth)
        {
            w = Mathf.Max(16, w);
            h = Mathf.Max(16, h);
            if (rt != null && rt.width == w && rt.height == h) return;
            if (rt != null)
            {
                rt.Release();
                Destroy(rt);
            }
            rt = new RenderTexture(w, h, depth ? 24 : 0, RenderTextureFormat.ARGB32) { name = name, hideFlags = HideFlags.DontSave };
            rt.Create();
        }

        void EnsureBuffers(int w, int h)
        {
            if (buffers != null && w == width && h == height) return;
            // Size change: wait for the worker to drain before freeing the old buffers.
            while (queue.TryDequeue(out _)) { }
            if (buffers != null && sender != IntPtr.Zero) NdiNative.NDIlib_send_flush_async(sender, IntPtr.Zero);
            FreeBuffers();
            width = w;
            height = h;
            buffers = new byte[3][];
            handles = new GCHandle[3];
            for (int i = 0; i < 3; i++)
            {
                buffers[i] = new byte[w * h * 4];
                handles[i] = GCHandle.Alloc(buffers[i], GCHandleType.Pinned);
            }
            lastSentIndex = -1;
            writeIndex = 0;
        }

        void FreeBuffers()
        {
            if (handles != null)
                foreach (var hnd in handles)
                    if (hnd.IsAllocated) hnd.Free();
            handles = null;
            buffers = null;
        }

        void ReleaseTextures()
        {
            if (captureCam != null)
            {
                captureCam.targetTexture = null;
                Destroy(captureCam.gameObject);
                captureCam = null;
            }
            foreach (var rt in new[] { camRT, screenRT, outRT })
            {
                if (rt == null) continue;
                rt.Release();
                Destroy(rt);
            }
            camRT = screenRT = outRT = null;
        }
    }
}
