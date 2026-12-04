using InfoPanel.FPS.Models;

namespace InfoPanel.FPS.Interfaces
{
    /// <summary>
    /// Service responsible for monitoring application performance using PresentMon.
    /// </summary>
    public interface IPerformanceMonitoringService : IDisposable
    {
        /// <summary>
        /// Event fired when new performance metrics are available.
        /// </summary>
        event Action<PerformanceMetrics>? MetricsUpdated;

        /// <summary>
        /// Indicates whether performance monitoring is currently active.
        /// </summary>
        bool IsMonitoring { get; }

        /// <summary>
        /// Total PresentMon frames observed since tracking started. Zero means the tracked
        /// process has produced no frames yet (launcher, splash screen, or blocked capture).
        /// </summary>
        long TotalFramesReceived { get; }

        /// <summary>
        /// Human-readable PresentMon host status (running, starting, unavailable: reason).
        /// </summary>
        string Status { get; }

        /// <summary>
        /// Starts the bundled PresentMon service and opens a client session.
        /// Called once during plugin initialization, before any game starts.
        /// </summary>
        void Initialize();

        /// <summary>
        /// Starts monitoring performance for the specified process.
        /// </summary>
        /// <param name="processId">The process ID to monitor.</param>
        /// <param name="cancellationToken">Cancellation token for the operation.</param>
        /// <returns>A task representing the monitoring operation.</returns>
        Task StartMonitoringAsync(uint processId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Stops performance monitoring and resets metrics.
        /// </summary>
        void StopMonitoring();

        /// <summary>
        /// Gets the current performance metrics.
        /// </summary>
        /// <returns>Current performance metrics or null if not monitoring.</returns>
        PerformanceMetrics? GetCurrentMetrics();

        /// <summary>
        /// Clears the session statistics (average/min/max FPS and the low percentile buffer)
        /// without stopping capture.
        /// </summary>
        void ResetStatistics();

        /// <summary>
        /// Re-applies options that can change while running (currently the CSV log settings).
        /// </summary>
        void RefreshConfiguration();
    }

    /// <summary>
    /// Service responsible for detecting fullscreen windows and monitoring window changes.
    /// </summary>
    public interface IWindowDetectionService : IDisposable
    {
        /// <summary>
        /// Event fired when a fullscreen window is detected or lost.
        /// </summary>
        event Action<WindowInformation>? WindowChanged;

        /// <summary>
        /// Starts monitoring for fullscreen window changes.
        /// </summary>
        void StartMonitoring();

        /// <summary>
        /// Stops monitoring for window changes.
        /// </summary>
        void StopMonitoring();

        /// <summary>
        /// Gets information about the current target window (fullscreen, or any foreground
        /// window when OnlyFullscreen is disabled).
        /// </summary>
        /// <returns>Window information or null if no eligible window is detected.</returns>
        WindowInformation? GetCurrentTargetWindow();
    }

    /// <summary>
    /// Service responsible for gathering system information.
    /// </summary>
    public interface ISystemInformationService
    {
        /// <summary>
        /// Gets the current system information including display settings and GPU name.
        /// </summary>
        /// <returns>Current system information.</returns>
        SystemInformation GetSystemInformation();

        /// <summary>
        /// Gets the primary monitor's resolution and refresh rate.
        /// </summary>
        /// <returns>A tuple containing resolution string and refresh rate.</returns>
        (string resolution, uint refreshRate) GetPrimaryMonitorSettings();

        /// <summary>
        /// Gets the name of the system's graphics card.
        /// </summary>
        /// <returns>GPU name or default value if not found.</returns>
        string GetGpuName();

        /// <summary>
        /// Uses the adapter name PresentMon reports for the captured process, instead of WMI.
        /// </summary>
        void SetGpuNameOverride(string? gpuName);

        /// <summary>
        /// Raised when the background GPU lookup discovers the adapter name.
        /// </summary>
        event Action<SystemInformation>? InformationRefreshed;
    }

    /// <summary>
    /// Service responsible for managing InfoPanel sensors and their updates.
    /// </summary>
    public interface ISensorManagementService
    {
        /// <summary>
        /// Creates and registers all sensors with the provided container.
        /// </summary>
        /// <param name="containers">List of plugin containers to add sensors to.</param>
        void CreateAndRegisterSensors(List<InfoPanel.Plugins.IPluginContainer> containers);

        /// <summary>
        /// Updates all sensors with the current monitoring state.
        /// </summary>
        /// <param name="state">Current monitoring state containing all metrics.</param>
        void UpdateSensors(MonitoringState state);

        /// <summary>
        /// Resets all sensors to their default values.
        /// </summary>
        void ResetSensors();

        /// <summary>
        /// Updates only the performance sensors with new metrics.
        /// </summary>
        /// <param name="metrics">Performance metrics to apply.</param>
        void UpdatePerformanceSensors(PerformanceMetrics metrics);

        /// <summary>
        /// Updates only the window information sensor.
        /// </summary>
        /// <param name="windowInfo">Window information to apply.</param>
        void UpdateWindowSensor(WindowInformation windowInfo);

        /// <summary>
        /// Updates only the system information sensors.
        /// </summary>
        /// <param name="systemInfo">System information to apply.</param>
        void UpdateSystemSensors(SystemInformation systemInfo);
    }
}