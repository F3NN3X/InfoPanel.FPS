using InfoPanel.FPS.Configuration;
using InfoPanel.FPS.Interfaces;
using InfoPanel.FPS.Models;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Prefers the native PresentData provider (full metrics) and falls back to the managed
    /// in-process ETW core when the native DLL is missing or cannot start.
    /// </summary>
    public sealed class HybridPerformanceMonitoringService : IPerformanceMonitoringService
    {
        private readonly NativePresentMonMetricsService _native;
        private readonly EtwFpsMonitoringService _managed = new();
        private readonly PluginConfigurationService _configuration;
        private IPerformanceMonitoringService? _active;

        public event Action<PerformanceMetrics>? MetricsUpdated;

        public HybridPerformanceMonitoringService(PluginConfigurationService configuration)
        {
            _configuration = configuration;
            _native = new(configuration);
            _native.MetricsUpdated += Forward;
            _managed.MetricsUpdated += Forward;
        }

        private void Forward(PerformanceMetrics metrics) => MetricsUpdated?.Invoke(metrics);

        public bool IsMonitoring => _active?.IsMonitoring ?? false;

        public long TotalFramesReceived => _active?.TotalFramesReceived ?? 0;

        public string Status => _active?.Status ?? _native.Status;

        public void Initialize()
        {
            _native.EnableFrameTypeProvider = _configuration.Current.EnableFrameTypeProvider;
            _native.AdvancedMode = _configuration.Current.AdvancedMode;
            _native.Initialize();
            if (_native.IsAvailable)
            {
                _active = _native;
                Log.Info($"HybridPerformanceMonitoringService: using native PresentData ({_native.Status})");
                PluginDebugLog.Write($"Hybrid active: native ({_native.Status})");
                return;
            }

            _managed.Initialize();
            _active = _managed;
            Log.Info($"HybridPerformanceMonitoringService: native unavailable, using managed ETW ({_managed.Status})");
            PluginDebugLog.Write($"Hybrid active: managed ETW ({_managed.Status})");
        }

        public async Task StartMonitoringAsync(uint processId, CancellationToken cancellationToken = default)
        {
            if (_active == null)
                Initialize();

            if (_active == null)
                return;

            await _active.StartMonitoringAsync(processId, cancellationToken).ConfigureAwait(false);

            if (_active == _native && !_native.IsMonitoring)
            {
                Log.Warning("HybridPerformanceMonitoringService: native tracking failed, falling back to managed ETW");
                PluginDebugLog.Write($"Hybrid fallback: native tracking failed for pid={processId}; using managed ETW");
                _managed.Initialize();
                _active = _managed;
                await _managed.StartMonitoringAsync(processId, cancellationToken).ConfigureAwait(false);
            }
        }

        public void StopMonitoring() => _active?.StopMonitoring();

        public PerformanceMetrics? GetCurrentMetrics() => _active?.GetCurrentMetrics();

        public void ResetStatistics()
        {
            _native.ResetStatistics();
            _managed.ResetStatistics();
        }

        public void RefreshConfiguration()
        {
            _native.RefreshConfiguration();
            _managed.RefreshConfiguration();
        }

        public void Dispose()
        {
            _native.MetricsUpdated -= Forward;
            _managed.MetricsUpdated -= Forward;
            _native.Dispose();
            _managed.Dispose();
        }
    }
}
