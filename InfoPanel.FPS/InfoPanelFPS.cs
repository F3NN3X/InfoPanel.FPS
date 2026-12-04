using InfoPanel.FPS.Configuration;
using InfoPanel.FPS.Constants;
using InfoPanel.FPS.Interfaces;
using InfoPanel.FPS.Models;
using InfoPanel.FPS.Services;
using InfoPanel.Plugins;

/*
 * Plugin: InfoPanel.FPS
 * Version: 2.0.2-preview.1
 * Author: F3NN3X
 * Description: Standalone InfoPanel FPS plugin. It uses a native PresentData provider built from Intel PresentMon 2.6.0 in-process, with a managed ETW fallback. No PresentMon service or external process is required.
 * Changelog (Recent):
 *   - v2.0.1 (in development): Adds the per-frame frametime-history table.
 *   - v1.5.0 (December 3, 2026): Replaced the PresentMonFps wrapper with a standalone capture stack. The native provider (PresentData/CommonUtilities) supplies every frame metric PresentMon 2.6.0 exposes (CPU/GPU busy/wait/time, video busy, latency fields, present mode, dropped frames, PSO compiles and frame type); the managed ETW core supplies FPS/frame time/lows as a fallback. The ETW session is created at startup and providers are toggled only while tracking, mirroring PresentMon 2.5+'s anti-cheat lifecycle. Optional per-frame CSV logging mirrors the native metrics. Frame type is reported only when PresentMon supplies it.
 *   - v1.1.0 (September 19, 2025): Architectural refactoring and reliability improvements.
 *     - Major refactoring using C# best practices with service-based architecture.
 *     - Split monolithic code into dedicated services: PerformanceMonitoringService, WindowDetectionService, SystemInformationService, SensorManagementService.
 *     - Introduced dependency injection pattern with service interfaces for better testability and maintainability.
 *     - Added comprehensive data models and constants for better code organization.
 *     - Fixed self-detection issue: plugin now excludes InfoPanel's own process and system overlays.
 *     - Implemented primary display filtering: only monitors fullscreen apps on the main display.
 *     - Enhanced cleanup detection: dual-detection system ensures reliable app closure detection.
 *     - Improved state management: simplified monitoring flags prevent rapid switching issues.
 *     - Added robust error handling and comprehensive logging throughout the application.
 *   - v1.0.17 (July 12, 2025): Improved resolution display format.
 *     - Changed resolution format to include spaces (e.g., "3840 x 2160" instead of "3840x2160") for better readability.
 *     - Updated all instances of resolution display for consistency.
 *   - v1.0.16 (June 3, 2025): Added GPU Name sensor.
 *     - New PluginText sensor displays the name of the system's graphics card in the UI.
 *     - Added System.Management reference for WMI queries to detect GPU information.
 *     - Ensured all dependencies are in root folder without subdirectories.
 * Note: Full history in CHANGELOG.md. A benign log error ("Array is variable sized and does not follow prefix convention") may appear but does not impact functionality.
 */

namespace InfoPanel.FPS
{
    /// <summary>
    /// Main plugin class that coordinates between services to monitor fullscreen application performance.
    /// Uses dependency injection pattern with dedicated services for better separation of concerns.
    /// </summary>
    public class FpsPlugin : BasePlugin, IDisposable, IPluginConfigurable, IPluginActionStates
    {
        /// <summary>
        /// How long a newly tracked app may run without producing a single PresentMon frame
        /// before a different fullscreen app is allowed to take over. This covers launch stubs
        /// and launchers that grab the foreground but never present (for example an editor
        /// window briefly detected as fullscreen before the game starts).
        /// </summary>
        private static readonly TimeSpan NoFramesSwitchGrace = TimeSpan.FromSeconds(3);

        private readonly IPerformanceMonitoringService _performanceService;
        private readonly IWindowDetectionService _windowDetectionService;
        private readonly ISystemInformationService _systemInfoService;
        private readonly ISensorManagementService _sensorService;
        private readonly PluginConfigurationService _configurationService;

