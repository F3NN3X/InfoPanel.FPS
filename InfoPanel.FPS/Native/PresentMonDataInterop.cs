using System.Runtime.InteropServices;

namespace InfoPanel.FPS.Native
{
    /// <summary>
    /// Blittable mirror of ipm_frame_metrics from native/PresentMonData/PresentMonData.h.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct IpmFrameMetrics
    {
        public uint process_id;
        public uint frame_id;

        public double ms_between_presents;
        public double ms_in_present_api;
        public double ms_cpu_busy;
        public double ms_cpu_wait;
        public double ms_cpu_time;

        public double ms_gpu_latency;
        public double ms_gpu_busy;
        public double ms_gpu_wait;
        public double ms_gpu_time;

        public double ms_display_latency;
        public double ms_until_displayed;
        public double ms_displayed_time;
        public double ms_between_display_change;

        public double ms_animation_error;
        public double ms_pc_latency;
        public double ms_click_to_photon_latency;

        public int present_mode;
        public int frame_type;
        public int sync_interval;
        public uint present_flags;
        public int runtime;
        public int allows_tearing;

        public ulong swap_chain_address;
        public ulong present_qpc;
        public ulong display_qpc;

        public int is_displayed;
        public int is_dropped;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct IpmTelemetry
    {
        public double gpu_power_w;
        public double gpu_temperature_c;
        public double gpu_clock_mhz;
        public double gpu_memory_used_mb;
        public double gpu_memory_size_mb;
        public double gpu_utilization_percent;
        public double gpu_fan_rpm;
        public int gpu_available;
    }

    /// <summary>
    /// Explicit loader/delegates for infopanel-presentmon.dll so it is resolved from the plugin
    /// folder rather than relying on the host's DLL search path.
    /// </summary>
    public sealed class PresentMonDataNative : IDisposable
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int IpmSetFrameTypeEnabled(int enabled);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int IpmInitialize([MarshalAs(UnmanagedType.LPWStr)] string sessionName);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int IpmStartTracking(uint processId);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int IpmStopTracking(uint processId);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int IpmPoll([Out] IpmFrameMetrics[] frames, uint maxFrames, out uint outCount);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void IpmShutdown();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr IpmLastError();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int IpmPollTelemetry(out IpmTelemetry telemetry);

        private IntPtr _module;
        private readonly IpmSetFrameTypeEnabled _setFrameTypeEnabled;
        private readonly IpmInitialize _initialize;
        private readonly IpmStartTracking _startTracking;
        private readonly IpmStopTracking _stopTracking;
        private readonly IpmPoll _poll;
        private readonly IpmShutdown _shutdown;
        private readonly IpmLastError _lastError;
        private readonly IpmPollTelemetry _pollTelemetry;

        public PresentMonDataNative(string dllPath)
        {
            if (!File.Exists(dllPath))
                throw new FileNotFoundException("infopanel-presentmon.dll was not found.", dllPath);

            _module = NativeLibrary.Load(dllPath);
            _setFrameTypeEnabled = Bind<IpmSetFrameTypeEnabled>("ipm_set_frame_type_enabled");
            _initialize = Bind<IpmInitialize>("ipm_initialize");
            _startTracking = Bind<IpmStartTracking>("ipm_start_tracking");
            _stopTracking = Bind<IpmStopTracking>("ipm_stop_tracking");
            _poll = Bind<IpmPoll>("ipm_poll");
            _shutdown = Bind<IpmShutdown>("ipm_shutdown");
            _lastError = Bind<IpmLastError>("ipm_last_error");
            _pollTelemetry = Bind<IpmPollTelemetry>("ipm_poll_telemetry");
        }

        private T Bind<T>(string exportName) where T : Delegate
        {
            return Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_module, exportName));
        }

        public int SetFrameTypeEnabled(bool enabled) => _setFrameTypeEnabled(enabled ? 1 : 0);
        public int Initialize(string sessionName) => _initialize(sessionName);
        public int StartTracking(uint processId) => _startTracking(processId);
        public int StopTracking(uint processId) => _stopTracking(processId);
        public int Poll(IpmFrameMetrics[] frames, uint maxFrames, out uint count) => _poll(frames, maxFrames, out count);
        public int PollTelemetry(out IpmTelemetry telemetry) => _pollTelemetry(out telemetry);
        public void Shutdown() => _shutdown();

        public string LastError()
        {
            try
            {
                return Marshal.PtrToStringAnsi(_lastError()) ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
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
