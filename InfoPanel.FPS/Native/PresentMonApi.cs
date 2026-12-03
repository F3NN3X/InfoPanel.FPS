using System.Runtime.InteropServices;

namespace InfoPanel.FPS.Native
{
    /// <summary>
    /// Native interop declarations for Intel PresentMon's client API.
    /// Mirrors PresentMonAPI.h from PresentMon v2.6.0 (API version 3.4).
    /// https://github.com/GameTechDev/PresentMon/blob/v2.6.0/IntelPresentMon/PresentMonAPI2/PresentMonAPI.h
    /// </summary>
    public static class PresentMonApi
    {
        public const int PmApiVersionMajor = 3;
        public const int PmApiVersionMinor = 4;

        /// <summary>Device id used for metrics that are not tied to a hardware device.</summary>
        public const uint UniversalDeviceId = 0;

        /// <summary>Device id used for CPU/system metrics (PresentMon 2.5+).</summary>
        public const uint SystemDeviceId = 65536;

        public enum PM_STATUS
        {
            SUCCESS = 0,
            FAILURE,
            BAD_ARGUMENT,
            BAD_HANDLE,
            SERVICE_ERROR,
            INVALID_ETL_FILE,
            INVALID_PID,
            ALREADY_TRACKING_PROCESS,
            UNABLE_TO_CREATE_NSM,
            INVALID_ADAPTER_ID,
            OUT_OF_RANGE,
            INSUFFICIENT_BUFFER,
            PIPE_ERROR,
            SESSION_NOT_OPEN,
            MIDDLEWARE_MISSING_PATH,
            NONEXISTENT_FILE_PATH,
            MIDDLEWARE_INVALID_SIGNATURE,
            MIDDLEWARE_MISSING_ENDPOINT,
            MIDDLEWARE_VERSION_LOW,
            MIDDLEWARE_VERSION_HIGH,
            MIDDLEWARE_SERVICE_MISMATCH,
            QUERY_MALFORMED,
            MODE_MISMATCH,
            FEATURE_DISABLED,
        }

        public enum PM_METRIC
        {
            APPLICATION,
            SWAP_CHAIN_ADDRESS,
            GPU_VENDOR,
            GPU_NAME,
            CPU_VENDOR,
            CPU_NAME,
            CPU_START_TIME,
            CPU_START_QPC,
            CPU_FRAME_TIME,
            CPU_BUSY,
            CPU_WAIT,
            DISPLAYED_FPS,
            PRESENTED_FPS,
            GPU_TIME,
            GPU_BUSY,
            GPU_WAIT,
            DROPPED_FRAMES,
            DISPLAYED_TIME,
            SYNC_INTERVAL,
            PRESENT_FLAGS,
            PRESENT_MODE,
            PRESENT_RUNTIME,
            ALLOWS_TEARING,
            GPU_LATENCY,
            DISPLAY_LATENCY,
            CLICK_TO_PHOTON_LATENCY,
            GPU_SUSTAINED_POWER_LIMIT,
            GPU_POWER,
            GPU_VOLTAGE,
            GPU_FREQUENCY,
            GPU_TEMPERATURE,
            GPU_FAN_SPEED,
            GPU_UTILIZATION,
            GPU_RENDER_COMPUTE_UTILIZATION,
            GPU_MEDIA_UTILIZATION,
            GPU_POWER_LIMITED,
            GPU_TEMPERATURE_LIMITED,
            GPU_CURRENT_LIMITED,
            GPU_VOLTAGE_LIMITED,
            GPU_UTILIZATION_LIMITED,
            GPU_MEM_POWER,
            GPU_MEM_VOLTAGE,
            GPU_MEM_FREQUENCY,
            GPU_MEM_EFFECTIVE_FREQUENCY,
            GPU_MEM_TEMPERATURE,
            GPU_MEM_SIZE,
            GPU_MEM_USED,
            GPU_MEM_UTILIZATION,
            GPU_MEM_MAX_BANDWIDTH,
            GPU_MEM_WRITE_BANDWIDTH,
            GPU_MEM_READ_BANDWIDTH,
            GPU_MEM_POWER_LIMITED,
            GPU_MEM_TEMPERATURE_LIMITED,
            GPU_MEM_CURRENT_LIMITED,
            GPU_MEM_VOLTAGE_LIMITED,
            GPU_MEM_UTILIZATION_LIMITED,
            CPU_UTILIZATION,
            CPU_POWER_LIMIT,
            CPU_POWER,
            CPU_TEMPERATURE,
            CPU_FREQUENCY,
            CPU_CORE_UTILITY,
            APPLICATION_FPS,
            FRAME_TYPE,
            ANIMATION_ERROR,
            ALL_INPUT_TO_PHOTON_LATENCY,
            INSTRUMENTED_LATENCY,
            ANIMATION_TIME,
            GPU_EFFECTIVE_FREQUENCY,
            GPU_VOLTAGE_REGULATOR_TEMPERATURE,
            GPU_MEM_EFFECTIVE_BANDWIDTH,
            GPU_OVERVOLTAGE_PERCENT,
            GPU_TEMPERATURE_PERCENT,
            GPU_POWER_PERCENT,
            GPU_FAN_SPEED_PERCENT,
            GPU_CARD_POWER,
            PRESENT_START_TIME,
            PRESENT_START_QPC,
            BETWEEN_PRESENTS,
            IN_PRESENT_API,
            BETWEEN_DISPLAY_CHANGE,
            UNTIL_DISPLAYED,
            RENDER_PRESENT_LATENCY,
            BETWEEN_SIMULATION_START,
            PC_LATENCY,
            DISPLAYED_FRAME_TIME,
            BETWEEN_APP_START,
            PRESENTED_FRAME_TIME,
            FLIP_DELAY,
            PSO_COMPILE_COUNT,
            PSO_COMPILE_TIME,
            PSO_COMPILE_BUSY_PERCENT,
            PROCESS_ID,
            SESSION_START_QPC,
            CPU_CORE_TEMPERATURE,
            COUNT_,
        }

