using System;
using System.Runtime.InteropServices;

namespace Graffiti.PSMove
{
    /// <summary>
    /// P/Invoke bindings for PSMoveClient_CAPI.dll shipped with PSMoveServiceEx v0.27.8
    /// (protocol "0.9-alpha 9.0.0", x64, __cdecl). Only the functions and structs used by
    /// <see cref="PSMoveServiceClient"/> are declared.
    ///
    /// Struct offsets are derived from PSMoveClient_CAPI.h of that release with MSVC x64 rules
    /// (C bool = 1 byte, enums = 4 bytes, long long aligned to 8) and verified at runtime against
    /// live data (serial string, connection type, battery enum). All structs are blittable and are
    /// filled by the library through caller-owned memory, so there is no native memory ownership
    /// to manage and no per-sample managed allocation.
    ///
    /// The client API is not thread safe: every call must come from the single worker thread.
    /// </summary>
    internal static class PSMoveNative
    {
        public const string Dll = "PSMoveClient_CAPI";
        public const int MaxControllerCount = 10;      // PSMOVESERVICE_MAX_CONTROLLER_COUNT
        public const int ControllerSerialLength = 18;  // PSMOVESERVICE_CONTROLLER_SERIAL_LEN
        public const int MaxVersionStringLength = 32;  // PSMOVESERVICE_MAX_VERSION_STRING_LEN

        public const int SizeOfPSMoveEx = 592;
        public const int SizeOfControllerEx = 48;
        public const int SizeOfControllerList = 484;
        public const int SizeOfPhysicsData = 56;
        public const int MaxTrackerCount = 8;              // PSMOVESERVICE_MAX_TRACKER_COUNT
        public const int SizeOfClientTrackerInfo = 292;
        public const int SizeOfTrackerList = 2344;

        // PSMResult
        public const int Result_Error = -1;
        public const int Result_Success = 0;
        public const int Result_Timeout = 1;
        public const int Result_RequestSent = 2;
        public const int Result_Canceled = 3;
        public const int Result_NoData = 4;

        // PSMControllerType
        public const int ControllerType_Move = 0;
        public const int ControllerType_Navi = 1;
        public const int ControllerType_DualShock4 = 2;
        public const int ControllerType_Virtual = 3;

        // PSMControllerDataStreamFlags
        public const uint StreamFlags_Default = 0x00;   // orientation + buttons + trigger, no optical tracking
        public const uint StreamFlags_IncludePositionData = 0x01;  // "Add position data (turns on tracking)"
        public const uint StreamFlags_IncludePhysicsData = 0x02;   // "Add IMU physics state"

        // PSMTrackerType / PSMTrackerDriver
        public const int TrackerType_PS3Eye = 0;

        [StructLayout(LayoutKind.Sequential)]
        public struct PSMQuatf
        {
            public float w, x, y, z;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PSMVector3f
        {
            public float x, y, z;
        }

        /// <summary>PSMPhysicsData: velocities in cm/s and rad/s per the header field names, 56 bytes.</summary>
        [StructLayout(LayoutKind.Explicit, Size = SizeOfPhysicsData)]
        public struct PSMPhysicsData
        {
            [FieldOffset(0)] public PSMVector3f LinearVelocityCmPerSec;
            [FieldOffset(12)] public PSMVector3f LinearAccelerationCmPerSecSqr;
            [FieldOffset(24)] public PSMVector3f AngularVelocityRadPerSec;
            [FieldOffset(36)] public PSMVector3f AngularAccelerationRadPerSecSqr;
            [FieldOffset(48)] public double TimeInSeconds;
        }

        /// <summary>
        /// PSMTrackerList: PSMClientTrackerInfo trackers[8] (292 bytes each), int count, float global_forward_degrees.
        /// The tracker entries are read field by field at the offsets below.
        /// </summary>
        [StructLayout(LayoutKind.Explicit, Size = SizeOfTrackerList)]
        public unsafe struct PSMTrackerList
        {
            [FieldOffset(0)] public fixed byte trackers[MaxTrackerCount * SizeOfClientTrackerInfo];
            [FieldOffset(2336)] public int count;
            [FieldOffset(2340)] public float global_forward_degrees;
        }

        // PSMClientTrackerInfo field offsets (all members 4-byte aligned)
        public const int TrackerInfo_Id = 0;
        public const int TrackerInfo_Type = 4;
        public const int TrackerInfo_Driver = 8;
        public const int TrackerInfo_DevicePath = 12;     // char[128]
        public const int TrackerInfo_Hfov = 228;          // degrees
        public const int TrackerInfo_Vfov = 232;          // degrees
        public const int TrackerInfo_ZNear = 236;         // cm
        public const int TrackerInfo_ZFar = 240;          // cm
        public const int TrackerInfo_PosePosition = 264;  // PSMVector3f, world space relative to the calibration mat
        public const int TrackerInfo_PoseOrientation = 276; // PSMQuatf (w, x, y, z)

        [StructLayout(LayoutKind.Sequential)]
        public struct PSMTrackingSpace
        {
            public float global_forward_degrees;
        }

        /// <summary>PSMControllerEx (controller pool entry without the state union), 48 bytes.</summary>
        [StructLayout(LayoutKind.Explicit, Size = SizeOfControllerEx)]
        public struct PSMControllerEx
        {
            [FieldOffset(0)] public int ControllerID;
            [FieldOffset(4)] public int ControllerType;
            [FieldOffset(8)] public int ControllerHand;
            [FieldOffset(12)] public byte bValid;
            [FieldOffset(16)] public int OutputSequenceNum;
            [FieldOffset(20)] public int InputSequenceNum;
            [FieldOffset(24)] public byte IsConnected;
            [FieldOffset(32)] public long DataFrameLastReceivedTime;
            [FieldOffset(40)] public float DataFrameAverageFPS;
            [FieldOffset(44)] public int ListenerCount;
        }

