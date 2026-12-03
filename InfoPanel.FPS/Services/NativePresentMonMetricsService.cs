using System.Reflection;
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
        private readonly string _dllPath;

        private PresentMonDataNative? _native;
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

        public NativePresentMonMetricsService()
        {
            var pluginDirectory = GetPluginDirectory();
            _dllPath = Path.Combine(pluginDirectory, "lib", "infopanel-presentmon.dll");
        }

        public void Initialize()
        {
            if (_initialized)
                return;

            try
            {
                _native = new PresentMonDataNative(_dllPath);
                _native.SetFrameTypeEnabled(EnableFrameTypeProvider);
                Console.WriteLine($"NativePresentMonMetricsService: frame-type provider {(EnableFrameTypeProvider ? "enabled" : "disabled")}");
                PluginDebugLog.Write($"Native init: dll={_dllPath}, frameType={EnableFrameTypeProvider}");
                var rc = _native.Initialize(SessionName);
                PluginDebugLog.Write($"Native init result: rc={rc}, error='{_native.LastError()}', status={_status}");
                if (rc != 0)
                {
                    _status = $"PresentMon data init failed ({rc}): {_native.LastError()}";
                    _native.Dispose();
                    _native = null;
                    Console.WriteLine($"NativePresentMonMetricsService: {_status}");
                    return;
                }

                _initialized = true;
                _status = "Running (PresentData)";
                Console.WriteLine($"NativePresentMonMetricsService: {_status}");
            }
            catch (Exception ex)
            {
                _status = $"PresentMon data unavailable: {ex.Message}";
                _native = null;
                Console.WriteLine($"NativePresentMonMetricsService: {_status}");
            }
        }

        public async Task StartMonitoringAsync(uint processId, CancellationToken cancellationToken = default)
        {
            if (!IsAvailable)
            {
                Console.WriteLine($"NativePresentMonMetricsService: cannot monitor PID {processId}: {_status}");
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
                Console.WriteLine($"NativePresentMonMetricsService: {_status}");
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

            Console.WriteLine($"NativePresentMonMetricsService: monitoring PID {processId}");
            PluginDebugLog.Write($"Native monitoring: pid={processId}, status={_status}");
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
                catch (Exception ex) { Console.WriteLine($"NativePresentMonMetricsService: poll stop: {ex.Message}"); }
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
        }

        public PerformanceMetrics? GetCurrentMetrics()
        {
            lock (_gate)
            {
                return IsMonitoring ? _latest : null;
            }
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
                    var rc = native.Poll(_pollBuffer, (uint)_pollBuffer.Length, out count);
                    if (rc == 0 && count > 0)
                    {
                        framesSinceLog += count;
                        lock (_gate)
                        {
                            _totalFramesReceived += count;
                        }
                        for (int i = 0; i < count; i++)
                            _aggregator.Add(_pollBuffer[i]);
                    }

                    long now = Environment.TickCount64;
                    if (now - lastPollLog >= 5000)
                    {
                        PluginDebugLog.Write(
                            $"Poll: pid={_currentPid}, frames={framesSinceLog}, fps={_latest?.Fps ?? 0:F1}, " +
                            $"displayed={_latest?.DisplayedFps ?? 0:F1}, status={_status}");
                        framesSinceLog = 0;
                        lastPollLog = now;
                    }

                    if (now - lastPublish >= PublishIntervalMs)
                    {
                        native.PollTelemetry(out _telemetry);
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
                    Console.WriteLine($"NativePresentMonMetricsService: poll error: {ex.Message}");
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
                FrameTime = (float)snapshot.FrameTimeMs,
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
                CpuBusyMs = (float)snapshot.CpuBusyMs,
                CpuWaitMs = (float)snapshot.CpuWaitMs,
                DisplayLatencyMs = (float)snapshot.DisplayLatencyMs,
                GpuLatencyMs = (float)snapshot.GpuLatencyMs,
                AnimationErrorMs = (float)snapshot.AnimationErrorMs,
                DroppedFramesPercent = (float)snapshot.DroppedFramesPercent,
                GpuPowerWatts = (float)_telemetry.gpu_power_w,
                GpuTemperatureCelsius = (float)_telemetry.gpu_temperature_c,
                GpuClockMhz = (float)_telemetry.gpu_clock_mhz,
                GpuMemoryUsedMb = (float)_telemetry.gpu_memory_used_mb,
                GpuUtilizationPercent = (float)_telemetry.gpu_utilization_percent,
                SyncInterval = snapshot.SyncInterval.ToString(),
                AllowsTearing = snapshot.AllowsTearing ? "Yes" : "No",
                PresentMode = TranslatePresentMode(snapshot.PresentMode),
                DisplayMode = DeriveDisplayMode(snapshot.PresentMode),
                FrameGeneration = TranslateFrameGeneration(snapshot),
                GraphicsApi = TranslateRuntime(snapshot.Runtime),
                Status = _status,
                FrameTimeCount = snapshot.FrameTimeCount,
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
                Console.WriteLine($"NativePresentMonMetricsService: metrics handler failed: {ex.Message}");
            }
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
                catch (Exception ex) { Console.WriteLine($"NativePresentMonMetricsService: shutdown: {ex.Message}"); }

                _native.Dispose();
                _native = null;
            }

            _initialized = false;
        }
    }
}