        public enum PM_METRIC_TYPE
        {
            DYNAMIC,
            STATIC,
            FRAME_EVENT,
            DYNAMIC_FRAME,
        }

        public enum PM_DEVICE_VENDOR
        {
            INTEL,
            NVIDIA,
            AMD,
            UNKNOWN,
        }

        public enum PM_PRESENT_MODE
        {
            UNKNOWN = 0,
            HARDWARE_LEGACY_FLIP = 1,
            HARDWARE_LEGACY_COPY_TO_FRONT_BUFFER = 2,
            HARDWARE_INDEPENDENT_FLIP = 3,
            COMPOSED_FLIP = 4,
            COMPOSED_COPY_WITH_GPU_GDI = 5,
            COMPOSED_COPY_WITH_CPU_GDI = 6,
            HARDWARE_COMPOSED_INDEPENDENT_FLIP = 8,
        }

        public enum PM_UNIT
        {
            DIMENSIONLESS,
            RATIO,
            BOOLEAN,
            PERCENT,
            FPS,
            MICROSECONDS,
            MILLISECONDS,
            SECONDS,
            MINUTES,
            HOURS,
            MILLIWATTS,
            WATTS,
            KILOWATTS,
            VERTICAL_BLANKS,
            MILLIVOLTS,
            VOLTS,
            HERTZ,
            KILOHERTZ,
            MEGAHERTZ,
            GIGAHERTZ,
            CELSIUS,
            RPM,
            BITS_PER_SECOND,
            KILOBITS_PER_SECOND,
            MEGABITS_PER_SECOND,
            GIGABITS_PER_SECOND,
            BYTES,
            KILOBYTES,
            MEGABYTES,
            GIGABYTES,
            QPC,
        }

        public enum PM_STAT
        {
            NONE,
            AVG,
            PERCENTILE_99,
            PERCENTILE_95,
            PERCENTILE_90,
            PERCENTILE_01,
            PERCENTILE_05,
            PERCENTILE_10,
            MAX,
            MIN,
            MID_POINT,
            MID_LERP,
            NEWEST_POINT,
            OLDEST_POINT,
            COUNT,
            NON_ZERO_AVG,
        }

        public enum PM_DATA_TYPE
        {
            DOUBLE,
            INT32,
            UINT32,
            ENUM,
            STRING,
            UINT64,
            BOOL,
            VOID,
        }

        public enum PM_GRAPHICS_RUNTIME
        {
            UNKNOWN,
            DXGI,
            D3D9,
        }

