namespace InfoPanel.FPS.Constants
{
    /// <summary>
    /// Contains configuration constants used throughout the FPS monitoring plugin.
    /// </summary>
    public static class MonitoringConstants
    {
        /// <summary>
        /// Maximum number of frame time samples to store in the circular buffer.
        /// </summary>
        public const int MaxFrameTimes = 1000;

        /// <summary>
        /// Number of retry attempts for FpsInspector startup.
        /// </summary>
        public const int RetryAttempts = 3;

        /// <summary>
        /// Delay between retry attempts in milliseconds.
        /// </summary>
        public const int RetryDelayMs = 1000;

        /// <summary>
        /// Minimum number of frame times required for valid 1% low FPS calculation.
        /// </summary>
        public const int MinFrameTimesForLowFps = 10;

        /// <summary>
        /// Recalculate 1% low FPS every N frames.
        /// </summary>
        public const int LowFpsRecalcInterval = 30;

        /// <summary>
        /// Debounce window events by this many milliseconds.
        /// </summary>
        public const int EventDebounceMs = 500;

        /// <summary>
        /// Require this percentage of monitor area coverage for fullscreen detection.
        /// </summary>
        public const float FullscreenAreaThreshold = 0.95f;

        /// <summary>
        /// Update interval for UI sensors in seconds.
        /// </summary>
        public const int UiUpdateIntervalSeconds = 1;

        /// <summary>
        /// Size of the histogram used for 1% low FPS calculation.
        /// </summary>
        public const int HistogramSize = 100;
    }

    /// <summary>
    /// Contains sensor configuration constants.
    /// Existing ids are kept stable because the InfoPanel dashboard reads them.
    /// </summary>
    public static class SensorConstants
    {
        public const string FpsSensorId = "fps";
        public const string OnePercentLowFpsSensorId = "1% low fps";
        public const string ZeroPointOnePercentLowSensorId = "0.1% low";
        public const string CurrentFrameTimeSensorId = "current frame time";
        public const string WindowTitleSensorId = "windowtitle";
        public const string ResolutionSensorId = "resolution";
        public const string RefreshRateSensorId = "refreshrate";
        public const string GpuNameSensorId = "gpu-name";
        public const string AverageFpsSensorId = "avg-fps";
        public const string MinFpsSensorId = "min-fps";
        public const string MaxFpsSensorId = "max-fps";
        public const string PresentedFpsSensorId = "presented fps";
        public const string ApplicationFpsSensorId = "application fps";
        public const string GpuBusySensorId = "gpu busy";
        public const string GpuWaitSensorId = "gpu wait";
        public const string GpuTimeSensorId = "gpu time";
        public const string CpuBusySensorId = "cpu busy";
        public const string CpuWaitSensorId = "cpu wait";
        public const string DisplayLatencySensorId = "display latency";
        public const string GpuLatencySensorId = "gpu latency";
        public const string AnimationErrorSensorId = "animation error";
        public const string SyncIntervalSensorId = "sync interval";
        public const string TearingSensorId = "tearing";
        public const string DroppedFramesSensorId = "dropped frames";
        public const string GraphicsApiSensorId = "graphics-api";
        public const string PresentModeSensorId = "present mode";
        public const string DisplayModeSensorId = "display-mode";
        public const string FrameGenerationSensorId = "frame generation";
        public const string GpuUtilizationSensorId = "gpu utilization";
        public const string GpuPowerSensorId = "gpu power";
        public const string GpuTemperatureSensorId = "gpu temperature";
        public const string GpuClockSensorId = "gpu clock";
        public const string GpuMemoryUsedSensorId = "gpu memory used";
        public const string CpuUtilizationSensorId = "cpu utilization";
        public const string CpuPowerSensorId = "cpu power";
        public const string CpuTemperatureSensorId = "cpu temperature";
        public const string CpuClockSensorId = "cpu clock";
        public const string StatusSensorId = "status";

        public const string FpsSensorDisplayName = "Frames Per Second";
        public const string OnePercentLowFpsSensorDisplayName = "1% Low FPS";
        public const string ZeroPointOnePercentLowSensorDisplayName = "0.1% Low FPS";
        public const string CurrentFrameTimeSensorDisplayName = "Current Frame Time";
        public const string WindowTitleSensorDisplayName = "Currently Capturing";
        public const string ResolutionSensorDisplayName = "Display Resolution";
        public const string RefreshRateSensorDisplayName = "Display Refresh Rate";
        public const string GpuNameSensorDisplayName = "GPU Name";
        public const string AverageFpsSensorDisplayName = "Average FPS";
        public const string MinFpsSensorDisplayName = "Minimum FPS";
        public const string MaxFpsSensorDisplayName = "Maximum FPS";
        public const string PresentedFpsSensorDisplayName = "Presented FPS";
        public const string ApplicationFpsSensorDisplayName = "Application FPS";
        public const string GpuBusySensorDisplayName = "GPU Busy";
        public const string GpuWaitSensorDisplayName = "GPU Wait";
        public const string GpuTimeSensorDisplayName = "GPU Time";
        public const string CpuBusySensorDisplayName = "CPU Busy";
        public const string CpuWaitSensorDisplayName = "CPU Wait";
        public const string DisplayLatencySensorDisplayName = "Display Latency";
        public const string GpuLatencySensorDisplayName = "GPU Latency";
        public const string AnimationErrorSensorDisplayName = "Animation Error";
        public const string SyncIntervalSensorDisplayName = "Sync Interval";
        public const string TearingSensorDisplayName = "Allows Tearing";
        public const string DroppedFramesSensorDisplayName = "Dropped Frames";
        public const string GraphicsApiSensorDisplayName = "Graphics API";
        public const string PresentModeSensorDisplayName = "Present Mode";
        public const string DisplayModeSensorDisplayName = "Display Mode";
        public const string FrameGenerationSensorDisplayName = "Frame Generation";
        public const string GpuUtilizationSensorDisplayName = "GPU Utilization";
        public const string GpuPowerSensorDisplayName = "GPU Power";
        public const string GpuTemperatureSensorDisplayName = "GPU Temperature";
        public const string GpuClockSensorDisplayName = "GPU Clock";
        public const string GpuMemoryUsedSensorDisplayName = "GPU Memory Used";
        public const string CpuUtilizationSensorDisplayName = "CPU Utilization";
        public const string CpuPowerSensorDisplayName = "CPU Power";
        public const string CpuTemperatureSensorDisplayName = "CPU Temperature";
        public const string CpuClockSensorDisplayName = "CPU Clock";
        public const string StatusSensorDisplayName = "PresentMon Status";

        public const string FpsUnit = "FPS";
        public const string FrameTimeUnit = "ms";
        public const string RefreshRateUnit = "Hz";
        public const string PercentUnit = "%";
        public const string PowerUnit = "W";
        public const string TemperatureUnit = "°C";
        public const string ClockUnit = "MHz";
        public const string MemoryUnit = "MB";

        public const string DefaultWindowTitle = "Nothing to capture";
        public const string DefaultResolution = "0 x 0";
        public const string DefaultGpuName = "Unknown GPU";
        public const string NoCapture = "-";
    }
}