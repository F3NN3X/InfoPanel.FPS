namespace InfoPanel.FPS.Models
{
    /// <summary>
    /// Represents performance metrics for a monitored application.
    /// </summary>
    public class PerformanceMetrics
    {
        /// <summary>
        /// Current frames per second (displayed FPS, falling back to presented FPS).
        /// </summary>
        public float Fps { get; set; }

        /// <summary>
        /// Current frame time in milliseconds.
        /// </summary>
        public float FrameTime { get; set; }

        /// <summary>
        /// 1% low FPS (99th percentile) calculated from the frame time buffer.
        /// </summary>
        public float OnePercentLowFps { get; set; }

        /// <summary>
        /// 0.1% low FPS (99.9th percentile) calculated from the raw frame time buffer.
        /// </summary>
        public float ZeroPointOnePercentLowFps { get; set; }

        /// <summary>
        /// Frames presented to the GPU per second.
        /// </summary>
        public float PresentedFps { get; set; }

        /// <summary>
        /// Frames actually displayed per second, from PresentMon's displayed-rate metric.
        /// </summary>
        public float DisplayedFps { get; set; }

        /// <summary>
        /// Average FPS since monitoring started.
        /// </summary>
        public float AverageFps { get; set; }

        /// <summary>
        /// Minimum one-second FPS sample since monitoring started.
        /// </summary>
        public float MinFps { get; set; }

        /// <summary>
        /// Maximum one-second FPS sample since monitoring started.
        /// </summary>
        public float MaxFps { get; set; }

        /// <summary>
        /// GPU time in milliseconds.
        /// </summary>
        public float GpuTimeMs { get; set; }

        /// <summary>
        /// Time the GPU was busy in milliseconds.
        /// </summary>
        public float GpuBusyMs { get; set; }

        /// <summary>
        /// Time the GPU was waiting in milliseconds.
        /// </summary>
        public float GpuWaitMs { get; set; }

        /// <summary>
        /// Time the CPU was busy in milliseconds.
        /// </summary>
        public float CpuBusyMs { get; set; }

        /// <summary>
        /// Time the CPU was waiting in milliseconds.
        /// </summary>
        public float CpuWaitMs { get; set; }

        /// <summary>
        /// Display latency in milliseconds.
        /// </summary>
        public float DisplayLatencyMs { get; set; }

        /// <summary>
        /// GPU latency in milliseconds.
        /// </summary>
        public float GpuLatencyMs { get; set; }

        /// <summary>
        /// Animation error in milliseconds.
        /// </summary>
        public float AnimationErrorMs { get; set; }

        /// <summary>
        /// Present sync interval, or "-" when unavailable.
        /// </summary>
        public string SyncInterval { get; set; } = "-";

        /// <summary>
        /// Whether the application allows tearing ("Yes", "No" or "-").
        /// </summary>
        public string AllowsTearing { get; set; } = "-";

        /// <summary>
        /// Dropped frames as a percentage of presented frames.
        /// </summary>
        public float DroppedFramesPercent { get; set; }

        /// <summary>
        /// GPU utilization as a percentage.
        /// </summary>
        public float GpuUtilizationPercent { get; set; }

        /// <summary>
        /// GPU board power in watts.
        /// </summary>
        public float GpuPowerWatts { get; set; }

        /// <summary>
        /// GPU temperature in degrees Celsius.
        /// </summary>
        public float GpuTemperatureCelsius { get; set; }

        /// <summary>
        /// GPU clock in MHz.
        /// </summary>
        public float GpuClockMhz { get; set; }

        /// <summary>
        /// GPU memory used in MB.
        /// </summary>
        public float GpuMemoryUsedMb { get; set; }

        /// <summary>
        /// True when the GPU telemetry provider returned values for this snapshot. When false,
        /// the telemetry numbers are reported as unavailable (NaN) instead of 0.
        /// </summary>
        public bool GpuTelemetryAvailable { get; set; }

        /// <summary>
        /// GPU name reported by PresentMon introspection.
        /// </summary>
        public string GpuName { get; set; } = string.Empty;

        /// <summary>
        /// Graphics runtime reported by PresentMon (DXGI, D3D9, ...).
        /// </summary>
        public string GraphicsApi { get; set; } = "-";

        /// <summary>
        /// Present mode reported by PresentMon.
        /// </summary>
        public string PresentMode { get; set; } = "-";

        /// <summary>
        /// Derived display mode (Fullscreen, Borderless, Windowed, ...).
        /// </summary>
        public string DisplayMode { get; set; } = "-";

        /// <summary>
        /// Frame generation technique reported by PresentMon.
        /// </summary>
        public string FrameGeneration { get; set; } = "-";

        /// <summary>
        /// PresentMon host/status text.
        /// </summary>
        public string Status { get; set; } = string.Empty;

        /// <summary>
        /// Total number of frame time samples collected.
        /// </summary>
        public int FrameTimeCount { get; set; }

        /// <summary>
        /// The last frames' times in milliseconds, oldest first, for the
        /// <c>frametime-history</c> table. Null when the backend keeps none.
        /// </summary>
        public float[]? RecentFrameTimes { get; set; }

        /// <summary>
        /// Frames rendered and displayed by the application per second, excluding
        /// PresentMon-classified generated frames.
        /// </summary>
        public float ApplicationFps { get; set; }

        /// <summary>
        /// Average time a displayed frame stayed on screen, in milliseconds.
        /// </summary>
        public float DisplayedFrameTimeMs { get; set; }

        /// <summary>
        /// CPU frame time (busy plus wait), in milliseconds.
        /// </summary>
        public float CpuTimeMs { get; set; }

        /// <summary>
        /// Total GPU work duration for the frame, in milliseconds.
        /// </summary>
        public float GpuDurationMs { get; set; }

        /// <summary>
        /// GPU video engine duration, in milliseconds.
        /// </summary>
        public float VideoDurationMs { get; set; }

        /// <summary>
        /// GPU video engine busy time, in milliseconds.
        /// </summary>
        public float VideoBusyMs { get; set; }

        /// <summary>
        /// Time from Present() until the frame was displayed, in milliseconds.
        /// </summary>
        public float PresentToDisplayLatencyMs { get; set; }

        /// <summary>
        /// Time the frame was displayed, in milliseconds.
        /// </summary>
        public float DisplayedTimeMs { get; set; }

        /// <summary>
        /// Time from Present() until GPU work completed, in milliseconds.
        /// </summary>
        public float RenderLatencyMs { get; set; }

        /// <summary>
        /// Time from Present() until GPU work started, in milliseconds.
        /// </summary>
        public float RenderStartLatencyMs { get; set; }

        /// <summary>
        /// GPU-ready to display latency, in milliseconds.
        /// </summary>
        public float ReadyToDisplayLatencyMs { get; set; }

        /// <summary>
        /// Time spent inside the Present() call, in milliseconds.
        /// </summary>
        public float PresentApiMs { get; set; }

        /// <summary>
        /// NVIDIA PC latency (input to display), in milliseconds.
        /// </summary>
        public float PcLatencyMs { get; set; }

        /// <summary>
        /// Mouse click to photon latency, in milliseconds.
        /// </summary>
        public float ClickToPhotonLatencyMs { get; set; }

        /// <summary>
        /// Any input to photon latency, in milliseconds.
        /// </summary>
        public float AllInputPhotonLatencyMs { get; set; }

        /// <summary>
        /// Instrumented input timestamp latency, in milliseconds.
        /// </summary>
        public float InstrumentedInputTimeMs { get; set; }

        /// <summary>
        /// Instrumented latency from frame start to display, in milliseconds.
        /// </summary>
        public float InstrumentedLatencyMs { get; set; }

        /// <summary>
        /// Instrumented render latency, in milliseconds.
        /// </summary>
        public float InstrumentedRenderLatencyMs { get; set; }

        /// <summary>
        /// Instrumented sleep time, in milliseconds.
        /// </summary>
        public float InstrumentedSleepMs { get; set; }

        /// <summary>
        /// Instrumented GPU latency, in milliseconds.
        /// </summary>
        public float InstrumentedGpuLatencyMs { get; set; }

        /// <summary>
        /// Time between simulation starts, in milliseconds.
        /// </summary>
        public float BetweenSimulationStartMs { get; set; }

        /// <summary>
        /// Time the CPU started animation work, in milliseconds.
        /// </summary>
        public float AnimationTimeMs { get; set; }

        /// <summary>
        /// NVIDIA PCL flip delay, in milliseconds.
        /// </summary>
        public float FlipDelayMs { get; set; }

        /// <summary>
        /// Time since the last tracked input, in milliseconds.
        /// </summary>
        public float SinceInputMs { get; set; }

        /// <summary>
        /// D3D12 pipeline state object compile starts attributed to the frame.
        /// </summary>
        public int PsoCompileCount { get; set; }

        /// <summary>
        /// Total PSO compile time attributed to the frame, in milliseconds.
        /// </summary>
        public float PsoCompileTimeMs { get; set; }

        /// <summary>
        /// Share of the frame during which a PSO compile was active.
        /// </summary>
        public float PsoCompileBusyPercent { get; set; }

        /// <summary>
        /// Raw PresentMon present flags.
        /// </summary>
        public string PresentFlags { get; set; } = "-";

        /// <summary>
        /// Active GPU throttle limits reported by PresentMon telemetry.
        /// </summary>
        public string GpuLimit { get; set; } = "-";

        /// <summary>
        /// GPU board (card) power in watts.
        /// </summary>
        public float GpuCardPowerWatts { get; set; }

        /// <summary>
        /// GPU sustained power limit in watts.
        /// </summary>
        public float GpuPowerLimitWatts { get; set; }

        /// <summary>
        /// GPU core voltage in volts.
        /// </summary>
        public float GpuVoltageVolts { get; set; }

        /// <summary>
        /// GPU effective clock in MHz.
        /// </summary>
        public float GpuEffectiveClockMhz { get; set; }

        /// <summary>
        /// GPU voltage regulator temperature in degrees Celsius.
        /// </summary>
        public float GpuVrTemperatureCelsius { get; set; }

        /// <summary>
        /// GPU fan speed as a percentage of maximum.
        /// </summary>
        public float GpuFanPercent { get; set; }

        /// <summary>
        /// GPU fan speed in RPM.
        /// </summary>
        public float GpuFanRpm { get; set; }

        /// <summary>
        /// 3D/compute engine utilization as a percentage.
        /// </summary>
        public float GpuRenderComputeUtilizationPercent { get; set; }

        /// <summary>
        /// Media engine utilization as a percentage.
        /// </summary>
        public float GpuMediaUtilizationPercent { get; set; }

        /// <summary>
        /// GPU memory power in watts.
        /// </summary>
        public float GpuMemoryPowerWatts { get; set; }

        /// <summary>
        /// GPU memory voltage in volts.
        /// </summary>
        public float GpuMemoryVoltageVolts { get; set; }

        /// <summary>
        /// GPU memory clock in MHz.
        /// </summary>
        public float GpuMemoryClockMhz { get; set; }

        /// <summary>
        /// GPU memory effective clock in MHz.
        /// </summary>
        public float GpuMemoryEffectiveClockMhz { get; set; }

        /// <summary>
        /// GPU memory effective bandwidth in Gbps.
        /// </summary>
        public float GpuMemoryEffectiveBandwidthGbps { get; set; }

        /// <summary>
        /// GPU memory temperature in degrees Celsius.
        /// </summary>
        public float GpuMemoryTemperatureCelsius { get; set; }

        /// <summary>
        /// GPU memory utilization as a percentage.
        /// </summary>
        public float GpuMemoryUtilizationPercent { get; set; }

        /// <summary>
        /// GPU memory total capacity in MB.
        /// </summary>
        public float GpuMemoryTotalMb { get; set; }

        /// <summary>
        /// Maximum GPU memory bandwidth in Gbps.
        /// </summary>
        public float GpuMemoryMaxBandwidthGbps { get; set; }

        /// <summary>
        /// GPU memory write bandwidth in Gbps.
        /// </summary>
        public float GpuMemoryWriteBandwidthGbps { get; set; }

        /// <summary>
        /// GPU memory read bandwidth in Gbps.
        /// </summary>
        public float GpuMemoryReadBandwidthGbps { get; set; }

        /// <summary>
        /// GPU overvoltage increment as a percentage of maximum.
        /// </summary>
        public float GpuOvervoltagePercent { get; set; }

        /// <summary>
        /// GPU temperature as a percentage of the thermal margin.
        /// </summary>
        public float GpuTemperaturePercent { get; set; }

        /// <summary>
        /// GPU power draw as a percentage of the default maximum.
        /// </summary>
        public float GpuPowerPercent { get; set; }

        /// <summary>
        /// Indicates whether the metrics are valid and should be displayed.
        /// </summary>
        public bool IsValid => Fps > 0 && FrameTime > 0;
    }

    /// <summary>
    /// Represents information about the currently monitored window.
    /// </summary>
    public class WindowInformation
    {
        /// <summary>
        /// Process ID of the monitored application.
        /// </summary>
        public uint ProcessId { get; set; }

        /// <summary>
        /// Process name of the monitored application (without .exe).
        /// </summary>
        public string ProcessName { get; set; } = string.Empty;

        /// <summary>
        /// Title of the monitored window.
        /// </summary>
        public string WindowTitle { get; set; } = string.Empty;

        /// <summary>
        /// Handle to the monitored window.
        /// </summary>
        public IntPtr WindowHandle { get; set; }

        /// <summary>
        /// Indicates whether the window is currently fullscreen.
        /// </summary>
        public bool IsFullscreen { get; set; }

        /// <summary>
        /// Indicates whether this represents a valid monitored window.
        /// </summary>
        public bool IsValid => ProcessId > 0 && WindowHandle != IntPtr.Zero;
    }

    /// <summary>
    /// Represents display and system information.
    /// </summary>
    public class SystemInformation
    {
        /// <summary>
        /// Display resolution in "width x height" format.
        /// </summary>
        public string Resolution { get; set; } = "0 x 0";

        /// <summary>
        /// Display refresh rate in Hz.
        /// </summary>
        public uint RefreshRate { get; set; }

        /// <summary>
        /// Name of the system's graphics card.
        /// </summary>
        public string GpuName { get; set; } = "Unknown GPU";
    }

    /// <summary>
    /// Represents the current monitoring state.
    /// </summary>
    public class MonitoringState
    {
        /// <summary>
        /// Current performance metrics.
        /// </summary>
        public PerformanceMetrics Performance { get; set; } = new();

        /// <summary>
        /// Current window information.
        /// </summary>
        public WindowInformation Window { get; set; } = new();

        /// <summary>
        /// Current system information.
        /// </summary>
        public SystemInformation System { get; set; } = new();

        /// <summary>
        /// Indicates whether monitoring is currently active.
        /// </summary>
        public bool IsMonitoring { get; set; }

        /// <summary>
        /// Current PresentMon service status.
        /// </summary>
        public string Status { get; set; } = "Not started";

        /// <summary>
        /// Timestamp of the last update.
        /// </summary>
        public DateTime LastUpdate { get; set; } = DateTime.MinValue;
    }
}