        /// <summary>PSMPSMoveEx (PS Move state without pose/physics/raw sensor blocks), 592 bytes.</summary>
        [StructLayout(LayoutKind.Explicit, Size = SizeOfPSMoveEx)]
        public unsafe struct PSMPSMoveEx
        {
            [FieldOffset(0)] public byte bHasValidHardwareCalibration;
            [FieldOffset(1)] public byte bIsTrackingEnabled;
            [FieldOffset(2)] public byte bIsCurrentlyTracking;
            [FieldOffset(3)] public byte bIsOrientationValid;
            [FieldOffset(4)] public byte bIsPositionValid;
            [FieldOffset(5)] public byte bHasUnpublishedState;
            [FieldOffset(6)] public fixed byte DevicePath[256];
            [FieldOffset(262)] public fixed byte DeviceSerial[128];
            [FieldOffset(390)] public fixed byte AssignedHostSerial[128];
            [FieldOffset(518)] public byte PairedToHost;
            [FieldOffset(520)] public int ConnectionType;      // 0 Bluetooth, 1 USB
            [FieldOffset(524)] public int TrackingColorType;
            [FieldOffset(528)] public int TriangleButton;      // PSMButtonState: bit0 = down
            [FieldOffset(532)] public int CircleButton;
            [FieldOffset(536)] public int CrossButton;
            [FieldOffset(540)] public int SquareButton;
            [FieldOffset(544)] public int SelectButton;
            [FieldOffset(548)] public int StartButton;
            [FieldOffset(552)] public int PSButton;
            [FieldOffset(556)] public int MoveButton;
            [FieldOffset(560)] public int TriggerButton;
            [FieldOffset(564)] public int BatteryValue;        // PSMBatteryState
            [FieldOffset(568)] public byte TriggerValue;       // 0..255 analog trigger
            [FieldOffset(569)] public byte Rumble;
            [FieldOffset(570)] public byte LED_r;
            [FieldOffset(571)] public byte LED_g;
            [FieldOffset(572)] public byte LED_b;
            [FieldOffset(576)] public long ResetPoseButtonPressTime;
            [FieldOffset(584)] public byte bResetPoseRequestSent;
            [FieldOffset(585)] public byte bPoseResetButtonEnabled;
        }

        /// <summary>PSMControllerList, 484 bytes.</summary>
        [StructLayout(LayoutKind.Explicit, Size = SizeOfControllerList)]
        public unsafe struct PSMControllerList
        {
            [FieldOffset(0)] public fixed int controller_id[MaxControllerCount];
            [FieldOffset(40)] public fixed int controller_type[MaxControllerCount];
            [FieldOffset(80)] public fixed int controller_hand[MaxControllerCount];
            [FieldOffset(120)] public fixed byte controller_serial[MaxControllerCount * ControllerSerialLength];
            [FieldOffset(300)] public fixed byte parent_controller_serial[MaxControllerCount * ControllerSerialLength];
            [FieldOffset(480)] public int count;
        }

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_Initialize([MarshalAs(UnmanagedType.LPStr)] string host, [MarshalAs(UnmanagedType.LPStr)] string port, int timeoutMs);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_Shutdown();

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_Update();

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool PSM_GetIsConnected();

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr PSM_GetClientVersionString();

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_GetServiceVersionString(byte[] outVersion, UIntPtr maxLength, int timeoutMs);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_GetControllerList(ref PSMControllerList outList, int timeoutMs);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_AllocateControllerListener(int controllerId);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_FreeControllerListener(int controllerId);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_StartControllerDataStream(int controllerId, uint dataStreamFlags, int timeoutMs);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_StopControllerDataStream(int controllerId, int timeoutMs);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_GetControllerEx(int controllerId, ref PSMControllerEx outController);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_GetControllerPSMoveStateEx(int controllerId, ref PSMPSMoveEx outState);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_GetControllerOrientation(int controllerId, ref PSMQuatf outOrientation);

        /// <summary>Exact bulb colour. NOTE (service behaviour): optical tracking is suspended while an override is set; (0,0,0) clears it.</summary>
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_SetControllerLEDOverrideColor(int controllerId, byte r, byte g, byte b);

        /// <summary>One of the camera-trackable colours (PSMTrackingColorType). Blocking up to timeoutMs.</summary>
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_SetControllerLEDTrackingColor(int controllerId, int trackingColor, int timeoutMs);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_GetControllerPosition(int controllerId, ref PSMVector3f outPosition);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_GetControllerPhysicsData(int controllerId, ref PSMPhysicsData outPhysics);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_GetTrackerList(ref PSMTrackerList outList, int timeoutMs);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int PSM_GetTrackingSpaceSettings(ref PSMTrackingSpace outSpace, int timeoutMs);

        public static string ResultName(int r)
        {
            switch (r)
            {
                case Result_Error: return "Error";
                case Result_Success: return "Success";
                case Result_Timeout: return "Timeout";
                case Result_RequestSent: return "RequestSent";
                case Result_Canceled: return "Canceled";
                case Result_NoData: return "NoData";
                default: return "PSMResult(" + r + ")";
            }
        }

        public static unsafe string ReadAnsi(byte* bytes, int max)
        {
            int n = 0;
            while (n < max && bytes[n] != 0) n++;
            return n == 0 ? string.Empty : new string((sbyte*)bytes, 0, n);
        }
    }
}
