using InfoPanel.FPS.Etw;
using InfoPanel.FPS.Interfaces;
using InfoPanel.FPS.Models;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Standalone, in-process performance monitoring. No PresentMon service or external process
    /// is required: the plugin owns one ETW session, created at startup, and toggles the DxgKrnl
    /// and D3D9 providers when tracking changes.
    /// </summary>
    public sealed class EtwFpsMonitoringService : IPerformanceMonitoringService
    {
        private readonly EtwSessionHost _host = new();
        private readonly object _gate = new();

        private CancellationTokenSource? _pollCts;
        private Task? _pollTask;
        private uint _currentPid;
        private string? _graphicsApiDetail;
        private string _status = "Not started";
        private PerformanceMetrics? _latest;

        private double _sessionFpsSum;
        private long _sessionFpsCount;
        private float _sessionFpsMin;
        private float _sessionFpsMax;

        public event Action<PerformanceMetrics>? MetricsUpdated;

        public bool IsMonitoring { get; private set; }

        public string Status
        {
            get
            {
                lock (_gate)
                {
                    return _host.IsStarted ? _host.Status : _status;
                }
            }
        }

        public void Initialize()
        {
            _host.Start();

            lock (_gate)
            {
                _status = _host.Status;
            }
        }

        public async Task StartMonitoringAsync(uint processId, CancellationToken cancellationToken = default)
        {
            if (!_host.IsStarted)
                _host.Start();

            if (!_host.IsStarted)
            {
                lock (_gate)
                {
                    _status = _host.Status;
                }

                Console.WriteLine($"EtwFpsMonitoringService: cannot monitor PID {processId}: {_host.Status}");
                return;
            }

            if (IsMonitoring && _currentPid == processId)
                return;

            StopMonitoring();

            var graphicsApiDetail = GraphicsApiDetector.Detect(processId);

            lock (_gate)
            {
                _currentPid = processId;
                _graphicsApiDetail = graphicsApiDetail;
                _host.SetTarget(processId, IntPtr.Zero);
                ResetSessionStats();
                _status = _host.Status;
                IsMonitoring = true;
                _pollCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _pollTask = Task.Run(() => PublishLoopAsync(_pollCts.Token));
            }

            Console.WriteLine($"EtwFpsMonitoringService: monitoring PID {processId}");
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
                catch (Exception ex) { Console.WriteLine($"EtwFpsMonitoringService: poll loop stop: {ex.Message}"); }
            }

            cts?.Dispose();

            lock (_gate)
            {
                if (_currentPid != 0)
                {
                    _host.ClearTarget();
                    _currentPid = 0;
                }

                _graphicsApiDetail = null;
                ResetSessionStats();
                _latest = null;
                _status = _host.IsStarted ? _host.Status : _status;
            }
        }

        public PerformanceMetrics? GetCurrentMetrics()
        {
            lock (_gate)
            {
                return IsMonitoring ? _latest : null;
            }
        }

        private async Task PublishLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                try
                {
                    Publish();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"EtwFpsMonitoringService: publish error: {ex.Message}");
                }
            }
        }

        private void Publish()
        {
            FrameTimeSnapshot snapshot;
            string status;
            int syncInterval;
            string? apiDetail;

            lock (_gate)
            {
                if (!IsMonitoring || _currentPid == 0)
                    return;

                snapshot = _host.GetSnapshot();
                status = _host.Status;
                syncInterval = _host.LastFlipInterval;
                apiDetail = _graphicsApiDetail;
            }

            bool fresh = snapshot.LastPresentTimestamp != 0
                && DateTime.Now.Ticks - snapshot.LastPresentTimestamp < TimeSpan.FromSeconds(2).Ticks;

            double fps = fresh ? snapshot.Fps : 0;
            double frameTime = fresh ? snapshot.FrameTimeMs : 0;
            double onePercentLow = fresh ? snapshot.OnePercentLowFps : 0;
            double zeroPointOnePercentLow = fresh ? snapshot.ZeroPointOnePercentLowFps : 0;
            int frameTimeCount = fresh ? snapshot.FrameTimeCount : 0;

            if (fps > 0)
            {
                _sessionFpsSum += fps;
                _sessionFpsCount++;
                if (_sessionFpsMin <= 0 || fps < _sessionFpsMin)
                    _sessionFpsMin = (float)fps;
                if (fps > _sessionFpsMax)
                    _sessionFpsMax = (float)fps;
            }

            string graphicsApi = DescribeGraphicsApi(snapshot.Runtime, apiDetail);

            var metrics = new PerformanceMetrics
            {
                Fps = (float)fps,
                FrameTime = (float)frameTime,
                OnePercentLowFps = (float)onePercentLow,
                ZeroPointOnePercentLowFps = (float)zeroPointOnePercentLow,
                PresentedFps = (float)fps,
                ApplicationFps = (float)fps,
                AverageFps = _sessionFpsCount > 0 ? (float)(_sessionFpsSum / _sessionFpsCount) : 0,
                MinFps = _sessionFpsMin,
                MaxFps = _sessionFpsMax,
                SyncInterval = fresh ? Math.Max(0, syncInterval).ToString() : "-",
                GraphicsApi = graphicsApi,
                FrameGeneration = "Not reported",
                Status = status,
                FrameTimeCount = frameTimeCount,
            };

            lock (_gate)
            {
                _latest = metrics;
                _status = status;
            }

            try
            {
                MetricsUpdated?.Invoke(metrics);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"EtwFpsMonitoringService: metrics handler failed: {ex.Message}");
            }
        }

        private static string DescribeGraphicsApi(string runtime, string? detail)
        {
            if (runtime == "D3D9")
                return "Direct3D 9";

            if (!string.IsNullOrWhiteSpace(detail))
            {
                if (runtime == "DXGI" && detail.StartsWith("DirectX", StringComparison.Ordinal))
                    return $"{detail} (DXGI)";

                return detail;
            }

            return runtime switch
            {
                "DXGI" => "DirectX (DXGI)",
                "D3D9" => "Direct3D 9",
                _ => "-",
            };
        }

        private void ResetSessionStats()
        {
            _sessionFpsSum = 0;
            _sessionFpsCount = 0;
            _sessionFpsMin = 0;
            _sessionFpsMax = 0;
        }

        public void Dispose()
        {
            StopMonitoring();
            _host.Dispose();
        }
    }
}