        private readonly MonitoringState _currentState = new();
        private readonly SemaphoreSlim _transitionGate = new(1, 1);
        private CancellationTokenSource? _cancellationTokenSource;
        private DateTime _monitoringStartedUtc = DateTime.UtcNow;
        private bool _disposed;

        /// <summary>
        /// Initializes the plugin with its metadata and creates service instances.
        /// </summary>
        public FpsPlugin()
            : base(
                "fps-plugin",
                "InfoPanel.FPS",
                "Standalone FPS plugin using native PresentData and in-process ETW capture"
            )
        {
            Log.Info($"InfoPanel.FPS {typeof(FpsPlugin).Assembly.GetName().Version?.ToString(3) ?? "unknown"} loading");

            // Load the user options next to the plugin DLL.
            _configurationService = new PluginConfigurationService(GetConfigPath());
            PluginDebugLog.Enabled = _configurationService.Current.DebugLog;
            PluginDebugLog.Write($"Plugin loaded; config={_configurationService.FilePath}");

            // Initialize services - in a real DI scenario, these would be injected
            _performanceService = new HybridPerformanceMonitoringService(_configurationService);
            _windowDetectionService = new WindowDetectionService(_configurationService);
            _systemInfoService = new SystemInformationService();
            _sensorService = new SensorManagementService(_configurationService);

            // Subscribe to service events
            _performanceService.MetricsUpdated += OnPerformanceMetricsUpdated;
            _windowDetectionService.WindowChanged += OnWindowChanged;
            _systemInfoService.InformationRefreshed += OnSystemInformationRefreshed;

            Log.Debug("FpsPlugin initialized with all services");
        }

        /// <summary>
        /// Updates occur every 1 second for stable UI refreshes.
        /// </summary>
        public override TimeSpan UpdateInterval => TimeSpan.FromSeconds(MonitoringConstants.UiUpdateIntervalSeconds);

        /// <summary>
        /// The options InfoPanel 2.0 lists on the plugin's settings page.
        /// </summary>
        public IReadOnlyList<PluginConfigProperty> ConfigProperties => _configurationService.GetConfigProperties();

