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

        public ulong time_in_seconds;
        public double present_start_ms;
        public double cpu_start_ms;
        public ulong cpu_start_qpc;

        public double ms_until_render_start;
        public double ms_until_render_complete;
        public double ms_ready_time_to_display_latency;
        public double ms_gpu_duration;
        public double ms_video_duration;
        public double ms_video_busy;

        public double ms_since_input;
        public double ms_all_input_photon_latency;
        public double ms_instrumented_input_time;

        public double ms_instrumented_latency;
        public double ms_instrumented_render_latency;
        public double ms_instrumented_sleep;
        public double ms_instrumented_gpu_latency;
        public double ms_between_sim_starts;

        public double ms_animation_time;
        public double ms_flip_delay;

        public ulong pso_compile_count;
        public double ms_pso_compile_time;
        public double pso_compile_busy_percent;

        public ulong present_id;
        public ulong vidpn_source_id;
        public uint vidpn_layer_index;
        public uint thread_id;
        public uint app_frame_id;
        public uint pcl_frame_id;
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

        public double gpu_card_power_w;
        public double gpu_power_limit_w;
        public double gpu_voltage_v;
        public double gpu_effective_clock_mhz;
        public double gpu_vr_temperature_c;
        public double gpu_fan_percent;
        public double gpu_render_compute_utilization_percent;
        public double gpu_media_utilization_percent;

        public double gpu_memory_power_w;
        public double gpu_memory_voltage_v;
        public double gpu_memory_clock_mhz;
        public double gpu_memory_effective_clock_mhz;
        public double gpu_memory_effective_bandwidth_gbps;
        public double gpu_memory_temperature_c;
        public double gpu_memory_utilization_percent;
        public double gpu_memory_max_bandwidth_bps;
        public double gpu_memory_write_bandwidth_bps;
        public double gpu_memory_read_bandwidth_bps;

        public double gpu_overvoltage_percent;
        public double gpu_temperature_percent;
        public double gpu_power_percent;

        public int gpu_power_limited;
        public int gpu_temperature_limited;
        public int gpu_current_limited;
        public int gpu_voltage_limited;
        public int gpu_utilization_limited;
        public int gpu_memory_power_limited;
        public int gpu_memory_temperature_limited;
        public int gpu_memory_current_limited;
        public int gpu_memory_voltage_limited;
        public int gpu_memory_utilization_limited;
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
        private delegate int IpmSetAdvancedMode(int enabled);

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

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate uint IpmStructSize();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr IpmProviderMode();

        private IntPtr _module;
        private readonly IpmSetFrameTypeEnabled _setFrameTypeEnabled;
        private readonly IpmSetAdvancedMode _setAdvancedMode;
        private readonly IpmInitialize _initialize;
        private readonly IpmStartTracking _startTracking;
        private readonly IpmStopTracking _stopTracking;
        private readonly IpmPoll _poll;
        private readonly IpmShutdown _shutdown;
        private readonly IpmLastError _lastError;
        private readonly IpmPollTelemetry _pollTelemetry;
        private readonly IpmStructSize _frameMetricsSize;
        private readonly IpmStructSize _telemetrySize;
        private readonly IpmProviderMode _providerMode;

        public PresentMonDataNative(string dllPath)
        {
            if (!File.Exists(dllPath))
                throw new FileNotFoundException("infopanel-presentmon.dll was not found.", dllPath);

            _module = NativeLibrary.Load(dllPath);
            _setFrameTypeEnabled = Bind<IpmSetFrameTypeEnabled>("ipm_set_frame_type_enabled");
            _setAdvancedMode = Bind<IpmSetAdvancedMode>("ipm_set_advanced_mode");
            _initialize = Bind<IpmInitialize>("ipm_initialize");
            _startTracking = Bind<IpmStartTracking>("ipm_start_tracking");
            _stopTracking = Bind<IpmStopTracking>("ipm_stop_tracking");
            _poll = Bind<IpmPoll>("ipm_poll");
            _shutdown = Bind<IpmShutdown>("ipm_shutdown");
            _lastError = Bind<IpmLastError>("ipm_last_error");
            _pollTelemetry = Bind<IpmPollTelemetry>("ipm_poll_telemetry");
            _frameMetricsSize = Bind<IpmStructSize>("ipm_frame_metrics_size");
            _telemetrySize = Bind<IpmStructSize>("ipm_telemetry_size");
            _providerMode = Bind<IpmProviderMode>("ipm_provider_mode");

            VerifyStructSize("ipm_frame_metrics", _frameMetricsSize(), (uint)Marshal.SizeOf<IpmFrameMetrics>());
            VerifyStructSize("ipm_telemetry", _telemetrySize(), (uint)Marshal.SizeOf<IpmTelemetry>());
        }

        private static void VerifyStructSize(string name, uint actual, uint expected)
        {
            if (actual != expected)
            {
                throw new InvalidOperationException(
                    $"infopanel-presentmon.dll ABI mismatch for {name}: native={actual} bytes, managed={expected} bytes.");
            }
        }

        private T Bind<T>(string exportName) where T : Delegate
        {
            return Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_module, exportName));
        }

        public int SetFrameTypeEnabled(bool enabled) => _setFrameTypeEnabled(enabled ? 1 : 0);
        public int SetAdvancedMode(bool enabled) => _setAdvancedMode(enabled ? 1 : 0);
        public int Initialize(string sessionName) => _initialize(sessionName);
        public int StartTracking(uint processId) => _startTracking(processId);
        public int StopTracking(uint processId) => _stopTracking(processId);
        public int Poll(IpmFrameMetrics[] frames, uint maxFrames, out uint count) => _poll(frames, maxFrames, out count);
        public int PollTelemetry(out IpmTelemetry telemetry) => _pollTelemetry(out telemetry);
        public void Shutdown() => _shutdown();

        public string ProviderMode()
        {
            try
            {
                return Marshal.PtrToStringAnsi(_providerMode()) ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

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
            // The native provider is shut down explicitly before dispose. Do not call
            // NativeLibrary.Free here: PresentMon keeps process-wide ETW/provider state and
            // unloading the module during host shutdown can fail-fast the process. Windows
            // releases the module when the host exits.
        }
    }
}
