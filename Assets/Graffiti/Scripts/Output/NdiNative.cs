using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Graffiti.Output
{
    /// <summary>
    /// Minimal P/Invoke bindings for the NDI runtime (Processing.NDI.Lib.x64.dll, NDI SDK C API, v5/v6).
    /// The runtime is NOT bundled: it is loaded from the installed NDI Runtime / NDI Tools (NDI_RUNTIME_DIR_V6 ... V2).
    /// Only the send API and a small receive API (used by the self-test) are bound.
    /// </summary>
    public static class NdiNative
    {
        const string Lib = "Processing.NDI.Lib.x64";

        public const uint FourCC_RGBA = 0x41424752; // 'R','G','B','A'
        public const uint FourCC_BGRA = 0x41524742; // 'B','G','R','A'
        public const int FrameFormatProgressive = 1;
        public const long TimecodeSynthesize = long.MaxValue;
        public const int RecvColorRgbxRgba = 2;
        public const int RecvBandwidthHighest = 100;
        public const int FrameTypeVideo = 1;

        [StructLayout(LayoutKind.Sequential)]
        public struct SendCreate
        {
            public IntPtr p_ndi_name;
            public IntPtr p_groups;
            [MarshalAs(UnmanagedType.U1)] public bool clock_video;
            [MarshalAs(UnmanagedType.U1)] public bool clock_audio;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct VideoFrameV2
        {
            public int xres;
            public int yres;
            public uint FourCC;
            public int frame_rate_N;
            public int frame_rate_D;
            public float picture_aspect_ratio;
            public int frame_format_type;
            public long timecode;
            public IntPtr p_data;
            public int line_stride_in_bytes;
            public IntPtr p_metadata;
            public long timestamp;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Source
        {
            public IntPtr p_ndi_name;
            public IntPtr p_url_address;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RecvCreateV3
        {
            public Source source_to_connect_to;
            public int color_format;
            public int bandwidth;
            [MarshalAs(UnmanagedType.U1)] public bool allow_video_fields;
            public IntPtr p_ndi_recv_name;
        }

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr LoadLibrary(string path);

        static bool loaded;

        /// <summary>Path of the NDI runtime that was loaded (or null).</summary>
        public static string LoadedFrom { get; private set; }

        /// <summary>Loads the installed NDI runtime once. Returns false with a reason when it is not installed.</summary>
        public static bool TryLoad(out string error)
        {
            error = "";
            if (loaded) return true;
            foreach (var v in new[] { "NDI_RUNTIME_DIR_V6", "NDI_RUNTIME_DIR_V5", "NDI_RUNTIME_DIR_V4", "NDI_RUNTIME_DIR_V3", "NDI_RUNTIME_DIR_V2" })
            {
                var dir = Environment.GetEnvironmentVariable(v);
                if (string.IsNullOrEmpty(dir)) continue;
                var path = Path.Combine(dir, Lib + ".dll");
                if (File.Exists(path) && LoadLibrary(path) != IntPtr.Zero)
                {
                    LoadedFrom = path;
                    loaded = true;
                    return true;
                }
            }
            // A copy next to the player / in Assets/Plugins is also found by the normal DLL search.
            try
            {
                loaded = NDIlib_is_supported_CPU();
                if (loaded) LoadedFrom = "(DLL search path)";
            }
            catch (DllNotFoundException)
            {
                loaded = false;
            }
            if (!loaded) error = "NDI runtime not found - install NDI Tools or the NDI Runtime (ndi.video).";
            return loaded;
        }

        [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool NDIlib_initialize();
        [DllImport(Lib)] public static extern void NDIlib_destroy();
        [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool NDIlib_is_supported_CPU();
        [DllImport(Lib)] public static extern IntPtr NDIlib_version();

        [DllImport(Lib)] public static extern IntPtr NDIlib_send_create(ref SendCreate settings);
        [DllImport(Lib)] public static extern void NDIlib_send_destroy(IntPtr send);
        [DllImport(Lib)] public static extern void NDIlib_send_send_video_v2(IntPtr send, ref VideoFrameV2 frame);
        [DllImport(Lib)] public static extern void NDIlib_send_send_video_async_v2(IntPtr send, ref VideoFrameV2 frame);
        /// <summary>Null frame: waits until the previous async frame is no longer referenced (flush).</summary>
        [DllImport(Lib, EntryPoint = "NDIlib_send_send_video_async_v2")] public static extern void NDIlib_send_flush_async(IntPtr send, IntPtr nullFrame);
        [DllImport(Lib)] public static extern int NDIlib_send_get_no_connections(IntPtr send, uint timeoutMs);

        [DllImport(Lib)] public static extern IntPtr NDIlib_find_create_v2(IntPtr settings);
        [DllImport(Lib)] public static extern void NDIlib_find_destroy(IntPtr find);
        [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool NDIlib_find_wait_for_sources(IntPtr find, uint timeoutMs);
        [DllImport(Lib)] public static extern IntPtr NDIlib_find_get_current_sources(IntPtr find, ref uint count);
        [DllImport(Lib)] public static extern IntPtr NDIlib_recv_create_v3(ref RecvCreateV3 settings);
        [DllImport(Lib)] public static extern void NDIlib_recv_destroy(IntPtr recv);
        [DllImport(Lib)] public static extern int NDIlib_recv_capture_v2(IntPtr recv, ref VideoFrameV2 video, IntPtr audio, IntPtr metadata, uint timeoutMs);
        [DllImport(Lib)] public static extern void NDIlib_recv_free_video_v2(IntPtr recv, ref VideoFrameV2 video);

        public static string PtrToUtf8(IntPtr p)
        {
            if (p == IntPtr.Zero) return "";
            int n = 0;
            while (Marshal.ReadByte(p, n) != 0) n++;
            var bytes = new byte[n];
            Marshal.Copy(p, bytes, 0, n);
            return System.Text.Encoding.UTF8.GetString(bytes);
        }

        public static IntPtr Utf8(string s)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(s + "\0");
            var p = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, p, bytes.Length);
            return p;
        }
    }
}