        public enum PM_FRAME_TYPE
        {
            NOT_SET = 0,
            UNSPECIFIED = 1,
            APPLICATION = 2,
            REPEATED = 3,
            INTEL_XEFG = 50,
            AMD_AFMF = 100,
        }

        public enum PM_DEVICE_TYPE
        {
            INDEPENDENT,
            GRAPHICS_ADAPTER,
            SYSTEM,
        }

        public enum PM_METRIC_AVAILABILITY
        {
            AVAILABLE,
            UNAVAILABLE,
            NOT_EXPORTED_BY_SOURCE,
            NOT_SUPPORTED_BY_DEVICE,
            NOT_IMPLEMENTED_BY_PRESENTMON,
        }

        public enum PM_ENUM
        {
            STATUS,
            METRIC,
            METRIC_TYPE,
            DEVICE_VENDOR,
            PRESENT_MODE,
            UNIT,
            STAT,
            DATA_TYPE,
            GRAPHICS_RUNTIME,
            FRAME_TYPE,
            DEVICE_TYPE,
            METRIC_AVAILABILITY,
            NULL_ENUM,
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PM_QUERY_ELEMENT
        {
            public int metric;
            public int stat;
            public uint deviceId;
            public uint arrayIndex;
            public ulong dataOffset;
            public ulong dataSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PM_VERSION
        {
            public ushort major;
            public ushort minor;
            public ushort patch;

            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 22)]
            public byte[] tag;

            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
            public byte[] hash;

            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
            public byte[] config;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PM_INTROSPECTION_STRING
        {
            public IntPtr pData;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PM_INTROSPECTION_OBJARRAY
        {
            public IntPtr pData;
            public UIntPtr size;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PM_INTROSPECTION_ENUM_KEY
        {
            public int enumId;
            public int id;
            public IntPtr pSymbol;
            public IntPtr pName;
            public IntPtr pShortName;
            public IntPtr pDescription;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PM_INTROSPECTION_ENUM
        {
            public int id;
            public IntPtr pSymbol;
            public IntPtr pDescription;
            public IntPtr pKeys;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PM_INTROSPECTION_DEVICE_LUID
        {
            public IntPtr pData;
            public uint size;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PM_INTROSPECTION_DEVICE
        {
            public uint id;
            public int type;
            public int vendor;
            public IntPtr pName;
            public IntPtr pLuid;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PM_INTROSPECTION_DEVICE_METRIC_INFO
        {
            public uint deviceId;
            public int availability;
            public uint arraySize;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PM_INTROSPECTION_DATA_TYPE_INFO
        {
            public int polledType;
            public int frameType;
            public int enumId;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PM_INTROSPECTION_STAT_INFO
        {
            public int stat;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PM_INTROSPECTION_METRIC
        {
            public int id;
            public int type;
            public int unit;
            public int preferredUnitHint;
            public IntPtr pTypeInfo;
            public IntPtr pStatInfo;
            public IntPtr pDeviceMetricInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PM_INTROSPECTION_UNIT
        {
            public int id;
            public int baseUnitId;
            public double scale;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PM_INTROSPECTION_ROOT
        {
            public IntPtr pMetrics;
            public IntPtr pEnums;
            public IntPtr pDevices;
            public IntPtr pUnits;
        }
    }

    /// <summary>
    /// Loads PresentMonAPI2.dll from an explicit path and exposes the exports we use.
    /// Explicit loading avoids picking up an installed copy that may not match our bundled
    /// PresentMonService.exe.
    /// </summary>
    public sealed class PresentMonNative : IDisposable
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmOpenSession(out IntPtr pHandle);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmOpenSessionWithPipe(
            out IntPtr pHandle,
            [MarshalAs(UnmanagedType.LPStr)] string controlPipeName);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmCloseSession(IntPtr handle);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmStartTrackingProcess(IntPtr handle, uint processId);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmStopTrackingProcess(IntPtr handle, uint processId);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmGetIntrospectionRoot(IntPtr handle, out IntPtr ppRoot);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmFreeIntrospectionRoot(IntPtr pRoot);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmSetTelemetryPollingPeriod(IntPtr handle, uint reserved, uint timeMs);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmSetEtwFlushPeriod(IntPtr handle, uint periodMs);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmRegisterDynamicQuery(
            IntPtr sessionHandle,
            out IntPtr pHandle,
            [In, Out] PresentMonApi.PM_QUERY_ELEMENT[] pElements,
            ulong numElements,
            double windowSizeMs,
            double metricOffsetMs);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmFreeDynamicQuery(IntPtr handle);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmPollDynamicQuery(
            IntPtr handle,
            uint processId,
            IntPtr pBlob,
            ref uint numSwapChains);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmRegisterFrameQuery(
            IntPtr sessionHandle,
            out IntPtr pHandle,
            [In, Out] PresentMonApi.PM_QUERY_ELEMENT[] pElements,
            ulong numElements,
            out uint pBlobSize);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmConsumeFrames(
            IntPtr handle,
            uint processId,
            IntPtr pBlobs,
            ref uint pNumFramesToRead);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmFreeFrameQuery(IntPtr handle);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PresentMonApi.PM_STATUS PmGetApiVersion(out PresentMonApi.PM_VERSION pVersion);

        private IntPtr _module;

        public PmOpenSession OpenSession { get; }
        public PmOpenSessionWithPipe OpenSessionWithPipe { get; }
        public PmCloseSession CloseSession { get; }
        public PmStartTrackingProcess StartTrackingProcess { get; }
        public PmStopTrackingProcess StopTrackingProcess { get; }
        public PmGetIntrospectionRoot GetIntrospectionRoot { get; }
        public PmFreeIntrospectionRoot FreeIntrospectionRoot { get; }
        public PmSetTelemetryPollingPeriod SetTelemetryPollingPeriod { get; }
        public PmSetEtwFlushPeriod SetEtwFlushPeriod { get; }
        public PmRegisterDynamicQuery RegisterDynamicQuery { get; }
        public PmFreeDynamicQuery FreeDynamicQuery { get; }
        public PmPollDynamicQuery PollDynamicQuery { get; }
        public PmRegisterFrameQuery RegisterFrameQuery { get; }
        public PmConsumeFrames ConsumeFrames { get; }
        public PmFreeFrameQuery FreeFrameQuery { get; }
        public PmGetApiVersion GetApiVersion { get; }

        public PresentMonNative(string dllPath)
        {
            if (!File.Exists(dllPath))
                throw new FileNotFoundException("PresentMonAPI2.dll was not found.", dllPath);

            _module = NativeLibrary.Load(dllPath);

            OpenSession = Bind<PmOpenSession>("pmOpenSession");
            OpenSessionWithPipe = Bind<PmOpenSessionWithPipe>("pmOpenSessionWithPipe");
            CloseSession = Bind<PmCloseSession>("pmCloseSession");
            StartTrackingProcess = Bind<PmStartTrackingProcess>("pmStartTrackingProcess");
            StopTrackingProcess = Bind<PmStopTrackingProcess>("pmStopTrackingProcess");
            GetIntrospectionRoot = Bind<PmGetIntrospectionRoot>("pmGetIntrospectionRoot");
            FreeIntrospectionRoot = Bind<PmFreeIntrospectionRoot>("pmFreeIntrospectionRoot");
            SetTelemetryPollingPeriod = Bind<PmSetTelemetryPollingPeriod>("pmSetTelemetryPollingPeriod");
            SetEtwFlushPeriod = Bind<PmSetEtwFlushPeriod>("pmSetEtwFlushPeriod");
            RegisterDynamicQuery = Bind<PmRegisterDynamicQuery>("pmRegisterDynamicQuery");
            FreeDynamicQuery = Bind<PmFreeDynamicQuery>("pmFreeDynamicQuery");
            PollDynamicQuery = Bind<PmPollDynamicQuery>("pmPollDynamicQuery");
            RegisterFrameQuery = Bind<PmRegisterFrameQuery>("pmRegisterFrameQuery");
            ConsumeFrames = Bind<PmConsumeFrames>("pmConsumeFrames");
            FreeFrameQuery = Bind<PmFreeFrameQuery>("pmFreeFrameQuery");
            GetApiVersion = Bind<PmGetApiVersion>("pmGetApiVersion");
        }

        private T Bind<T>(string exportName) where T : Delegate
        {
            IntPtr address = NativeLibrary.GetExport(_module, exportName);
            return Marshal.GetDelegateForFunctionPointer<T>(address);
        }

        public void Dispose()
        {
            if (_module != IntPtr.Zero)
            {
                NativeLibrary.Free(_module);
                _module = IntPtr.Zero;
            }
        }
    }
}
