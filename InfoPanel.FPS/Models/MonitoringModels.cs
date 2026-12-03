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
        /// Frames produced by the application per second (before frame generation).
        /// </summary>
        public float ApplicationFps { get; set; }

        /// <summary>
        /// Frames actually displayed per second. When this is higher than the presented
        /// rate, frame generation or display-side frame repetition is active.
        /// </summary>
        public float DisplayedFps { get; set; }

        /// <summary>
        /// Estimated generated frames per second (displayed minus presented).
        /// </summary>
        public float GeneratedFps { get; set; }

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
        /// GPU name reported by PresentMon introspection.
        /// </summary>
        public string GpuName { get; set; } = string.Empty;

        /// <summary>
        /// Graphics runtime reported by PresentMon (DXGI, D3D9, ...).
        /// </summary>
        public string GraphicsApi { get; set; } = "-";

        /// <summary>
        /// Upscaling technology and quality, for example "NVIDIA DLSS (Quality)".
        /// </summary>
        public string Upscaler { get; set; } = "-";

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