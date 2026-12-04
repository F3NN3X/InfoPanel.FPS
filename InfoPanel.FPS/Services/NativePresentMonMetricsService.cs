using System.Reflection;
using InfoPanel.FPS.Configuration;
using InfoPanel.FPS.Interfaces;
using InfoPanel.FPS.Models;
using InfoPanel.FPS.Native;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Primary performance service. Uses the native infopanel-presentmon.dll, which embeds
    /// Intel PresentMon's PresentData analysis (GPU busy/wait/time, display/GPU latency,
    /// present mode, frame type) while keeping the ETW session inside this process.
    /// </summary>
    public sealed class NativePresentMonMetricsService : IPerformanceMonitoringService
    {
        private const string SessionName = "InfoPanelFPS-PresentMonData";
        private const int PollIntervalMs = 100;
        private const int PublishIntervalMs = 1000;
        private const int PollBufferSize = 1024;

        private readonly object _gate = new();
        private readonly NativeFrameAggregator _aggregator = new();
        private readonly FrameCsvLogger _csvLogger = new();
        private readonly PluginConfigurationService? _configuration;
        private readonly string _pluginDirectory;
        private readonly string _dllPath;

        private PresentMonDataNative? _native;
        private NvmlTelemetryReader? _nvml;
        private bool _nvmlUnavailableLogged;
        private CancellationTokenSource? _pollCts;
        private Task? _pollTask;
        private uint _currentPid;
        private string _status = "Not started";
        private bool _initialized;
        private PerformanceMetrics? _latest;
        private IpmTelemetry _telemetry;

        private readonly IpmFrameMetrics[] _pollBuffer = new IpmFrameMetrics[PollBufferSize];

        private double _sessionFpsSum;
        private long _sessionFpsCount;
        private float _sessionFpsMin;
        private float _sessionFpsMax;
        private long _totalFramesReceived;

        public event Action<PerformanceMetrics>? MetricsUpdated;

        /// <summary>
        /// Enables the optional Intel-PresentMon frame-type provider. Disabled by default
        /// because some anti-cheat titles block that provider.
        /// </summary>
        public bool EnableFrameTypeProvider { get; set; }

        /// <summary>
        /// Enables the optional input, GPU video and D3D12 shader-compile providers.
        /// Must be set before Initialize; changing it requires a plugin restart.
        /// </summary>
        public bool AdvancedMode { get; set; }

        public bool IsMonitoring { get; private set; }
        public bool IsAvailable => _native != null && _initialized;

        public long TotalFramesReceived
        {
            get
            {
                lock (_gate)
                {
                    return _totalFramesReceived;
                }
            }
        }

        public string Status
        {
            get
            {
                lock (_gate)
                {
                    return _status;
                }
            }
        }

        public NativePresentMonMetricsService(PluginConfigurationService? configuration = null)
        {
            _configuration = configuration;
            _pluginDirectory = GetPluginDirectory();
            _dllPath = Path.Combine(_pluginDirectory, "lib", "infopanel-presentmon.dll");
        }

        public void Initialize()
        {
            if (_initialized)
                return;

            try
            {
                _native = new PresentMonDataNative(_dllPath);
                _native.SetFrameTypeEnabled(EnableFrameTypeProvider);
                _native.SetAdvancedMode(AdvancedMode);
                Log.Info($"NativePresentMonMetricsService: frame-type provider {(EnableFrameTypeProvider ? "enabled" : "disabled")}, advanced mode {(AdvancedMode ? "enabled" : "disabled")}");
                PluginDebugLog.Write($"Native init: dll={_dllPath}, frameType={EnableFrameTypeProvider}, advanced={AdvancedMode}");
                var rc = _native.Initialize(SessionName);
                PluginDebugLog.Write($"Native init result: rc={rc}, error='{_native.LastError()}', status={_status}");
                if (rc != 0)
                {
                    _status = $"PresentMon data init failed ({rc}): {_native.LastError()}";
                    _native.Dispose();
                    _native = null;
                    Log.Warning($"NativePresentMonMetricsService: {_status}");
                    return;
                }

                _initialized = true;
                _status = "Running (PresentData)";
                Log.Info($"NativePresentMonMetricsService: {_status}");
            }
            catch (Exception ex)
            {
                _status = $"PresentMon data unavailable: {ex.Message}";
                _native = null;
                Log.Warning($"NativePresentMonMetricsService: {_status}");
            }
        }

        public async Task StartMonitoringAsync(uint processId, CancellationToken cancellationToken = default)
        {
            if (!IsAvailable)
            {
                Log.Warning($"NativePresentMonMetricsService: cannot monitor PID {processId}: {_status}");
                return;
            }

            if (IsMonitoring && _currentPid == processId)
                return;

            StopMonitoring();

            var native = _native;
            if (native == null || !_initialized)
            {
                PluginDebugLog.Write($"Native start skipped: pid={processId}, native={native != null}, initialized={_initialized}");
                return;
            }

            PluginDebugLog.Write($"Native start: pid={processId}");
            var rc = native.StartTracking(processId);
            PluginDebugLog.Write($"Native start result: pid={processId}, rc={rc}, error='{native.LastError()}'");
            if (rc != 0)
            {
                lock (_gate)
                {
                    _status = $"PresentMon start tracking failed ({rc}): {native.LastError()}";
                }
                Log.Warning($"NativePresentMonMetricsService: {_status}");
                return;
            }

            lock (_gate)
            {
                _currentPid = processId;
                _aggregator.Reset();
                ResetSessionStats();
                IsMonitoring = true;
                _pollCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _pollTask = Task.Run(() => PollLoopAsync(_pollCts.Token));
                _status = "Capturing (PresentData)";
            }

            Log.Info($"NativePresentMonMetricsService: monitoring PID {processId}");
            PluginDebugLog.Write($"Native monitoring: pid={processId}, providers={native.ProviderMode()}, status={_status}");
            ConfigureCsvLog();
            await Task.CompletedTask;
        }

        public void StopMonitoring()
        {
            CancellationTokenSource? cts;
            Task? task;

            lock (_gate)
            {
                IsMonitoring = false;
                cts = _pollCts;
                _pollCts = null;
                task = _pollTask;
                _pollTask = null;
            }

            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }

            if (task != null)
            {
                try { task.Wait(2000); }
                catch (Exception ex) { Log.Warning($"NativePresentMonMetricsService: poll stop: {ex.Message}"); }
            }

            cts?.Dispose();

            lock (_gate)
            {
                if (_currentPid != 0 && _native != null)
                {
                    _native.StopTracking(_currentPid);
                    _currentPid = 0;
                }

                _aggregator.Reset();
                ResetSessionStats();
                _latest = null;
                if (_initialized)
                    _status = "Running (PresentData)";
            }

            PluginDebugLog.Write("Native stopped");
            _csvLogger.Flush();
        }

        public PerformanceMetrics? GetCurrentMetrics()
        {
            lock (_gate)
            {
                return IsMonitoring ? _latest : null;
            }
        }

        public void ResetStatistics()
        {
            lock (_gate)
            {
                // Keep _totalFramesReceived: it gates the no-frames handover, not the statistics.
                _sessionFpsSum = 0;
                _sessionFpsCount = 0;
                _sessionFpsMin = 0;
                _sessionFpsMax = 0;
                _aggregator.Reset();
            }

            Log.Info("Session statistics reset");
        }

        public void RefreshConfiguration()
        {
            ConfigureCsvLog();
        }

        private async Task PollLoopAsync(CancellationToken cancellationToken)
        {
            long lastPublish = Environment.TickCount64;
            long lastPollLog = Environment.TickCount64;
            uint framesSinceLog = 0;

            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var native = _native;
                    if (native == null)
                        break;

                    var count = 0u;
                    long now = Environment.TickCount64;
                    bool secondBoundary = now - lastPublish >= PublishIntervalMs;

                    if (secondBoundary)
                    {
                        native.PollTelemetry(out _telemetry);

                        if (_nvml == null)
                        {
                            _nvml = NvmlTelemetryReader.TryCreate();
                            if (_nvml != null)
                            {
                                PluginDebugLog.Write("NVML supplement: available");
                                Log.Info("NativePresentMonMetricsService: NVML telemetry supplement active");
                            }
                            else if (!_nvmlUnavailableLogged)
                            {
                                _nvmlUnavailableLogged = true;
                                PluginDebugLog.Write("NVML supplement: unavailable");
                            }
                        }

                        _nvml?.Poll(ref _telemetry);
                        ConfigureCsvLog();
                    }

                    var rc = native.Poll(_pollBuffer, (uint)_pollBuffer.Length, out count);
                    if (rc == 0 && count > 0)
                    {
                        framesSinceLog += count;
                        lock (_gate)
                        {
                            _totalFramesReceived += count;
                        }
                        for (int i = 0; i < count; i++)
                        {
                            _aggregator.Add(_pollBuffer[i]);
                            _csvLogger.Write(_pollBuffer[i], _telemetry);
                        }
                    }

                    if (now - lastPollLog >= 5000)
                    {
                        PluginDebugLog.Write(
                            $"Poll: pid={_currentPid}, frames={framesSinceLog}, fps={_latest?.Fps ?? 0:F1}, " +
                            $"displayed={_latest?.DisplayedFps ?? 0:F1}, status={_status}");
                        framesSinceLog = 0;
                        lastPollLog = now;
                    }

                    if (secondBoundary)
                    {
                        Publish();
                        lastPublish = now;
                    }

                    await Task.Delay(PollIntervalMs, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Log.Warning($"NativePresentMonMetricsService: poll error: {ex.Message}");
                    await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        private void Publish()
        {
            var snapshot = _aggregator.GetSnapshot();
            if (snapshot.FrameTimeCount == 0)
                return;

            if (snapshot.Fps > 0)
            {
                _sessionFpsSum += snapshot.Fps;
                _sessionFpsCount++;
                if (_sessionFpsMin <= 0 || snapshot.Fps < _sessionFpsMin)
                    _sessionFpsMin = (float)snapshot.Fps;
                if (snapshot.Fps > _sessionFpsMax)
                    _sessionFpsMax = (float)snapshot.Fps;
            }

            var metrics = new PerformanceMetrics
            {
                Fps = (float)snapshot.Fps,
                ApplicationFps = (float)snapshot.ApplicationFps,
                FrameTime = (float)snapshot.FrameTimeMs,
                DisplayedFrameTimeMs = (float)snapshot.DisplayedFrameTimeMs,
                OnePercentLowFps = (float)snapshot.OnePercentLowFps,
                ZeroPointOnePercentLowFps = (float)snapshot.ZeroPointOnePercentLowFps,
                PresentedFps = (float)snapshot.Fps,
                DisplayedFps = (float)snapshot.DisplayedFps,
                AverageFps = _sessionFpsCount > 0 ? (float)(_sessionFpsSum / _sessionFpsCount) : 0,
                MinFps = _sessionFpsMin,
                MaxFps = _sessionFpsMax,
                GpuBusyMs = (float)snapshot.GpuBusyMs,
                GpuWaitMs = (float)snapshot.GpuWaitMs,
                GpuTimeMs = (float)snapshot.GpuTimeMs,
                GpuDurationMs = (float)snapshot.GpuDurationMs,
                CpuBusyMs = (float)snapshot.CpuBusyMs,
                CpuWaitMs = (float)snapshot.CpuWaitMs,
                CpuTimeMs = (float)snapshot.CpuTimeMs,
                VideoBusyMs = (float)snapshot.VideoBusyMs,
                VideoDurationMs = (float)snapshot.VideoDurationMs,
                DisplayLatencyMs = (float)snapshot.DisplayLatencyMs,
                GpuLatencyMs = (float)snapshot.GpuLatencyMs,
                PresentToDisplayLatencyMs = (float)snapshot.PresentToDisplayLatencyMs,
                DisplayedTimeMs = (float)snapshot.DisplayedTimeMs,
                RenderLatencyMs = (float)snapshot.RenderLatencyMs,
                RenderStartLatencyMs = (float)snapshot.RenderStartLatencyMs,
                ReadyToDisplayLatencyMs = (float)snapshot.ReadyToDisplayLatencyMs,
                PresentApiMs = (float)snapshot.PresentApiMs,
                PcLatencyMs = (float)snapshot.PcLatencyMs,
                ClickToPhotonLatencyMs = (float)snapshot.ClickToPhotonLatencyMs,
                AllInputPhotonLatencyMs = (float)snapshot.AllInputPhotonLatencyMs,
                InstrumentedInputTimeMs = (float)snapshot.InstrumentedInputTimeMs,
                InstrumentedLatencyMs = (float)snapshot.InstrumentedLatencyMs,
                InstrumentedRenderLatencyMs = (float)snapshot.InstrumentedRenderLatencyMs,
                InstrumentedSleepMs = (float)snapshot.InstrumentedSleepMs,
                InstrumentedGpuLatencyMs = (float)snapshot.InstrumentedGpuLatencyMs,
                BetweenSimulationStartMs = (float)snapshot.BetweenSimulationStartMs,
                AnimationErrorMs = (float)snapshot.AnimationErrorMs,
                AnimationTimeMs = (float)snapshot.AnimationTimeMs,
                FlipDelayMs = (float)snapshot.FlipDelayMs,
                SinceInputMs = (float)snapshot.SinceInputMs,
                PsoCompileCount = (int)snapshot.PsoCompileCount,
                PsoCompileTimeMs = (float)snapshot.PsoCompileTimeMs,
                PsoCompileBusyPercent = (float)snapshot.PsoCompileBusyPercent,
                DroppedFramesPercent = (float)snapshot.DroppedFramesPercent,
                PresentFlags = $"0x{snapshot.PresentFlags:X8}",
                GpuTelemetryAvailable = _telemetry.gpu_available != 0,
                GpuPowerWatts = (float)_telemetry.gpu_power_w,
                GpuTemperatureCelsius = (float)_telemetry.gpu_temperature_c,
                GpuClockMhz = (float)_telemetry.gpu_clock_mhz,
                GpuMemoryUsedMb = (float)_telemetry.gpu_memory_used_mb,
                GpuMemoryTotalMb = (float)_telemetry.gpu_memory_size_mb,
                GpuUtilizationPercent = (float)_telemetry.gpu_utilization_percent,
                GpuCardPowerWatts = (float)_telemetry.gpu_card_power_w,
                GpuPowerLimitWatts = (float)_telemetry.gpu_power_limit_w,
                GpuVoltageVolts = (float)_telemetry.gpu_voltage_v,
                GpuEffectiveClockMhz = (float)_telemetry.gpu_effective_clock_mhz,
                GpuVrTemperatureCelsius = (float)_telemetry.gpu_vr_temperature_c,
                GpuFanPercent = (float)_telemetry.gpu_fan_percent,
                GpuFanRpm = (float)_telemetry.gpu_fan_rpm,
                GpuRenderComputeUtilizationPercent = (float)_telemetry.gpu_render_compute_utilization_percent,
                GpuMediaUtilizationPercent = (float)_telemetry.gpu_media_utilization_percent,
                GpuMemoryPowerWatts = (float)_telemetry.gpu_memory_power_w,
                GpuMemoryVoltageVolts = (float)_telemetry.gpu_memory_voltage_v,
                GpuMemoryClockMhz = (float)_telemetry.gpu_memory_clock_mhz,
                GpuMemoryEffectiveClockMhz = (float)_telemetry.gpu_memory_effective_clock_mhz,
                GpuMemoryEffectiveBandwidthGbps = (float)_telemetry.gpu_memory_effective_bandwidth_gbps,
                GpuMemoryTemperatureCelsius = (float)_telemetry.gpu_memory_temperature_c,
                GpuMemoryUtilizationPercent = (float)_telemetry.gpu_memory_utilization_percent,
                GpuMemoryMaxBandwidthGbps = (float)(_telemetry.gpu_memory_max_bandwidth_bps / 1e9),
                GpuMemoryWriteBandwidthGbps = (float)(_telemetry.gpu_memory_write_bandwidth_bps / 1e9),
                GpuMemoryReadBandwidthGbps = (float)(_telemetry.gpu_memory_read_bandwidth_bps / 1e9),
                GpuOvervoltagePercent = (float)_telemetry.gpu_overvoltage_percent,
                GpuTemperaturePercent = (float)_telemetry.gpu_temperature_percent,
                GpuPowerPercent = (float)_telemetry.gpu_power_percent,
                GpuLimit = BuildGpuLimit(_telemetry),
                SyncInterval = snapshot.SyncInterval.ToString(),
                AllowsTearing = snapshot.AllowsTearing ? "Yes" : "No",
                PresentMode = TranslatePresentMode(snapshot.PresentMode),
                DisplayMode = DeriveDisplayMode(snapshot.PresentMode),
                FrameGeneration = TranslateFrameGeneration(snapshot),
                GraphicsApi = TranslateRuntime(snapshot.Runtime),
                Status = _status,
                FrameTimeCount = snapshot.FrameTimeCount,
                RecentFrameTimes = snapshot.RecentFrameTimes?
                    .Select(value => (float)value)
                    .ToArray(),
            };

            lock (_gate)
            {
                _latest = metrics;
            }

            try
            {
                MetricsUpdated?.Invoke(metrics);
            }
            catch (Exception ex)
            {
                Log.Warning($"NativePresentMonMetricsService: metrics handler failed: {ex.Message}");
            }
        }

        private void ConfigureCsvLog()
        {
            var configuration = _configuration?.Current;
            _csvLogger.Configure(
                configuration?.EnableCsvLog ?? false,
                configuration?.CsvLogPath,
                _pluginDirectory);
        }

        private static string BuildGpuLimit(in IpmTelemetry telemetry)
        {
            if (telemetry.gpu_available == 0)
                return "-";

            var limits = new List<string>(5);
            if (telemetry.gpu_power_limited != 0) limits.Add("Power");
            if (telemetry.gpu_temperature_limited != 0) limits.Add("Temperature");
            if (telemetry.gpu_current_limited != 0) limits.Add("Current");
            if (telemetry.gpu_voltage_limited != 0) limits.Add("Voltage");
            if (telemetry.gpu_utilization_limited != 0) limits.Add("Utilization");
            if (telemetry.gpu_memory_power_limited != 0) limits.Add("Mem Power");
            if (telemetry.gpu_memory_temperature_limited != 0) limits.Add("Mem Temperature");
            if (telemetry.gpu_memory_current_limited != 0) limits.Add("Mem Current");
            if (telemetry.gpu_memory_voltage_limited != 0) limits.Add("Mem Voltage");
            if (telemetry.gpu_memory_utilization_limited != 0) limits.Add("Mem Utilization");

            return limits.Count == 0 ? "None" : string.Join(", ", limits);
        }

        private void ResetSessionStats()
        {
            _sessionFpsSum = 0;
            _sessionFpsCount = 0;
            _sessionFpsMin = 0;
            _sessionFpsMax = 0;
            _totalFramesReceived = 0;
        }

        private static string TranslatePresentMode(int mode) => mode switch
        {
            1 => "Hardware: Legacy Flip",
            2 => "Hardware: Legacy Copy to Front Buffer",
            3 => "Hardware: Independent Flip",
            4 => "Composed: Flip",
            5 => "Composed: Copy with GPU GDI",
            6 => "Composed: Copy with CPU GDI",
            8 => "Hardware Composed: Independent Flip",
            _ => "Unknown",
        };

        private static string DeriveDisplayMode(int mode) => mode switch
        {
            1 or 3 or 8 => "Fullscreen",
            4 or 5 or 6 => "Borderless",
            _ => "-",
        };

        private static string TranslateRuntime(int runtime) => runtime switch
        {
            1 => "DirectX (DXGI)",
            2 => "Direct3D 9",
            0 => "Other",
            _ => "-",
        };

        private static string TranslateFrameGeneration(NativeFrameAggregator.Snapshot snapshot) => snapshot.FrameType switch
        {
            0 => "Not available",
            1 => "Unspecified",
            2 => "Application",
            3 => "Repeated",
            50 => "Intel XeFG",
            100 => "AMD AFMF",
            101 => "AMD FSR FG",
            150 => "NVIDIA DLSS",
            _ => $"Unknown ({snapshot.FrameType})",
        };

        private static string GetPluginDirectory()
        {
            try
            {
                var location = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(location))
                    return Path.GetDirectoryName(location)!;
            }
            catch
            {
                // Fall through.
            }

            return AppContext.BaseDirectory;
        }

        public void Dispose()
        {
            StopMonitoring();

            if (_native != null)
            {
                try { _native.Shutdown(); }
                catch (Exception ex) { Log.Warning($"NativePresentMonMetricsService: shutdown: {ex.Message}"); }

                _native.Dispose();
                _native = null;
            }

            _initialized = false;
            _nvml?.Dispose();
            _nvml = null;
            _csvLogger.Dispose();
        }
    }
}
