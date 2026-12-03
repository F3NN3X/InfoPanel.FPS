using System.Reflection;
using InfoPanel.FPS.Interfaces;
using InfoPanel.FPS.Models;
using InfoPanel.FPS.Native;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Replaces the old PresentMonFps/TraceEvent implementation with Intel's PresentMon API 2.
    /// Owns the private PresentMon service, polls one dynamic query for aggregate metrics and one
    /// frame query for accurate low-percentile calculation, then maps the results to the plugin's
    /// existing sensor model.
    /// </summary>
    public sealed class PresentMonMetricsService : IPerformanceMonitoringService
    {
        private const string ControlPipeName = @"\\.\pipe\infopanel-fps-pm";
        private const string EtwSessionName = "InfoPanelFPS-PM";
        private const string SharedMemoryPrefix = @"Local\infopanel_fps_pm";

        private const double QueryWindowMs = 1000.0;
        private const double QueryOffsetMs = 1064.0;
        private const int PollIntervalMs = 250;
        private const int PublishIntervalMs = 1000;
        private const int MaxFrameSamples = 1000;

        private readonly object _lifecycleGate = new();
        private readonly PresentMonHost _host;
        private readonly PresentMonClient _client = new();
        private readonly string _dllPath;
        private readonly string _pluginDirectory;

        private readonly float[] _frameTimes = new float[MaxFrameSamples];
        private readonly float[] _sortedFrameTimes = new float[MaxFrameSamples];
        private int _frameTimeIndex;
        private int _frameTimeCount;

        private readonly Dictionary<string, PresentMonApi.PM_UNIT> _units = new(StringComparer.Ordinal);
        private PresentMonIntrospection? _introspection;
        private string _gpuNameFromIntrospection = string.Empty;
        private PresentMonApi.PM_UNIT _frameTimeUnit = PresentMonApi.PM_UNIT.MILLISECONDS;

        private CancellationTokenSource? _pollCts;
        private Task? _pollTask;
        private Task? _initTask;
        private uint _currentPid;
        private bool _initialized;
        private bool _usingSharedService;
        private bool _restarting;
        private int _consecutiveEmptyPolls;
        private long _lastInitAttemptTicks;
        private string _status = "Not started";
        private PerformanceMetrics? _latest;

        private double _sessionFpsSum;
        private long _sessionFpsCount;
        private float _sessionFpsMin;
        private float _sessionFpsMax;

        public event Action<PerformanceMetrics>? MetricsUpdated;

        public PresentMonMetricsService()
        {
            _pluginDirectory = GetPluginDirectory();
            _dllPath = Path.Combine(_pluginDirectory, "ThirdParty", "PresentMon", "PresentMonAPI2.dll");
            _host = new PresentMonHost(_pluginDirectory, ControlPipeName, EtwSessionName, SharedMemoryPrefix);
        }

        public bool IsMonitoring { get; private set; }

        public string Status => _status;

        /// <summary>
        /// Starts the bundled service and opens the client session. Called once from
        /// <c>FpsPlugin.Initialize()</c>, i.e. at login and before games/anti-cheat start.
        /// </summary>
        public void Initialize()
        {
            if (_initialized)
                return;

            _initialized = true;
            _lastInitAttemptTicks = Environment.TickCount64;

            // Do not block InfoPanel's plugin initialization on service startup; the first
            // StartMonitoringAsync call waits for this task.
            _initTask = Task.Run(InitializeCore);
        }

        private void InitializeCore()
        {
            if (!File.Exists(_dllPath))
            {
                _status = $"PresentMon unavailable: {_dllPath} not found";
                Console.WriteLine($"PresentMonMetricsService: {_status}");
                return;
            }

            var hostError = string.Empty;
            if (_host.Start(out hostError))
            {
                if (_client.Open(_dllPath, _host.PipeName, 8000, out var clientError))
                {
                    _usingSharedService = false;
                    CompleteInitialization();
                    return;
                }

                _status = $"PresentMon service started but session failed: {clientError}";
                Console.WriteLine($"PresentMonMetricsService: {_status}");

                if (!string.IsNullOrWhiteSpace(_host.RecentLog))
                    Console.WriteLine($"PresentMonMetricsService: service output:\n{_host.RecentLog}");
            }
            else
            {
                _status = $"Bundled PresentMon service unavailable: {hostError}";
                Console.WriteLine($"PresentMonMetricsService: {_status}");
            }

            // Fallback: use an installed shared service (winget install Intel.PresentMon).
            _host.Stop();
            if (_client.Open(_dllPath, null, 3000, out var sharedError))
            {
                _usingSharedService = true;
                CompleteInitialization();
                return;
            }

            _status = $"{_status}; shared service: {sharedError}";
            Console.WriteLine($"PresentMonMetricsService: {_status}");
        }

        private void CompleteInitialization()
        {
            _introspection = _client.Introspection;
            var version = _client.ApiVersion;
            var versionText = version.major > 0
                ? $"{version.major}.{version.minor}.{version.patch}"
                : "unknown";

            _status = _usingSharedService
                ? $"Running (shared service, API {versionText})"
                : $"Running (bundled service, API {versionText})";

            Console.WriteLine($"PresentMonMetricsService: {_status}");
        }

        private async Task<bool> EnsureInitializedAsync()
        {
            if (_client.IsOpen && _introspection != null)
                return true;

            if (!_initialized)
                Initialize();

            await WaitForInitializationAsync().ConfigureAwait(false);
            if (_client.IsOpen && _introspection != null)
                return true;

            // Retry at most every 30 seconds so a transient service failure can recover without
            // spamming the service manager.
            if (Environment.TickCount64 - _lastInitAttemptTicks < 30_000)
                return false;

            _lastInitAttemptTicks = Environment.TickCount64;
            _initialized = false;
            _client.Close();
            Initialize();

            await WaitForInitializationAsync().ConfigureAwait(false);
            return _client.IsOpen && _introspection != null;
        }

        private async Task WaitForInitializationAsync()
        {
            var initTask = _initTask;
            if (initTask == null)
                return;

            try
            {
                await initTask.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"PresentMonMetricsService: initialization wait failed: {ex.Message}");
            }
        }

        public async Task StartMonitoringAsync(uint processId, CancellationToken cancellationToken = default)
        {
            if (!await EnsureInitializedAsync().ConfigureAwait(false))
            {
                Console.WriteLine($"PresentMonMetricsService: cannot monitor PID {processId}: {_status}");
                return;
            }

            lock (_lifecycleGate)
            {
                if (IsMonitoring && _currentPid == processId)
                    return;

                StopMonitoringCore();
                ResetFrameBuffer();

                var trackingStatus = _client.StartTracking(processId);
                if (trackingStatus != PresentMonApi.PM_STATUS.SUCCESS)
                {
                    _status = $"Could not track PID {processId}: {trackingStatus}";
                    Console.WriteLine($"PresentMonMetricsService: {_status}");
                    return;
                }

                _currentPid = processId;

                if (!BuildQueries(out var queryError))
                {
                    _status = $"Query setup failed: {queryError}";
                    Console.WriteLine($"PresentMonMetricsService: {_status}");
                    _client.StopTracking(processId);
                    _currentPid = 0;
                    return;
                }

                IsMonitoring = true;
                _pollCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _pollTask = Task.Run(() => PollLoopAsync(_pollCts.Token));

                Console.WriteLine($"PresentMonMetricsService: monitoring PID {processId}");
            }
        }

        public void StopMonitoring()
        {
            lock (_lifecycleGate)
            {
                StopMonitoringCore();
            }
        }

        private void StopMonitoringCore()
        {
            IsMonitoring = false;

            var cts = _pollCts;
            _pollCts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }

            var task = _pollTask;
            _pollTask = null;
            if (task != null)
            {
                try { task.Wait(2000); }
                catch (Exception ex) { Console.WriteLine($"PresentMonMetricsService: poll loop stop: {ex.Message}"); }
            }

            cts?.Dispose();

            if (_currentPid != 0)
            {
                _client.StopTracking(_currentPid);
                _currentPid = 0;
            }

            ResetFrameBuffer();
            _latest = null;
        }

        public PerformanceMetrics? GetCurrentMetrics()
            => IsMonitoring ? _latest : null;

        private bool BuildQueries(out string error)
        {
            error = string.Empty;
            var introspection = _client.Introspection;
            if (introspection == null)
            {
                error = "introspection is not available";
                return false;
            }

            _introspection = introspection;
            _units.Clear();

            var frameTimeMetric = introspection.GetMetric(PresentMonApi.PM_METRIC.CPU_FRAME_TIME);
            if (frameTimeMetric != null)
                _frameTimeUnit = frameTimeMetric.Unit;

            var requests = new List<PresentMonClient.QueryRequest>(32);

            var (gpuDeviceId, gpuName) = SelectGpuDevice(introspection);
            _gpuNameFromIntrospection = gpuName;

            var systemDeviceId = PresentMonApi.SystemDeviceId;
            foreach (var device in introspection.Devices.Values)
            {
                if (device.Type == PresentMonApi.PM_DEVICE_TYPE.SYSTEM)
                {
                    systemDeviceId = device.Id;
                    break;
                }
            }

            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.DISPLAYED_FPS, PresentMonApi.PM_STAT.AVG, PresentMonApi.UniversalDeviceId, MetricNames.DisplayedFps);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.PRESENTED_FPS, PresentMonApi.PM_STAT.AVG, PresentMonApi.UniversalDeviceId, MetricNames.PresentedFps);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.APPLICATION_FPS, PresentMonApi.PM_STAT.AVG, PresentMonApi.UniversalDeviceId, MetricNames.ApplicationFps);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.CPU_FRAME_TIME, PresentMonApi.PM_STAT.AVG, PresentMonApi.UniversalDeviceId, MetricNames.FrameTime);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.CPU_FRAME_TIME, PresentMonApi.PM_STAT.PERCENTILE_99, PresentMonApi.UniversalDeviceId, MetricNames.FrameTimeP99);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.GPU_TIME, PresentMonApi.PM_STAT.AVG, PresentMonApi.UniversalDeviceId, MetricNames.GpuTime);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.GPU_BUSY, PresentMonApi.PM_STAT.AVG, PresentMonApi.UniversalDeviceId, MetricNames.GpuBusy);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.GPU_WAIT, PresentMonApi.PM_STAT.AVG, PresentMonApi.UniversalDeviceId, MetricNames.GpuWait);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.CPU_BUSY, PresentMonApi.PM_STAT.AVG, PresentMonApi.UniversalDeviceId, MetricNames.CpuBusy);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.CPU_WAIT, PresentMonApi.PM_STAT.AVG, PresentMonApi.UniversalDeviceId, MetricNames.CpuWait);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.DISPLAY_LATENCY, PresentMonApi.PM_STAT.AVG, PresentMonApi.UniversalDeviceId, MetricNames.DisplayLatency);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.GPU_LATENCY, PresentMonApi.PM_STAT.AVG, PresentMonApi.UniversalDeviceId, MetricNames.GpuLatency);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.DROPPED_FRAMES, PresentMonApi.PM_STAT.AVG, PresentMonApi.UniversalDeviceId, MetricNames.DroppedFrames);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.ANIMATION_ERROR, PresentMonApi.PM_STAT.AVG, PresentMonApi.UniversalDeviceId, MetricNames.AnimationError);

            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.PRESENT_MODE, PresentMonApi.PM_STAT.NONE, PresentMonApi.UniversalDeviceId, MetricNames.PresentMode);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.PRESENT_RUNTIME, PresentMonApi.PM_STAT.NONE, PresentMonApi.UniversalDeviceId, MetricNames.GraphicsApi);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.FRAME_TYPE, PresentMonApi.PM_STAT.NONE, PresentMonApi.UniversalDeviceId, MetricNames.FrameType);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.SYNC_INTERVAL, PresentMonApi.PM_STAT.NONE, PresentMonApi.UniversalDeviceId, MetricNames.SyncInterval);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.ALLOWS_TEARING, PresentMonApi.PM_STAT.NONE, PresentMonApi.UniversalDeviceId, MetricNames.AllowsTearing);

            if (gpuDeviceId != PresentMonApi.UniversalDeviceId)
            {
                AddRequest(introspection, requests, PresentMonApi.PM_METRIC.GPU_POWER, PresentMonApi.PM_STAT.AVG, gpuDeviceId, MetricNames.GpuPower);
                AddRequest(introspection, requests, PresentMonApi.PM_METRIC.GPU_TEMPERATURE, PresentMonApi.PM_STAT.AVG, gpuDeviceId, MetricNames.GpuTemperature);
                AddRequest(introspection, requests, PresentMonApi.PM_METRIC.GPU_FREQUENCY, PresentMonApi.PM_STAT.AVG, gpuDeviceId, MetricNames.GpuClock);
                AddRequest(introspection, requests, PresentMonApi.PM_METRIC.GPU_MEM_USED, PresentMonApi.PM_STAT.AVG, gpuDeviceId, MetricNames.GpuMemoryUsed);
                AddRequest(introspection, requests, PresentMonApi.PM_METRIC.GPU_UTILIZATION, PresentMonApi.PM_STAT.AVG, gpuDeviceId, MetricNames.GpuUtilization);
                AddRequest(introspection, requests, PresentMonApi.PM_METRIC.GPU_NAME, PresentMonApi.PM_STAT.NONE, gpuDeviceId, MetricNames.GpuName);
            }

            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.CPU_UTILIZATION, PresentMonApi.PM_STAT.AVG, systemDeviceId, MetricNames.CpuUtilization);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.CPU_POWER, PresentMonApi.PM_STAT.AVG, systemDeviceId, MetricNames.CpuPower);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.CPU_TEMPERATURE, PresentMonApi.PM_STAT.AVG, systemDeviceId, MetricNames.CpuTemperature);
            AddRequest(introspection, requests, PresentMonApi.PM_METRIC.CPU_FREQUENCY, PresentMonApi.PM_STAT.AVG, systemDeviceId, MetricNames.CpuClock);

            if (requests.Count == 0)
            {
                error = "no supported PresentMon metrics were found";
                return false;
            }

            if (!_client.RegisterDynamicQuery(requests, QueryWindowMs, QueryOffsetMs, out error))
                return false;

            // Frame query is optional: it gives accurate 1% / 0.1% lows.
            if (!_client.RegisterFrameQuery(PresentMonApi.PM_METRIC.CPU_FRAME_TIME, PresentMonApi.UniversalDeviceId, out var frameError))
            {
                Console.WriteLine($"PresentMonMetricsService: frame query unavailable ({frameError}); using dynamic P99 only");
            }

            return true;
        }

        private static (uint DeviceId, string Name) SelectGpuDevice(PresentMonIntrospection introspection)
        {
            uint bestId = PresentMonApi.UniversalDeviceId;
            string bestName = string.Empty;
            int bestScore = int.MinValue;

            foreach (var device in introspection.Devices.Values)
            {
                if (device.Type != PresentMonApi.PM_DEVICE_TYPE.GRAPHICS_ADAPTER)
                    continue;

                int score = 0;
                foreach (var metric in new[]
                {
                    PresentMonApi.PM_METRIC.GPU_UTILIZATION,
                    PresentMonApi.PM_METRIC.GPU_POWER,
                    PresentMonApi.PM_METRIC.GPU_TEMPERATURE,
                    PresentMonApi.PM_METRIC.GPU_FREQUENCY,
                    PresentMonApi.PM_METRIC.GPU_MEM_USED,
                    PresentMonApi.PM_METRIC.GPU_NAME,
                })
                {
                    if (introspection.IsAvailable(metric, device.Id))
                        score++;
                }

                if (device.Name.Contains("Basic Render", StringComparison.OrdinalIgnoreCase))
                    score -= 10;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestId = device.Id;
                    bestName = device.Name;
                }
            }

            return bestScore > 0
                ? (bestId, bestName)
                : (PresentMonApi.UniversalDeviceId, string.Empty);
        }

        private void AddRequest(
            PresentMonIntrospection introspection,
            List<PresentMonClient.QueryRequest> requests,
            PresentMonApi.PM_METRIC metric,
            PresentMonApi.PM_STAT stat,
            uint deviceId,
            string name)
        {
            var info = introspection.GetMetric(metric);
            if (info == null || !introspection.IsAvailable(metric, deviceId))
                return;

            if (info.Type == PresentMonApi.PM_METRIC_TYPE.STATIC)
            {
                // Static metrics in a dynamic query are polled with PM_STAT_NONE.
                stat = PresentMonApi.PM_STAT.NONE;
            }
            else
            {
                // DYNAMIC_FRAME metrics such as PRESENT_MODE are exposed in dynamic queries
                // through MID_POINT/NEWEST_POINT, not PM_STAT_NONE.
                if (stat == PresentMonApi.PM_STAT.NONE)
                {
                    if (info.SupportedStats.Contains(PresentMonApi.PM_STAT.MID_POINT))
                        stat = PresentMonApi.PM_STAT.MID_POINT;
                    else if (info.SupportedStats.Contains(PresentMonApi.PM_STAT.NEWEST_POINT))
                        stat = PresentMonApi.PM_STAT.NEWEST_POINT;
                    else
                        return;
                }

                if (!info.SupportedStats.Contains(stat) || !IsDynamicStatSupported(stat))
                    return;
            }

            requests.Add(new PresentMonClient.QueryRequest
            {
                Name = name,
                Metric = metric,
                Stat = stat,
                DeviceId = deviceId,
                ArrayIndex = 0,
            });

            _units[name] = info.Unit;
        }

        private static bool IsDynamicStatSupported(PresentMonApi.PM_STAT stat)
            => stat is PresentMonApi.PM_STAT.AVG
                or PresentMonApi.PM_STAT.NON_ZERO_AVG
                or PresentMonApi.PM_STAT.PERCENTILE_99
                or PresentMonApi.PM_STAT.PERCENTILE_95
                or PresentMonApi.PM_STAT.PERCENTILE_90
                or PresentMonApi.PM_STAT.PERCENTILE_01
                or PresentMonApi.PM_STAT.PERCENTILE_05
                or PresentMonApi.PM_STAT.PERCENTILE_10
                or PresentMonApi.PM_STAT.MAX
                or PresentMonApi.PM_STAT.MIN
                or PresentMonApi.PM_STAT.MID_POINT
                or PresentMonApi.PM_STAT.NEWEST_POINT
                or PresentMonApi.PM_STAT.OLDEST_POINT;

        private async Task PollLoopAsync(CancellationToken cancellationToken)
        {
            long lastPublish = 0;

            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var frameTimes = _client.ConsumeFrameTimes(_currentPid);
                    if (frameTimes.Count > 0)
                        AddFrameTimes(frameTimes);

                    var sample = _client.PollDynamic(_currentPid);
                    if (sample != null)
                    {
                        _consecutiveEmptyPolls = 0;
                        UpdateLatest(sample);

                        long now = Environment.TickCount64;
                        if (now - lastPublish >= PublishIntervalMs)
                        {
                            Publish();
                            lastPublish = now;
                        }
                    }
                    else if (ShouldRestartService())
                    {
                        RestartService();
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"PresentMonMetricsService: poll error: {ex.Message}");
                }

                try
                {
                    await Task.Delay(PollIntervalMs, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        private bool ShouldRestartService()
        {
            if (_usingSharedService || _restarting || _currentPid == 0)
                return false;

            var status = _client.LastPollStatus;
            if (status is PresentMonApi.PM_STATUS.SESSION_NOT_OPEN
                or PresentMonApi.PM_STATUS.PIPE_ERROR
                or PresentMonApi.PM_STATUS.SERVICE_ERROR
                or PresentMonApi.PM_STATUS.BAD_HANDLE)
            {
                return true;
            }

            // A dead service usually makes polls fail, but some failures surface as empty
            // results. Restart once the process is gone and polling has been empty for a while.
            if (!_host.IsRunning)
                return ++_consecutiveEmptyPolls >= 20;

            return false;
        }

        private void RestartService()
        {
            _restarting = true;
            try
            {
                _status = "Restarting PresentMon service";
                Console.WriteLine($"PresentMonMetricsService: {_status}");

                var pid = _currentPid;
                _client.Close();
                _host.Stop();

                if (!_host.Start(out var hostError))
                {
                    _status = $"PresentMon restart failed: {hostError}";
                    IsMonitoring = false;
                    Console.WriteLine($"PresentMonMetricsService: {_status}");
                    return;
                }

                if (!_client.Open(_dllPath, _host.PipeName, 5000, out var clientError))
                {
                    _status = $"PresentMon restart failed: {clientError}";
                    IsMonitoring = false;
                    Console.WriteLine($"PresentMonMetricsService: {_status}");
                    return;
                }

                // StopMonitoring may have run while the service was restarting.
                if (!IsMonitoring)
                {
                    _client.Close();
                    return;
                }

                if (pid != 0)
                {
                    _client.StartTracking(pid);
                    if (!BuildQueries(out var queryError))
                    {
                        _status = $"PresentMon restart query failed: {queryError}";
                        IsMonitoring = false;
                        Console.WriteLine($"PresentMonMetricsService: {_status}");
                        return;
                    }
                }

                CompleteInitialization();
            }
            catch (Exception ex)
            {
                _status = $"PresentMon restart failed: {ex.Message}";
                IsMonitoring = false;
                Console.WriteLine($"PresentMonMetricsService: {_status}");
            }
            finally
            {
                _restarting = false;
                _consecutiveEmptyPolls = 0;
            }
        }

        private void UpdateLatest(PresentMonClient.DynamicSample sample)
        {
            var values = sample.Values;

            double displayed = GetDouble(values, MetricNames.DisplayedFps);
            double presented = GetDouble(values, MetricNames.PresentedFps);
            double application = GetDouble(values, MetricNames.ApplicationFps);

            double fps = displayed > 0 ? displayed : presented > 0 ? presented : application;
            double frameTime = Convert(MetricNames.FrameTime, GetDouble(values, MetricNames.FrameTime), PresentMonApi.PM_UNIT.MILLISECONDS);
            if (frameTime <= 0 && fps > 0)
                frameTime = 1000.0 / fps;

            double p99FrameTime = Convert(MetricNames.FrameTimeP99, GetDouble(values, MetricNames.FrameTimeP99), PresentMonApi.PM_UNIT.MILLISECONDS);
            double onePercentLow = CalculateLowFps(0.99);
            if (onePercentLow <= 0 && p99FrameTime > 0)
                onePercentLow = 1000.0 / p99FrameTime;

            double zeroPointOnePercentLow = CalculateLowFps(0.999);

            if (fps > 0)
            {
                _sessionFpsSum += fps;
                _sessionFpsCount++;
                if (_sessionFpsMin <= 0 || fps < _sessionFpsMin)
                    _sessionFpsMin = (float)fps;
                if (fps > _sessionFpsMax)
                    _sessionFpsMax = (float)fps;
            }

            int presentMode = GetInt(values, MetricNames.PresentMode);
            int runtime = GetInt(values, MetricNames.GraphicsApi);
            int frameType = GetInt(values, MetricNames.FrameType);

            bool hasPresentMode = values.ContainsKey(MetricNames.PresentMode);
            bool hasRuntime = values.ContainsKey(MetricNames.GraphicsApi);
            bool hasFrameType = values.ContainsKey(MetricNames.FrameType);

            var metrics = new PerformanceMetrics
            {
                Fps = (float)fps,
                FrameTime = (float)frameTime,
                OnePercentLowFps = (float)onePercentLow,
                ZeroPointOnePercentLowFps = (float)zeroPointOnePercentLow,
                PresentedFps = (float)presented,
                ApplicationFps = (float)application,
                AverageFps = _sessionFpsCount > 0 ? (float)(_sessionFpsSum / _sessionFpsCount) : 0,
                MinFps = _sessionFpsMin,
                MaxFps = _sessionFpsMax,
                GpuTimeMs = (float)Convert(MetricNames.GpuTime, GetDouble(values, MetricNames.GpuTime), PresentMonApi.PM_UNIT.MILLISECONDS),
                GpuBusyMs = (float)Convert(MetricNames.GpuBusy, GetDouble(values, MetricNames.GpuBusy), PresentMonApi.PM_UNIT.MILLISECONDS),
                GpuWaitMs = (float)Convert(MetricNames.GpuWait, GetDouble(values, MetricNames.GpuWait), PresentMonApi.PM_UNIT.MILLISECONDS),
                CpuBusyMs = (float)Convert(MetricNames.CpuBusy, GetDouble(values, MetricNames.CpuBusy), PresentMonApi.PM_UNIT.MILLISECONDS),
                CpuWaitMs = (float)Convert(MetricNames.CpuWait, GetDouble(values, MetricNames.CpuWait), PresentMonApi.PM_UNIT.MILLISECONDS),
                DisplayLatencyMs = (float)Convert(MetricNames.DisplayLatency, GetDouble(values, MetricNames.DisplayLatency), PresentMonApi.PM_UNIT.MILLISECONDS),
                GpuLatencyMs = (float)Convert(MetricNames.GpuLatency, GetDouble(values, MetricNames.GpuLatency), PresentMonApi.PM_UNIT.MILLISECONDS),
                AnimationErrorMs = (float)Convert(MetricNames.AnimationError, GetDouble(values, MetricNames.AnimationError), PresentMonApi.PM_UNIT.MILLISECONDS),
                SyncInterval = FormatSyncInterval(values),
                AllowsTearing = FormatTearing(values),
                DroppedFramesPercent = (float)Convert(MetricNames.DroppedFrames, GetDouble(values, MetricNames.DroppedFrames), PresentMonApi.PM_UNIT.PERCENT),
                GpuUtilizationPercent = (float)Convert(MetricNames.GpuUtilization, GetDouble(values, MetricNames.GpuUtilization), PresentMonApi.PM_UNIT.PERCENT),
                GpuPowerWatts = (float)Convert(MetricNames.GpuPower, GetDouble(values, MetricNames.GpuPower), PresentMonApi.PM_UNIT.WATTS),
                GpuTemperatureCelsius = (float)Convert(MetricNames.GpuTemperature, GetDouble(values, MetricNames.GpuTemperature), PresentMonApi.PM_UNIT.CELSIUS),
                GpuClockMhz = (float)Convert(MetricNames.GpuClock, GetDouble(values, MetricNames.GpuClock), PresentMonApi.PM_UNIT.MEGAHERTZ),
                GpuMemoryUsedMb = (float)Convert(MetricNames.GpuMemoryUsed, GetDouble(values, MetricNames.GpuMemoryUsed), PresentMonApi.PM_UNIT.MEGABYTES),
                CpuUtilizationPercent = (float)Convert(MetricNames.CpuUtilization, GetDouble(values, MetricNames.CpuUtilization), PresentMonApi.PM_UNIT.PERCENT),
                CpuPowerWatts = (float)Convert(MetricNames.CpuPower, GetDouble(values, MetricNames.CpuPower), PresentMonApi.PM_UNIT.WATTS),
                CpuTemperatureCelsius = (float)Convert(MetricNames.CpuTemperature, GetDouble(values, MetricNames.CpuTemperature), PresentMonApi.PM_UNIT.CELSIUS),
                CpuClockMhz = (float)Convert(MetricNames.CpuClock, GetDouble(values, MetricNames.CpuClock), PresentMonApi.PM_UNIT.MEGAHERTZ),
                GpuName = GetString(values, MetricNames.GpuName, _gpuNameFromIntrospection),
                GraphicsApi = hasRuntime ? TranslateGraphicsApi(runtime) : "-",
                PresentMode = hasPresentMode ? TranslatePresentMode(presentMode) : "-",
                DisplayMode = hasPresentMode ? DeriveDisplayMode(presentMode) : "-",
                FrameGeneration = hasFrameType ? TranslateFrameType(frameType) : "-",
                Status = _status,
                FrameTimeCount = _frameTimeCount,
            };

            _latest = metrics;
        }

        private void Publish()
        {
            var metrics = _latest;
            if (metrics == null)
                return;

            try
            {
                MetricsUpdated?.Invoke(metrics);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"PresentMonMetricsService: metrics handler failed: {ex.Message}");
            }
        }

        private void AddFrameTimes(IReadOnlyList<double> frameTimes)
        {
            foreach (var rawValue in frameTimes)
            {
                if (rawValue <= 0 || double.IsNaN(rawValue) || double.IsInfinity(rawValue))
                    continue;

                double value = _introspection?.ConvertUnit(rawValue, _frameTimeUnit, PresentMonApi.PM_UNIT.MILLISECONDS) ?? rawValue;
                if (value <= 0)
                    continue;

                _frameTimes[_frameTimeIndex] = (float)value;
                _frameTimeIndex = (_frameTimeIndex + 1) % MaxFrameSamples;
                if (_frameTimeCount < MaxFrameSamples)
                    _frameTimeCount++;
            }
        }

        /// <summary>
        /// Returns the FPS represented by the frame time at the given percentile (0.99 = 1% low).
        /// </summary>
        private float CalculateLowFps(double percentile)
        {
            if (_frameTimeCount < 10)
                return 0;

            Array.Copy(_frameTimes, _sortedFrameTimes, _frameTimeCount);
            Array.Sort(_sortedFrameTimes, 0, _frameTimeCount);

            int index = (int)(_frameTimeCount * percentile);
            index = Math.Clamp(index, 0, _frameTimeCount - 1);

            float worstFrameTime = _sortedFrameTimes[index];
            return worstFrameTime > 0 ? 1000f / worstFrameTime : 0;
        }

        private double Convert(string name, double value, PresentMonApi.PM_UNIT target)
        {
            if (value == 0 || _introspection == null || !_units.TryGetValue(name, out var from))
                return value;

            return _introspection.ConvertUnit(value, from, target);
        }

        private static double GetDouble(IReadOnlyDictionary<string, object> values, string name)
        {
            if (!values.TryGetValue(name, out var value))
                return 0;

            return value switch
            {
                double d => d,
                float f => f,
                int i => i,
                uint u => u,
                long l => l,
                ulong ul => ul,
                bool b => b ? 1 : 0,
                _ => 0,
            };
        }

        private static int GetInt(IReadOnlyDictionary<string, object> values, string name)
        {
            if (!values.TryGetValue(name, out var value))
                return 0;

            return value switch
            {
                int i => i,
                uint u => (int)u,
                double d => (int)d,
                bool b => b ? 1 : 0,
                _ => 0,
            };
        }

        private static string FormatSyncInterval(IReadOnlyDictionary<string, object> values)
        {
            if (!values.ContainsKey(MetricNames.SyncInterval))
                return "-";

            int interval = GetInt(values, MetricNames.SyncInterval);
            return interval > 0 ? interval.ToString() : "-";
        }

        private static string FormatTearing(IReadOnlyDictionary<string, object> values)
        {
            if (!values.ContainsKey(MetricNames.AllowsTearing))
                return "-";

            return GetInt(values, MetricNames.AllowsTearing) != 0 ? "Yes" : "No";
        }

        private static string GetString(IReadOnlyDictionary<string, object> values, string name, string fallback)
        {
            if (values.TryGetValue(name, out var value) && value is string text && !string.IsNullOrWhiteSpace(text))
                return text;

            return fallback;
        }

        private static string TranslatePresentMode(int mode) => (PresentMonApi.PM_PRESENT_MODE)mode switch
        {
            PresentMonApi.PM_PRESENT_MODE.HARDWARE_LEGACY_FLIP => "Hardware: Legacy Flip",
            PresentMonApi.PM_PRESENT_MODE.HARDWARE_LEGACY_COPY_TO_FRONT_BUFFER => "Hardware: Legacy Copy to Front Buffer",
            PresentMonApi.PM_PRESENT_MODE.HARDWARE_INDEPENDENT_FLIP => "Hardware: Independent Flip",
            PresentMonApi.PM_PRESENT_MODE.COMPOSED_FLIP => "Composed: Flip",
            PresentMonApi.PM_PRESENT_MODE.COMPOSED_COPY_WITH_GPU_GDI => "Composed: Copy with GPU GDI",
            PresentMonApi.PM_PRESENT_MODE.COMPOSED_COPY_WITH_CPU_GDI => "Composed: Copy with CPU GDI",
            PresentMonApi.PM_PRESENT_MODE.HARDWARE_COMPOSED_INDEPENDENT_FLIP => "Hardware Composed: Independent Flip",
            _ => "Unknown",
        };

        private static string DeriveDisplayMode(int mode) => (PresentMonApi.PM_PRESENT_MODE)mode switch
        {
            PresentMonApi.PM_PRESENT_MODE.HARDWARE_LEGACY_FLIP
                or PresentMonApi.PM_PRESENT_MODE.HARDWARE_INDEPENDENT_FLIP
                or PresentMonApi.PM_PRESENT_MODE.HARDWARE_COMPOSED_INDEPENDENT_FLIP => "Fullscreen",
            PresentMonApi.PM_PRESENT_MODE.COMPOSED_FLIP
                or PresentMonApi.PM_PRESENT_MODE.COMPOSED_COPY_WITH_GPU_GDI
                or PresentMonApi.PM_PRESENT_MODE.COMPOSED_COPY_WITH_CPU_GDI => "Borderless",
            _ => "-",
        };

        private static string TranslateGraphicsApi(int runtime) => (PresentMonApi.PM_GRAPHICS_RUNTIME)runtime switch
        {
            PresentMonApi.PM_GRAPHICS_RUNTIME.DXGI => "DirectX",
            PresentMonApi.PM_GRAPHICS_RUNTIME.D3D9 => "Direct3D 9",
            _ => "Unknown",
        };

        private static string TranslateFrameType(int frameType) => (PresentMonApi.PM_FRAME_TYPE)frameType switch
        {
            PresentMonApi.PM_FRAME_TYPE.NOT_SET => "Not set",
            PresentMonApi.PM_FRAME_TYPE.UNSPECIFIED => "Unspecified",
            PresentMonApi.PM_FRAME_TYPE.APPLICATION => "Application",
            PresentMonApi.PM_FRAME_TYPE.REPEATED => "Repeated",
            PresentMonApi.PM_FRAME_TYPE.INTEL_XEFG => "Intel XeFG",
            PresentMonApi.PM_FRAME_TYPE.AMD_AFMF => "AMD AFMF",
            _ => "None",
        };

        private void ResetFrameBuffer()
        {
            Array.Clear(_frameTimes, 0, _frameTimes.Length);
            _frameTimeIndex = 0;
            _frameTimeCount = 0;
            _sessionFpsSum = 0;
            _sessionFpsCount = 0;
            _sessionFpsMin = 0;
            _sessionFpsMax = 0;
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
                // Fall through to the app base directory.
            }

            return AppContext.BaseDirectory;
        }

        public void Dispose()
        {
            StopMonitoring();

            try { _initTask?.Wait(10000); }
            catch (Exception ex) { Console.WriteLine($"PresentMonMetricsService: init wait on dispose: {ex.Message}"); }

            _client.Dispose();
            _host.Dispose();
        }
    }
}
