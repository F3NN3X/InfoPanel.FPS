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
        private string? _graphicsApiDetail;
        private string? _upscalerTechnology;
        private string? _upscalerConfigLabel;
        private string? _frameGenerationTechnology;
        private string? _frameGenerationConfigLabel;
        private string? _trackedExecutablePath;
        private long _lastFrameGenerationScan;
        private string _status = "Not started";
        private bool _initialized;
        private PerformanceMetrics? _latest;
        private IpmTelemetry _telemetry;

        private readonly IpmFrameMetrics[] _pollBuffer = new IpmFrameMetrics[PollBufferSize];

        private double _sessionFpsSum;
        private long _sessionFpsCount;
        private float _sessionFpsMin;
        private float _sessionFpsMax;

        public event Action<PerformanceMetrics>? MetricsUpdated;

        /// <summary>
        /// Enables the optional Intel-PresentMon frame-type provider. Disabled by default
        /// because some anti-cheat titles block that provider.
        /// </summary>
        public bool EnableFrameTypeProvider { get; set; }

        public bool IsMonitoring { get; private set; }
        public bool IsAvailable => _native != null && _initialized;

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
                var rc = _native.Initialize(SessionName);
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
                return;

            var rc = native.StartTracking(processId);
            if (rc != 0)
            {
                lock (_gate)
                {
                    _status = $"PresentMon start tracking failed ({rc}): {native.LastError()}";
                }
                Console.WriteLine($"NativePresentMonMetricsService: {_status}");
                return;
            }

            // One module snapshot for API, upscaler and FG runtime detection. This keeps
            // process access to a single point, matching the pre-frame-generation build.
            GraphicsApiDetector.ProcessInsights insights = default;
            string? frameGenerationConfigLabel = null;
            string? upscalerConfigLabel = null;
            try
            {
                insights = GraphicsApiDetector.DetectAll(processId);
                frameGenerationConfigLabel = FrameGenerationConfigDetector.DetectFromExecutablePath(insights.ExecutablePath);
                upscalerConfigLabel = FrameGenerationConfigDetector.DetectUpscalerFromExecutablePath(insights.ExecutablePath);
            }
            catch (Exception ex)
            {
                // Detection is optional; never let it prevent frame capture.
                Console.WriteLine($"NativePresentMonMetricsService: detection failed for PID {processId}: {ex}");
            }

            lock (_gate)
            {
                _currentPid = processId;
                _graphicsApiDetail = insights.GraphicsApi;
                _upscalerTechnology = insights.Upscaler;
                _upscalerConfigLabel = upscalerConfigLabel;
                _frameGenerationTechnology = insights.FrameGeneration;
                _frameGenerationConfigLabel = frameGenerationConfigLabel;
                _trackedExecutablePath = insights.ExecutablePath;
                _lastFrameGenerationScan = Environment.TickCount64;
                _aggregator.Reset();
                ResetSessionStats();
                IsMonitoring = true;
                _pollCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _pollTask = Task.Run(() => PollLoopAsync(_pollCts.Token));
                _status = "Capturing (PresentData)";
            }

            Console.WriteLine($"NativePresentMonMetricsService: monitoring PID {processId}");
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

                _graphicsApiDetail = null;
                _upscalerTechnology = null;
                _upscalerConfigLabel = null;
                _frameGenerationTechnology = null;
                _frameGenerationConfigLabel = null;
                _trackedExecutablePath = null;
                _lastFrameGenerationScan = 0;
                _aggregator.Reset();
                ResetSessionStats();
                _latest = null;
                if (_initialized)
                    _status = "Running (PresentData)";
            }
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
                        for (int i = 0; i < count; i++)
                            _aggregator.Add(_pollBuffer[i]);
                    }

                    long now = Environment.TickCount64;
                    if (now - _lastFrameGenerationScan >= 5000)
                    {
                        string? exePath;
                        lock (_gate)
                        {
                            exePath = _trackedExecutablePath;
                        }

                        // Re-read only the game's settings file. Do not probe the game
                        // process again; some anti-cheat titles block repeated module scans.
                        if (!string.IsNullOrWhiteSpace(exePath))
                        {
                            var configLabel = FrameGenerationConfigDetector.DetectFromExecutablePath(exePath);
                            var upscalerConfig = FrameGenerationConfigDetector.DetectUpscalerFromExecutablePath(exePath);
                            lock (_gate)
                            {
                                if (!string.IsNullOrEmpty(_trackedExecutablePath))
                                {
                                    if (!string.Equals(_frameGenerationConfigLabel, configLabel, StringComparison.Ordinal))
                                    {
                                        _frameGenerationConfigLabel = configLabel;
                                        Console.WriteLine($"NativePresentMonMetricsService: frame generation config = {configLabel ?? "none"}");
                                    }

                                    if (!string.Equals(_upscalerConfigLabel, upscalerConfig, StringComparison.Ordinal))
                                    {
                                        _upscalerConfigLabel = upscalerConfig;
                                        Console.WriteLine($"NativePresentMonMetricsService: upscaler config = {upscalerConfig ?? "none"}");
                                    }
                                }
                            }
                        }

                        _lastFrameGenerationScan = now;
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
                ApplicationFps = (float)snapshot.Fps,
                DisplayedFps = (float)snapshot.DisplayedFps,
                GeneratedFps = (float)Math.Max(0, snapshot.DisplayedFps - snapshot.Fps),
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
                FrameGeneration = TranslateFrameGeneration(snapshot, _frameGenerationTechnology, _frameGenerationConfigLabel),
                GraphicsApi = DescribeGraphicsApi(snapshot.Runtime, _graphicsApiDetail),
                Upscaler = DescribeUpscaler(_upscalerConfigLabel, _upscalerTechnology),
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

        private static string DescribeUpscaler(string? configLabel, string? detectedTechnology)
        {
            if (!string.IsNullOrWhiteSpace(configLabel))
                return configLabel;

            if (!string.IsNullOrWhiteSpace(detectedTechnology))
                return $"{detectedTechnology} (loaded)";

            return "Not detected";
        }

        private static string DescribeGraphicsApi(int runtime, string? detail)
        {
            if (runtime == 2)
                return "Direct3D 9";

            if (!string.IsNullOrWhiteSpace(detail))
            {
                if (runtime == 1 && detail.StartsWith("DirectX", StringComparison.Ordinal))
                    return $"{detail} (DXGI)";

                return detail;
            }

            return runtime switch
            {
                1 => "DirectX (DXGI)",
                0 => "Other",
                _ => "-",
            };
        }

        private static string TranslateFrameGeneration(
            NativeFrameAggregator.Snapshot snapshot,
            string? detectedTechnology,
            string? configLabel)
        {
            switch (snapshot.FrameType)
            {
                case 50:
                    return "Intel XeFG";
                case 100:
                    return "AMD AFMF";
                case 101:
                    return "AMD FSR FG";
                case 150:
                    return "NVIDIA DLSS";
                case 1:
                    return "Unknown";
            }

            // The game's own GameUserSettings.ini is the most reliable non-provider
            // source: it tells us which FG mode is selected, including the multiplier.
            if (!string.IsNullOrWhiteSpace(configLabel))
                return configLabel;

            // Without the Intel-PresentMon instrumentation provider, the frame type is
            // unavailable. Compare displayed frames against presented frames instead:
            // frame generation shows more display changes than application presents.
            if (snapshot.DisplayedFps > 0 && snapshot.Fps > 0)
            {
                double ratio = snapshot.DisplayedFps / snapshot.Fps;
                if (ratio >= 1.25 && snapshot.DisplayedFps - snapshot.Fps >= 5)
                    return $"Active ~{ratio:0.0}x (estimated)";
            }

            if (!string.IsNullOrWhiteSpace(detectedTechnology))
                return $"{detectedTechnology} (loaded)";

            return snapshot.FrameType == 2 || snapshot.FrameType == 3
                ? "Off"
                : "Not reported";
        }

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
