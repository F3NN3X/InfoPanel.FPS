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
        public const string DisplayedFpsSensorId = "displayed fps";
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
        public const string StatusSensorId = "status";

        public const string FrameTimeGraphSensorId = "frametime-graph";

        public const string FrameHistoryTableId = "frame-history";
        public const string FrameTimeHistoryTableId = "frametime-history";

        public const string ApplicationFpsSensorId = "app fps";
        public const string DisplayedFrameTimeSensorId = "displayed frame time";
        public const string CpuTimeSensorId = "cpu time";
        public const string GpuDurationSensorId = "gpu duration";
        public const string VideoBusySensorId = "video busy";
        public const string VideoDurationSensorId = "video duration";
        public const string PresentToDisplayLatencySensorId = "present to display";
        public const string DisplayedTimeSensorId = "displayed time";
        public const string RenderLatencySensorId = "render latency";
        public const string RenderStartLatencySensorId = "render start latency";
        public const string ReadyToDisplayLatencySensorId = "ready to display";
        public const string PresentApiSensorId = "present api";
        public const string PcLatencySensorId = "pc latency";
        public const string ClickToPhotonSensorId = "click to photon";
        public const string AllInputPhotonSensorId = "all input photon";
        public const string InstrumentedInputTimeSensorId = "instrumented input";
        public const string InstrumentedLatencySensorId = "instrumented latency";
        public const string InstrumentedRenderLatencySensorId = "instrumented render latency";
        public const string InstrumentedSleepSensorId = "instrumented sleep";
        public const string InstrumentedGpuLatencySensorId = "instrumented gpu latency";
        public const string BetweenSimStartSensorId = "between simulation start";
        public const string AnimationTimeSensorId = "animation time";
        public const string FlipDelaySensorId = "flip delay";
        public const string SinceInputSensorId = "since input";
        public const string PsoCompileCountSensorId = "pso compile count";
        public const string PsoCompileTimeSensorId = "pso compile time";
        public const string PsoCompileBusySensorId = "pso compile busy";
        public const string PresentFlagsSensorId = "present flags";
        public const string GpuLimitSensorId = "gpu limit";
        public const string GpuCardPowerSensorId = "gpu card power";
        public const string GpuPowerLimitSensorId = "gpu power limit";
        public const string GpuVoltageSensorId = "gpu voltage";
        public const string GpuEffectiveClockSensorId = "gpu effective clock";
        public const string GpuVrTemperatureSensorId = "gpu vr temperature";
        public const string GpuFanSensorId = "gpu fan";
        public const string GpuFanRpmSensorId = "gpu fan rpm";
        public const string GpuRenderUtilizationSensorId = "gpu render utilization";
        public const string GpuMediaUtilizationSensorId = "gpu media utilization";
        public const string GpuMemoryPowerSensorId = "gpu memory power";
        public const string GpuMemoryVoltageSensorId = "gpu memory voltage";
        public const string GpuMemoryClockSensorId = "gpu memory clock";
        public const string GpuMemoryEffectiveClockSensorId = "gpu memory effective clock";
        public const string GpuMemoryEffectiveBandwidthSensorId = "gpu memory effective bandwidth";
        public const string GpuMemoryTemperatureSensorId = "gpu memory temperature";
        public const string GpuMemoryUtilizationSensorId = "gpu memory utilization";
        public const string GpuMemoryTotalSensorId = "gpu memory total";
        public const string GpuMemoryMaxBandwidthSensorId = "gpu memory max bandwidth";
        public const string GpuMemoryWriteBandwidthSensorId = "gpu memory write bandwidth";
        public const string GpuMemoryReadBandwidthSensorId = "gpu memory read bandwidth";
        public const string GpuOvervoltageSensorId = "gpu overvoltage";
        public const string GpuTemperaturePercentSensorId = "gpu temperature percent";
        public const string GpuPowerPercentSensorId = "gpu power percent";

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
        public const string DisplayedFpsSensorDisplayName = "Displayed FPS";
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
        public const string StatusSensorDisplayName = "PresentMon Status";

        public const string FrameTimeGraphSensorDisplayName = "Frame Time Graph";

        public const string FrameHistoryTableDisplayName = "Frame History (last 60 s)";
        public const string FrameTimeHistoryTableDisplayName = "Frametime History";

        public const string ApplicationFpsSensorDisplayName = "Application FPS";
        public const string DisplayedFrameTimeSensorDisplayName = "Displayed Frame Time";
        public const string CpuTimeSensorDisplayName = "CPU Time";
        public const string GpuDurationSensorDisplayName = "GPU Duration";
        public const string VideoBusySensorDisplayName = "Video Busy";
        public const string VideoDurationSensorDisplayName = "Video Duration";
        public const string PresentToDisplayLatencySensorDisplayName = "Present To Display";
        public const string DisplayedTimeSensorDisplayName = "Displayed Time";
        public const string RenderLatencySensorDisplayName = "Render Latency";
        public const string RenderStartLatencySensorDisplayName = "Render Start Latency";
        public const string ReadyToDisplayLatencySensorDisplayName = "Ready To Display";
        public const string PresentApiSensorDisplayName = "Present API Time";
        public const string PcLatencySensorDisplayName = "PC Latency";
        public const string ClickToPhotonSensorDisplayName = "Click To Photon";
        public const string AllInputPhotonSensorDisplayName = "All Input To Photon";
        public const string InstrumentedInputTimeSensorDisplayName = "Instrumented Input";
        public const string InstrumentedLatencySensorDisplayName = "Instrumented Latency";
        public const string InstrumentedRenderLatencySensorDisplayName = "Instrumented Render Latency";
        public const string InstrumentedSleepSensorDisplayName = "Instrumented Sleep";
        public const string InstrumentedGpuLatencySensorDisplayName = "Instrumented GPU Latency";
        public const string BetweenSimStartSensorDisplayName = "Between Simulation Start";
        public const string AnimationTimeSensorDisplayName = "Animation Time";
        public const string FlipDelaySensorDisplayName = "Flip Delay";
        public const string SinceInputSensorDisplayName = "Since Input";
        public const string PsoCompileCountSensorDisplayName = "PSO Compile Count";
        public const string PsoCompileTimeSensorDisplayName = "PSO Compile Time";
        public const string PsoCompileBusySensorDisplayName = "PSO Compile Busy";
        public const string PresentFlagsSensorDisplayName = "Present Flags";
        public const string GpuLimitSensorDisplayName = "GPU Limit";
        public const string GpuCardPowerSensorDisplayName = "GPU Card Power";
        public const string GpuPowerLimitSensorDisplayName = "GPU Power Limit";
        public const string GpuVoltageSensorDisplayName = "GPU Voltage";
        public const string GpuEffectiveClockSensorDisplayName = "GPU Effective Clock";
        public const string GpuVrTemperatureSensorDisplayName = "GPU VR Temperature";
        public const string GpuFanSensorDisplayName = "GPU Fan";
        public const string GpuFanRpmSensorDisplayName = "GPU Fan RPM";
        public const string GpuRenderUtilizationSensorDisplayName = "GPU 3D/Compute Utilization";
        public const string GpuMediaUtilizationSensorDisplayName = "GPU Media Utilization";
        public const string GpuMemoryPowerSensorDisplayName = "GPU Memory Power";
        public const string GpuMemoryVoltageSensorDisplayName = "GPU Memory Voltage";
        public const string GpuMemoryClockSensorDisplayName = "GPU Memory Clock";
        public const string GpuMemoryEffectiveClockSensorDisplayName = "GPU Memory Effective Clock";
        public const string GpuMemoryEffectiveBandwidthSensorDisplayName = "GPU Memory Effective Bandwidth";
        public const string GpuMemoryTemperatureSensorDisplayName = "GPU Memory Temperature";
        public const string GpuMemoryUtilizationSensorDisplayName = "GPU Memory Utilization";
        public const string GpuMemoryTotalSensorDisplayName = "GPU Memory Total";
        public const string GpuMemoryMaxBandwidthSensorDisplayName = "GPU Memory Max Bandwidth";
        public const string GpuMemoryWriteBandwidthSensorDisplayName = "GPU Memory Write Bandwidth";
        public const string GpuMemoryReadBandwidthSensorDisplayName = "GPU Memory Read Bandwidth";
        public const string GpuOvervoltageSensorDisplayName = "GPU Overvoltage";
        public const string GpuTemperaturePercentSensorDisplayName = "GPU Temperature Percent";
        public const string GpuPowerPercentSensorDisplayName = "GPU Power Percent";

        public const string FpsUnit = "FPS";
        public const string FrameTimeUnit = "ms";
        public const string RefreshRateUnit = "Hz";
        public const string PercentUnit = "%";
        public const string PowerUnit = "W";
        public const string TemperatureUnit = "°C";
        public const string ClockUnit = "MHz";
        public const string MemoryUnit = "MB";
        public const string VoltageUnit = "V";
        public const string BandwidthUnit = "Gbps";
        public const string RpmUnit = "RPM";
        public const string CountUnit = "count";

        public const string DefaultWindowTitle = "Nothing to capture";
        public const string DefaultResolution = "0 x 0";
        public const string DefaultGpuName = "Unknown GPU";
        public const string NoCapture = "-";
    }
}