        /// <summary>
        /// Applies one settings-UI change. The ini is updated too, so the next start reads the
        /// same values (two options only take effect after a restart).
        /// </summary>
        public void ApplyConfig(string key, object? value)
        {
            try
            {
                _configurationService.Apply(key, value);
                PluginDebugLog.Enabled = _configurationService.Current.DebugLog;
                _performanceService.RefreshConfiguration();
            }
            catch (Exception ex)
            {
                Log.Warning($"Applying setting '{key}' failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Describes the actions InfoPanel 2.0 shows as buttons.
        /// </summary>
        public PluginActionState? Describe(string method) => method switch
        {
            nameof(ResetStatistics) when !_performanceService.IsMonitoring => new PluginActionState
            {
                Enabled = false,
                State = "Nothing is being captured",
            },
            nameof(ResetStatistics) => new PluginActionState
            {
                State = $"Tracking PID {_currentState.Window.ProcessId}",
            },
            nameof(ReloadConfiguration) => new PluginActionState
            {
                State = Path.GetFileName(_configurationService.FilePath),
            },
            _ => null,
        };

        /// <summary>Re-reads the ini and applies the options that can change while running.</summary>
        [PluginAction("Reload configuration")]
        public void ReloadConfiguration()
        {
            _configurationService.Reload();
            PluginDebugLog.Enabled = _configurationService.Current.DebugLog;
            _performanceService.RefreshConfiguration();
            Log.Info("Configuration reloaded from the settings action");
        }

        /// <summary>Clears the session average/min/max and the 1% low buffer without stopping capture.</summary>
        [PluginAction("Reset session statistics")]
        public void ResetStatistics()
        {
            _performanceService.ResetStatistics();
        }

        /// <summary>Opens the plugin folder in Explorer (logs and the ini live there).</summary>
        [PluginAction("Open plugin folder")]
        public void OpenPluginFolder()
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = Path.GetDirectoryName(_configurationService.FilePath) ?? AppContext.BaseDirectory,
                    UseShellExecute = true,
                });
            }
            catch (Exception ex)
            {
                Log.Warning($"Opening the plugin folder failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Initializes the plugin and starts monitoring services.
        /// </summary>
        public override void Initialize()
        {
            try
            {
                Log.Info("FpsPlugin initializing");

                _cancellationTokenSource = new CancellationTokenSource();

                // Start the bundled PresentMon service now, at login, so its ETW session already
                // exists before any game or anti-cheat starts.
                _performanceService.Initialize();

                // Initialize system information
                _currentState.System = _systemInfoService.GetSystemInformation();

                // Start window detection service
                _windowDetectionService.StartMonitoring();

                // Start continuous monitoring loop (like the original implementation)
                _ = Task.Run(async () => await StartContinuousMonitoringAsync(_cancellationTokenSource.Token).ConfigureAwait(false));

                // Perform initial window check
                _ = Task.Run(async () => await PerformInitialWindowCheckAsync().ConfigureAwait(false));

                Log.Info("FpsPlugin initialized");
            }
            catch (Exception ex)
            {
                Log.Warning($"Error during plugin initialization: {ex.Message}");
            }
        }

        /// <summary>
        /// Registers sensors with InfoPanel's UI container.
        /// </summary>
        public override void Load(List<IPluginContainer> containers)
        {
            try
            {
                Log.Debug("=== FpsPlugin Load() called ===");

                _sensorService.CreateAndRegisterSensors(containers);
                
                // Update sensors with initial system information
                _sensorService.UpdateSystemSensors(_currentState.System);
                
                Log.Debug("Sensors loaded and registered with InfoPanel");
            }
            catch (Exception ex)
            {
                Log.Warning($"Error loading sensors: {ex.Message}");
            }
        }

        /// <summary>
        /// Not implemented; UpdateAsync is used instead.
        /// </summary>
        public override void Update() => throw new NotImplementedException();

        /// <summary>
        /// Periodic update method that updates sensors with current state.
        /// Also performs cleanup detection like the original version.
        /// </summary>
        public override async Task UpdateAsync(CancellationToken cancellationToken)
        {
            try
            {
                // Pick up edits to InfoPanel.FPS.dll.ini without a restart.
                _configurationService.ReloadIfChanged();
                var configuration = _configurationService.Current;
                PluginDebugLog.Enabled = configuration.DebugLog;

                // Keep capturing the tracked process even when it is not in the foreground.
                // Only stop when it exits, is excluded, or another target app takes over.
                var currentWindow = _windowDetectionService.GetCurrentTargetWindow();
                uint foregroundPid = currentWindow?.ProcessId ?? 0;
                uint trackedPid = _currentState.Window.ProcessId;

                if (_performanceService.IsMonitoring)
                {
                    if (!IsProcessRunning(trackedPid))
                    {
                        Log.Debug($"UpdateAsync: Monitored process {trackedPid} no longer exists; stopping monitoring");
                        await StopMonitoringAsync().ConfigureAwait(false);
                    }
                    else if (IsTrackedProcessExcluded())
                    {
                        Log.Debug($"UpdateAsync: Monitored process {trackedPid} is excluded by configuration; stopping monitoring");
                        await StopMonitoringAsync().ConfigureAwait(false);
                    }
                    else if (!configuration.KeepCapturingInBackground && foregroundPid != trackedPid)
                    {
                        Log.Debug($"UpdateAsync: Monitored process {trackedPid} lost foreground focus and background capture is disabled");
                        await StopMonitoringAsync().ConfigureAwait(false);
                    }
                    else if (foregroundPid != 0 && foregroundPid != trackedPid
                             && _performanceService.TotalFramesReceived == 0
                             && DateTime.UtcNow - _monitoringStartedUtc >= NoFramesSwitchGrace)
                    {
                        await SwitchTrackingAsync(foregroundPid, currentWindow!, "UpdateAsync").ConfigureAwait(false);
                    }
                    else if (foregroundPid != 0 && foregroundPid != trackedPid)
                    {
                        if (configuration.KeepTrackedAppWhileRunning)
                        {
                            Log.Debug($"UpdateAsync: Foreground PID {foregroundPid} differs, but tracked process {trackedPid} is still running; keeping capture");
                        }
                        else
                        {
                            Log.Debug($"UpdateAsync: Target PID changed from {trackedPid} to {foregroundPid}; switching capture");
                            await StopMonitoringAsync().ConfigureAwait(false);
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(currentWindow?.WindowTitle)
                             && _currentState.Window.WindowTitle != currentWindow.WindowTitle)
                    {
                        _currentState.Window.WindowTitle = currentWindow.WindowTitle;
                    }
                }

                // Update sensors with current state
                _currentState.Status = _performanceService.Status;
                _sensorService.UpdateSensors(_currentState);

                _currentState.LastUpdate = DateTime.Now;

                // Log current state for debugging
                Log.Debug($"UpdateAsync - Monitoring: {_performanceService.IsMonitoring}, " +
                                $"Window PID: {trackedPid}, " +
                                $"Foreground PID: {foregroundPid}, " +
                                $"FPS: {_currentState.Performance.Fps:F1}, " +
                                $"Title: {_currentState.Window.WindowTitle}, " +
                                $"Resolution: {_currentState.System.Resolution}");
            }
            catch (Exception ex)
            {
                Log.Warning($"UpdateAsync failed: {ex.Message}");
            }

            await Task.CompletedTask;
        }

        /// <summary>
        /// Closes the plugin by disposing resources.
        /// </summary>
        public override void Close() => Dispose();

        /// <summary>
        /// Performs initial window check asynchronously without blocking Initialize.
        /// </summary>
        private async Task PerformInitialWindowCheckAsync()
        {
            try
            {
                await Task.Delay(500).ConfigureAwait(false); // Small delay for stabilization
                
                var currentWindow = _windowDetectionService.GetCurrentTargetWindow();
                if (currentWindow?.IsValid == true)
                {
                    _currentState.Window = currentWindow;
                    await StartMonitoringAsync(currentWindow.ProcessId).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                Log.Warning($"Initial window check failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Continuously monitors fullscreen apps and manages monitoring lifecycle.
        /// This replicates the original StartFPSMonitoringAsync logic.
        /// </summary>
        private async Task StartContinuousMonitoringAsync(CancellationToken cancellationToken)
        {
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    _configurationService.ReloadIfChanged();
                    var configuration = _configurationService.Current;
                    PluginDebugLog.Enabled = configuration.DebugLog;

                    var currentWindow = _windowDetectionService.GetCurrentTargetWindow();
                    var systemInfo = _systemInfoService.GetSystemInformation();
                    uint foregroundPid = currentWindow?.ProcessId ?? 0;
                    uint trackedPid = _currentState.Window.ProcessId;

                    Log.Debug($"Continuous monitoring check - Foreground PID: {foregroundPid}, " +
                                    $"Tracked PID: {trackedPid}, " +
                                    $"Title: {currentWindow?.WindowTitle ?? "None"}, " +
                                    $"IsMonitoring: {_performanceService.IsMonitoring}, " +
                                    $"CurrentWindowValid: {currentWindow?.IsValid}, " +
                                    $"IsFullscreen: {currentWindow?.IsFullscreen}");

                    if (foregroundPid != 0 && !_performanceService.IsMonitoring)
                    {
                        Log.Info($"Starting capture for PID {foregroundPid}");
                        _currentState.Window = currentWindow!;
                        _currentState.System = systemInfo;
                        _currentState.IsMonitoring = true;

                        // Reset performance metrics like the old version
                        _currentState.Performance = new PerformanceMetrics();
                        await StartMonitoringAsync(foregroundPid).ConfigureAwait(false);
                    }
                    else if (foregroundPid != 0 && foregroundPid != trackedPid && !configuration.KeepTrackedAppWhileRunning)
                    {
                        Log.Info($"Process changed {trackedPid} -> {foregroundPid}; switching capture");
                        await StopMonitoringAsync().ConfigureAwait(false);
                        _currentState.Window = currentWindow!;
                        _currentState.System = systemInfo;
                        _currentState.IsMonitoring = true;
                        _currentState.Performance = new PerformanceMetrics();
                        await StartMonitoringAsync(foregroundPid).ConfigureAwait(false);
                    }
                    else if (foregroundPid != 0 && foregroundPid != trackedPid
                             && _performanceService.TotalFramesReceived == 0
                             && DateTime.UtcNow - _monitoringStartedUtc >= NoFramesSwitchGrace)
                    {
                        await SwitchTrackingAsync(foregroundPid, currentWindow!, "Continuous monitoring").ConfigureAwait(false);
                    }
                    else if (_performanceService.IsMonitoring)
                    {
                        if (!IsProcessRunning(trackedPid))
                        {
                            Log.Debug($"Currently monitored process {trackedPid} no longer exists, stopping monitoring");
                            await StopMonitoringAsync().ConfigureAwait(false);
                            _currentState.System = systemInfo;
                        }
                        else if (IsTrackedProcessExcluded())
                        {
                            Log.Debug($"Currently monitored process {trackedPid} is excluded by configuration, stopping monitoring");
                            await StopMonitoringAsync().ConfigureAwait(false);
                            _currentState.System = systemInfo;
                        }
                        else if (!configuration.KeepCapturingInBackground && foregroundPid != trackedPid)
                        {
                            Log.Debug($"Currently monitored process {trackedPid} lost foreground focus and background capture is disabled, stopping monitoring");
                            await StopMonitoringAsync().ConfigureAwait(false);
                            _currentState.System = systemInfo;
                        }
                        else
                        {
                            // The game may be alt-tabbed. Keep capturing while its process is alive.
                            if (foregroundPid == trackedPid
                                && currentWindow != null
                                && !string.IsNullOrWhiteSpace(currentWindow.WindowTitle)
                                && _currentState.Window.WindowTitle != currentWindow.WindowTitle)
                            {
                                Log.Debug($"Same process, updating window title from '{_currentState.Window.WindowTitle}' to '{currentWindow.WindowTitle}'");
                                _currentState.Window.WindowTitle = currentWindow.WindowTitle;
                            }
                            else if (foregroundPid == 0)
                            {
                                Log.Debug($"Monitored process {trackedPid} is in the background; keeping capture active");
                            }
                            else if (foregroundPid != trackedPid)
                            {
                                Log.Debug($"Monitored process {trackedPid} is still running; keeping capture instead of foreground PID {foregroundPid}");
                            }

                            _currentState.System = systemInfo;
                        }
                    }
                    else
                    {
                        // No fullscreen app detected, update system info but keep sensors clear
                        _currentState.System = systemInfo;
                        if (trackedPid != 0)
                            _currentState.Window = new WindowInformation { WindowTitle = "-" }; // Match old version
                    }

                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                }
            }
            catch (TaskCanceledException) 
            {
                // Expected on cancellation
            }
            catch (Exception ex)
            {
                Log.Warning($"Continuous monitoring loop failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Returns true when the currently tracked process matches the user's exclusion list.
        /// </summary>
        private bool IsTrackedProcessExcluded()
        {
            string processName = _currentState.Window.ProcessName;
            if (string.IsNullOrWhiteSpace(processName) && _currentState.Window.ProcessId != 0)
                processName = TryGetProcessName(_currentState.Window.ProcessId) ?? string.Empty;

            return _configurationService.Current.IsProcessExcluded(processName);
        }

        private static string? TryGetProcessName(uint processId)
        {
            try
            {
                using var process = System.Diagnostics.Process.GetProcessById((int)processId);
                return process.ProcessName;
            }
            catch
            {
                return null;
            }
        }

        private static string GetConfigPath()
        {
            try
            {
                string? location = typeof(FpsPlugin).Assembly.Location;
                if (!string.IsNullOrEmpty(location))
                    return Path.Combine(Path.GetDirectoryName(location)!, "InfoPanel.FPS.dll.ini");
            }
            catch
            {
                // Fall through.
            }

            return Path.Combine(AppContext.BaseDirectory, "InfoPanel.FPS.dll.ini");
        }

        /// <summary>
        /// Returns true while the process still exists. Used to keep capture alive when the
        /// game window is no longer in the foreground.
        /// </summary>
        private static bool IsProcessRunning(uint processId)
        {
            if (processId == 0)
                return false;

            try
            {
                using var process = System.Diagnostics.Process.GetProcessById((int)processId);
                return !process.HasExited;
            }
            catch (ArgumentException)
            {
                // GetProcessById throws this when the PID no longer exists.
                return false;
            }
            catch (Exception ex)
            {
                // Protected/anti-cheat processes can deny the query even while they are
                // alive. Do not drop capture just because the check was denied.
                Log.Debug($"Could not query process {processId}; assuming it is still running: {ex.Message}");
                return true;
            }
        }

        /// <summary>
        /// Starts performance monitoring for the specified process.
        /// </summary>
        private async Task StartMonitoringAsync(uint processId)
        {
            try
            {
                if (_performanceService.IsMonitoring)
                {
                    Log.Debug($"Performance service already monitoring, stopping first");
                    _performanceService.StopMonitoring();
                }

                Log.Debug($"StartMonitoringAsync: Starting monitoring for process ID: {processId}");

                // Reset performance metrics like the old version
                _currentState.Performance = new PerformanceMetrics();

                // Start performance monitoring
                var cancellationToken = _cancellationTokenSource?.Token ?? CancellationToken.None;
                
                Log.Debug($"StartMonitoringAsync: Calling _performanceService.StartMonitoringAsync for PID: {processId}");
                await _performanceService.StartMonitoringAsync(processId, cancellationToken).ConfigureAwait(false);

                Log.Debug($"StartMonitoringAsync: Performance service IsMonitoring: {_performanceService.IsMonitoring}");
                _monitoringStartedUtc = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                Log.Warning($"Starting monitoring for PID {processId} failed: {ex.Message}");
                _currentState.IsMonitoring = false;
            }
        }

        /// <summary>
        /// Takes over tracking with the fullscreen app currently in the foreground when the
        /// tracked process has not produced any PresentMon frames.
        /// </summary>
        private async Task SwitchTrackingAsync(uint foregroundPid, WindowInformation currentWindow, string source)
        {
            // Both UpdateAsync and the continuous loop can observe the same switch; only one
            // of them should stop/start the capture.
            if (!await _transitionGate.WaitAsync(0).ConfigureAwait(false))
                return;

            try
            {
                uint previousPid = _currentState.Window.ProcessId;
                Log.Debug($"{source}: tracked PID {previousPid} has no frames; switching capture to foreground PID {foregroundPid}");
                PluginDebugLog.Write($"{source} switch: tracked pid={previousPid} produced no frames; switching to foreground pid={foregroundPid}");

                await StopMonitoringAsync().ConfigureAwait(false);

                _currentState.Window = currentWindow;
                _currentState.IsMonitoring = true;
                _currentState.Performance = new PerformanceMetrics();
                await StartMonitoringAsync(foregroundPid).ConfigureAwait(false);
            }
            finally
            {
                _transitionGate.Release();
            }
        }

        /// <summary>
        /// Stops performance monitoring and resets state.
        /// </summary>
        private async Task StopMonitoringAsync()
        {
            try
            {
                Log.Info("Stopping capture");

                _performanceService.StopMonitoring();
                _currentState.IsMonitoring = false;
                
                // Reset state like the old version - clear window info and performance
                _currentState.Window = new WindowInformation { WindowTitle = "-" }; // Match old version
                _currentState.Performance = new PerformanceMetrics(); // Reset to 0s

                // Update sensors immediately to show reset state
                _sensorService.UpdateSensors(_currentState);

                Log.Info("Capture stopped and sensors reset");
            }
            catch (Exception ex)
            {
                Log.Warning($"Stopping monitoring failed: {ex.Message}");
            }

            await Task.CompletedTask;
        }

        /// <summary>
        /// Handles performance metrics updates from the monitoring service.
        /// </summary>
        private void OnPerformanceMetricsUpdated(PerformanceMetrics metrics)
        {
            try
            {
                _currentState.Performance = metrics;

                // PresentMon introspection knows the actual adapter name; prefer it over WMI and
                // stop the background WMI lookup from reporting a different adapter later.
                if (!string.IsNullOrWhiteSpace(metrics.GpuName))
                    _systemInfoService.SetGpuNameOverride(metrics.GpuName);

                _sensorService.UpdatePerformanceSensors(metrics);
                
                Log.Debug($"Performance metrics updated - FPS: {metrics.Fps:F1}, " +
                                $"Displayed FPS: {metrics.DisplayedFps:F1}, " +
                                $"Frame Time: {metrics.FrameTime:F2}ms, " +
                                $"1% Low: {metrics.OnePercentLowFps:F1}, " +
                                $"Frame Gen: {metrics.FrameGeneration}");
            }
            catch (Exception ex)
            {
                Log.Warning($"Handling performance metrics failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Publishes a system information refresh (the background GPU lookup finishing).
        /// </summary>
        private void OnSystemInformationRefreshed(SystemInformation systemInformation)
        {
            try
            {
                _currentState.System = systemInformation;
                _sensorService.UpdateSystemSensors(systemInformation);
            }
            catch (Exception ex)
            {
                Log.Warning($"Handling system information refresh failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Handles window change events from the detection service.
        /// </summary>
        private void OnWindowChanged(WindowInformation windowInfo)
        {
            try
            {
                Log.Debug($"Window changed - PID: {windowInfo.ProcessId}, " +
                                $"Title: {windowInfo.WindowTitle}, " +
                                $"Fullscreen: {windowInfo.IsFullscreen}");

                // While a capture is active, do not let alt-tabbing to another window
                // replace the tracked game's title with the foreground app's title.
                if (_performanceService.IsMonitoring
                    && (!windowInfo.IsValid || windowInfo.ProcessId != _currentState.Window.ProcessId))
                {
                    Log.Debug($"Ignoring foreground window change to PID {windowInfo.ProcessId}; still capturing PID {_currentState.Window.ProcessId}");
                    return;
                }

                // Do not show a regular app as "currently capturing" when fullscreen-only is on.
                if (_configurationService.Current.OnlyFullscreen && !windowInfo.IsFullscreen)
                {
                    Log.Debug($"Ignoring non-fullscreen window change to PID {windowInfo.ProcessId}; OnlyFullscreen is enabled");
                    return;
                }

                // Update sensor immediately
                _sensorService.UpdateWindowSensor(windowInfo);

                // The actual monitoring logic will be handled in UpdateAsync
            }
            catch (Exception ex)
            {
                Log.Warning($"Handling window change failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Disposes resources, both managed and unmanaged.
        /// </summary>
        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    try
                    {
                        // Unsubscribe from events
                        _performanceService.MetricsUpdated -= OnPerformanceMetricsUpdated;
                        _windowDetectionService.WindowChanged -= OnWindowChanged;
                        _systemInfoService.InformationRefreshed -= OnSystemInformationRefreshed;

                        // Stop and dispose services
                        _performanceService?.Dispose();
                        _windowDetectionService?.Dispose();

                        // Reset sensors
                        _sensorService?.ResetSensors();

                        // Cancel any ongoing operations
                        _cancellationTokenSource?.Cancel();
                        _cancellationTokenSource?.Dispose();
                        _transitionGate.Dispose();

                        Log.Info("FpsPlugin disposed");
                    }
                    catch (Exception ex)
                    {
                        Log.Warning($"Plugin disposal failed: {ex.Message}");
                    }
                }

                _disposed = true;
            }
        }

        /// <summary>
        /// Public entry point for IDisposable.Dispose.
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Finalizer ensures cleanup if Dispose isn't called.
        /// </summary>
        ~FpsPlugin()
        {
            Dispose(false);
        }
    }
}
