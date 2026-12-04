using System.Data;
using InfoPanel.FPS.Configuration;
using InfoPanel.FPS.Constants;
using InfoPanel.FPS.Interfaces;
using InfoPanel.FPS.Models;
using InfoPanel.Plugins;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Service responsible for managing InfoPanel sensors and their updates.
    /// Handles creation, registration, and updating of all performance and system sensors.
    /// </summary>
    public class SensorManagementService : ISensorManagementService
    {
        private readonly PluginSensor _fpsSensor;
        private readonly PluginSensor _onePercentLowFpsSensor;
        private readonly PluginSensor _zeroPointOnePercentLowSensor;
        private readonly PluginSensor _currentFrameTimeSensor;
        private readonly PluginText _windowTitleSensor;
        private readonly PluginText _resolutionSensor;
        private readonly PluginSensor _refreshRateSensor;
        private readonly PluginText _gpuNameSensor;

        private readonly PluginSensor _averageFpsSensor;
        private readonly PluginSensor _minFpsSensor;
        private readonly PluginSensor _maxFpsSensor;
        private readonly PluginSensor _presentedFpsSensor;
        private readonly PluginSensor _displayedFpsSensor;
        private readonly PluginSensor _gpuBusySensor;
        private readonly PluginSensor _gpuWaitSensor;
        private readonly PluginSensor _gpuTimeSensor;
        private readonly PluginSensor _cpuBusySensor;
        private readonly PluginSensor _cpuWaitSensor;
        private readonly PluginSensor _displayLatencySensor;
        private readonly PluginSensor _gpuLatencySensor;
        private readonly PluginSensor _animationErrorSensor;
        private readonly PluginSensor _droppedFramesSensor;
        private readonly PluginSensor _gpuUtilizationSensor;
        private readonly PluginSensor _gpuPowerSensor;
        private readonly PluginSensor _gpuTemperatureSensor;
        private readonly PluginSensor _gpuClockSensor;
        private readonly PluginSensor _gpuMemoryUsedSensor;
        private readonly PluginText _graphicsApiSensor;
        private readonly PluginConfigurationService _configuration;
        private readonly PluginText _presentModeSensor;
        private readonly PluginText _displayModeSensor;
        private readonly PluginText _frameGenerationSensor;
        private readonly PluginText _syncIntervalSensor;
        private readonly PluginText _tearingSensor;
        private readonly PluginText _statusSensor;

        private readonly PluginImage _frameTimeGraph;
        private readonly PluginTable _frameHistoryTable;
        private readonly PluginTable _frameTimeHistoryTable;
        private readonly object _sampleLock = new();
        private readonly Queue<FrameSample> _samples = new();
        private PerformanceMetrics? _lastSampledMetrics;
        private bool _visualsCleared = true;

        private const int GraphSamples = 120;
        private const int TableRows = 60;
        private const int HistoryRows = 300;

        private readonly record struct FrameSample(DateTime Time, float Fps, float FrameTimeMs, float OnePercentLowFps);

        private readonly List<IPluginData> _extraEntries = new();
        private readonly List<(PluginSensor Sensor, Func<PerformanceMetrics, double> Selector, bool GpuTelemetry)> _metricSensors = new();
        private readonly List<(PluginText Sensor, Func<PerformanceMetrics, string> Selector)> _extraTextSensors = new();

        /// <summary>
        /// Initializes a new instance of the SensorManagementService.
        /// </summary>
        public SensorManagementService(PluginConfigurationService configuration)
        {
            _configuration = configuration;

            // Initialize performance sensors
            _fpsSensor = new PluginSensor(
                SensorConstants.FpsSensorId,
                SensorConstants.FpsSensorDisplayName,
                0,
                SensorConstants.FpsUnit
            );

            _onePercentLowFpsSensor = new PluginSensor(
                SensorConstants.OnePercentLowFpsSensorId,
                SensorConstants.OnePercentLowFpsSensorDisplayName,
                0,
                SensorConstants.FpsUnit
            );

            _zeroPointOnePercentLowSensor = new PluginSensor(
                SensorConstants.ZeroPointOnePercentLowSensorId,
                SensorConstants.ZeroPointOnePercentLowSensorDisplayName,
                0,
                SensorConstants.FpsUnit
            );

            _currentFrameTimeSensor = new PluginSensor(
                SensorConstants.CurrentFrameTimeSensorId,
                SensorConstants.CurrentFrameTimeSensorDisplayName,
                0,
                SensorConstants.FrameTimeUnit
            );

            _averageFpsSensor = new PluginSensor(
                SensorConstants.AverageFpsSensorId,
                SensorConstants.AverageFpsSensorDisplayName,
                0,
                SensorConstants.FpsUnit
            );

            _minFpsSensor = new PluginSensor(
                SensorConstants.MinFpsSensorId,
                SensorConstants.MinFpsSensorDisplayName,
                0,
                SensorConstants.FpsUnit
            );

            _maxFpsSensor = new PluginSensor(
                SensorConstants.MaxFpsSensorId,
                SensorConstants.MaxFpsSensorDisplayName,
                0,
                SensorConstants.FpsUnit
            );

            _presentedFpsSensor = new PluginSensor(
                SensorConstants.PresentedFpsSensorId,
                SensorConstants.PresentedFpsSensorDisplayName,
                0,
                SensorConstants.FpsUnit
            );

            _displayedFpsSensor = new PluginSensor(
                SensorConstants.DisplayedFpsSensorId,
                SensorConstants.DisplayedFpsSensorDisplayName,
                0,
                SensorConstants.FpsUnit
            );

            _gpuBusySensor = new PluginSensor(
                SensorConstants.GpuBusySensorId,
                SensorConstants.GpuBusySensorDisplayName,
                0,
                SensorConstants.FrameTimeUnit
            );

            _gpuWaitSensor = new PluginSensor(
                SensorConstants.GpuWaitSensorId,
                SensorConstants.GpuWaitSensorDisplayName,
                0,
                SensorConstants.FrameTimeUnit
            );

            _gpuTimeSensor = new PluginSensor(
                SensorConstants.GpuTimeSensorId,
                SensorConstants.GpuTimeSensorDisplayName,
                0,
                SensorConstants.FrameTimeUnit
            );

            _cpuBusySensor = new PluginSensor(
                SensorConstants.CpuBusySensorId,
                SensorConstants.CpuBusySensorDisplayName,
                0,
                SensorConstants.FrameTimeUnit
            );

            _cpuWaitSensor = new PluginSensor(
                SensorConstants.CpuWaitSensorId,
                SensorConstants.CpuWaitSensorDisplayName,
                0,
                SensorConstants.FrameTimeUnit
            );

            _displayLatencySensor = new PluginSensor(
                SensorConstants.DisplayLatencySensorId,
                SensorConstants.DisplayLatencySensorDisplayName,
                0,
                SensorConstants.FrameTimeUnit
            );

            _gpuLatencySensor = new PluginSensor(
                SensorConstants.GpuLatencySensorId,
                SensorConstants.GpuLatencySensorDisplayName,
                0,
                SensorConstants.FrameTimeUnit
            );

            _animationErrorSensor = new PluginSensor(
                SensorConstants.AnimationErrorSensorId,
                SensorConstants.AnimationErrorSensorDisplayName,
                0,
                SensorConstants.FrameTimeUnit
            );

            _droppedFramesSensor = new PluginSensor(
                SensorConstants.DroppedFramesSensorId,
                SensorConstants.DroppedFramesSensorDisplayName,
                0,
                SensorConstants.PercentUnit
            );

            _gpuUtilizationSensor = new PluginSensor(
                SensorConstants.GpuUtilizationSensorId,
                SensorConstants.GpuUtilizationSensorDisplayName,
                0,
                SensorConstants.PercentUnit
            );

            _gpuPowerSensor = new PluginSensor(
                SensorConstants.GpuPowerSensorId,
                SensorConstants.GpuPowerSensorDisplayName,
                0,
                SensorConstants.PowerUnit
            );

            _gpuTemperatureSensor = new PluginSensor(
                SensorConstants.GpuTemperatureSensorId,
                SensorConstants.GpuTemperatureSensorDisplayName,
                0,
                SensorConstants.TemperatureUnit
            );

            _gpuClockSensor = new PluginSensor(
                SensorConstants.GpuClockSensorId,
                SensorConstants.GpuClockSensorDisplayName,
                0,
                SensorConstants.ClockUnit
            );

            _gpuMemoryUsedSensor = new PluginSensor(
                SensorConstants.GpuMemoryUsedSensorId,
                SensorConstants.GpuMemoryUsedSensorDisplayName,
                0,
                SensorConstants.MemoryUnit
            );

            // Initialize text sensors
            _windowTitleSensor = new PluginText(
                SensorConstants.WindowTitleSensorId,
                SensorConstants.WindowTitleSensorDisplayName,
                SensorConstants.DefaultWindowTitle
            );

            _resolutionSensor = new PluginText(
                SensorConstants.ResolutionSensorId,
                SensorConstants.ResolutionSensorDisplayName,
                SensorConstants.DefaultResolution
            );

            _refreshRateSensor = new PluginSensor(
                SensorConstants.RefreshRateSensorId,
                SensorConstants.RefreshRateSensorDisplayName,
                0,
                SensorConstants.RefreshRateUnit
            );

            _gpuNameSensor = new PluginText(
                SensorConstants.GpuNameSensorId,
                SensorConstants.GpuNameSensorDisplayName,
                SensorConstants.DefaultGpuName
            );

            _graphicsApiSensor = new PluginText(
                SensorConstants.GraphicsApiSensorId,
                SensorConstants.GraphicsApiSensorDisplayName,
                "-"
            );

            _presentModeSensor = new PluginText(
                SensorConstants.PresentModeSensorId,
                SensorConstants.PresentModeSensorDisplayName,
                "-"
            );

            _displayModeSensor = new PluginText(
                SensorConstants.DisplayModeSensorId,
                SensorConstants.DisplayModeSensorDisplayName,
                "-"
            );

            _frameGenerationSensor = new PluginText(
                SensorConstants.FrameGenerationSensorId,
                SensorConstants.FrameGenerationSensorDisplayName,
                "-"
            );

            _syncIntervalSensor = new PluginText(
                SensorConstants.SyncIntervalSensorId,
                SensorConstants.SyncIntervalSensorDisplayName,
                "-"
            );

            _tearingSensor = new PluginText(
                SensorConstants.TearingSensorId,
                SensorConstants.TearingSensorDisplayName,
                "-"
            );

            _statusSensor = new PluginText(
                SensorConstants.StatusSensorId,
                SensorConstants.StatusSensorDisplayName,
                "Not started"
            );

            // InfoPanel 2.0-only entries: a frame-time graph drawn as a PNG and a rolling table.
            _frameTimeGraph = new PluginImage(SensorConstants.FrameTimeGraphSensorId, SensorConstants.FrameTimeGraphSensorDisplayName);
            _frameHistoryTable = new PluginTable(
                SensorConstants.FrameHistoryTableId,
                SensorConstants.FrameHistoryTableDisplayName,
                BuildFrameHistoryTable(),
                "0:72|1:64|2:104|3:72");
            // The same one-column shape as RustPanel.RTSS/FPS, so the widgets'
            // history role reads either family (and either API) alike.
            _frameTimeHistoryTable = new PluginTable(
                SensorConstants.FrameTimeHistoryTableId,
                SensorConstants.FrameTimeHistoryTableDisplayName,
                BuildFrameTimeHistoryTable(null),
                "0:72");

            AddMetricSensor(SensorConstants.ApplicationFpsSensorId, SensorConstants.ApplicationFpsSensorDisplayName, SensorConstants.FpsUnit, m => m.ApplicationFps);
            AddMetricSensor(SensorConstants.DisplayedFrameTimeSensorId, SensorConstants.DisplayedFrameTimeSensorDisplayName, SensorConstants.FrameTimeUnit, m => m.DisplayedFrameTimeMs);
            AddMetricSensor(SensorConstants.CpuTimeSensorId, SensorConstants.CpuTimeSensorDisplayName, SensorConstants.FrameTimeUnit, m => m.CpuTimeMs);
            AddMetricSensor(SensorConstants.GpuDurationSensorId, SensorConstants.GpuDurationSensorDisplayName, SensorConstants.FrameTimeUnit, m => m.GpuDurationMs);
            AddMetricSensor(SensorConstants.PresentToDisplayLatencySensorId, SensorConstants.PresentToDisplayLatencySensorDisplayName, SensorConstants.FrameTimeUnit, m => m.PresentToDisplayLatencyMs);
            AddMetricSensor(SensorConstants.DisplayedTimeSensorId, SensorConstants.DisplayedTimeSensorDisplayName, SensorConstants.FrameTimeUnit, m => m.DisplayedTimeMs);
            AddMetricSensor(SensorConstants.RenderLatencySensorId, SensorConstants.RenderLatencySensorDisplayName, SensorConstants.FrameTimeUnit, m => m.RenderLatencyMs);
            AddMetricSensor(SensorConstants.RenderStartLatencySensorId, SensorConstants.RenderStartLatencySensorDisplayName, SensorConstants.FrameTimeUnit, m => m.RenderStartLatencyMs);
            AddMetricSensor(SensorConstants.ReadyToDisplayLatencySensorId, SensorConstants.ReadyToDisplayLatencySensorDisplayName, SensorConstants.FrameTimeUnit, m => m.ReadyToDisplayLatencyMs);
            AddMetricSensor(SensorConstants.PresentApiSensorId, SensorConstants.PresentApiSensorDisplayName, SensorConstants.FrameTimeUnit, m => m.PresentApiMs);
            AddMetricSensor(SensorConstants.PcLatencySensorId, SensorConstants.PcLatencySensorDisplayName, SensorConstants.FrameTimeUnit, m => m.PcLatencyMs);
            AddMetricSensor(SensorConstants.BetweenSimStartSensorId, SensorConstants.BetweenSimStartSensorDisplayName, SensorConstants.FrameTimeUnit, m => m.BetweenSimulationStartMs);
            AddMetricSensor(SensorConstants.FlipDelaySensorId, SensorConstants.FlipDelaySensorDisplayName, SensorConstants.FrameTimeUnit, m => m.FlipDelayMs);

            if (_configuration.Current.AdvancedMode)
            {
                // Conditional metrics. These are only meaningful when the title emits the
                // matching PresentMon provider events or uses the relevant engine.
                AddMetricSensor(SensorConstants.VideoBusySensorId, SensorConstants.VideoBusySensorDisplayName, SensorConstants.FrameTimeUnit, m => m.VideoBusyMs);
                AddMetricSensor(SensorConstants.VideoDurationSensorId, SensorConstants.VideoDurationSensorDisplayName, SensorConstants.FrameTimeUnit, m => m.VideoDurationMs);
                AddMetricSensor(SensorConstants.ClickToPhotonSensorId, SensorConstants.ClickToPhotonSensorDisplayName, SensorConstants.FrameTimeUnit, m => m.ClickToPhotonLatencyMs);
                AddMetricSensor(SensorConstants.AllInputPhotonSensorId, SensorConstants.AllInputPhotonSensorDisplayName, SensorConstants.FrameTimeUnit, m => m.AllInputPhotonLatencyMs);
                AddMetricSensor(SensorConstants.InstrumentedInputTimeSensorId, SensorConstants.InstrumentedInputTimeSensorDisplayName, SensorConstants.FrameTimeUnit, m => m.InstrumentedInputTimeMs);
                AddMetricSensor(SensorConstants.InstrumentedLatencySensorId, SensorConstants.InstrumentedLatencySensorDisplayName, SensorConstants.FrameTimeUnit, m => m.InstrumentedLatencyMs);
                AddMetricSensor(SensorConstants.InstrumentedRenderLatencySensorId, SensorConstants.InstrumentedRenderLatencySensorDisplayName, SensorConstants.FrameTimeUnit, m => m.InstrumentedRenderLatencyMs);
                AddMetricSensor(SensorConstants.InstrumentedSleepSensorId, SensorConstants.InstrumentedSleepSensorDisplayName, SensorConstants.FrameTimeUnit, m => m.InstrumentedSleepMs);
                AddMetricSensor(SensorConstants.InstrumentedGpuLatencySensorId, SensorConstants.InstrumentedGpuLatencySensorDisplayName, SensorConstants.FrameTimeUnit, m => m.InstrumentedGpuLatencyMs);
                AddMetricSensor(SensorConstants.SinceInputSensorId, SensorConstants.SinceInputSensorDisplayName, SensorConstants.FrameTimeUnit, m => m.SinceInputMs);
                AddMetricSensor(SensorConstants.PsoCompileCountSensorId, SensorConstants.PsoCompileCountSensorDisplayName, SensorConstants.CountUnit, m => m.PsoCompileCount);
                AddMetricSensor(SensorConstants.PsoCompileTimeSensorId, SensorConstants.PsoCompileTimeSensorDisplayName, SensorConstants.FrameTimeUnit, m => m.PsoCompileTimeMs);
                AddMetricSensor(SensorConstants.PsoCompileBusySensorId, SensorConstants.PsoCompileBusySensorDisplayName, SensorConstants.PercentUnit, m => m.PsoCompileBusyPercent);
                AddMetricSensor(SensorConstants.AnimationTimeSensorId, SensorConstants.AnimationTimeSensorDisplayName, SensorConstants.FrameTimeUnit, m => m.AnimationTimeMs);
            }

            AddMetricSensor(SensorConstants.GpuCardPowerSensorId, SensorConstants.GpuCardPowerSensorDisplayName, SensorConstants.PowerUnit, m => m.GpuCardPowerWatts, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuPowerLimitSensorId, SensorConstants.GpuPowerLimitSensorDisplayName, SensorConstants.PowerUnit, m => m.GpuPowerLimitWatts, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuVoltageSensorId, SensorConstants.GpuVoltageSensorDisplayName, SensorConstants.VoltageUnit, m => m.GpuVoltageVolts, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuEffectiveClockSensorId, SensorConstants.GpuEffectiveClockSensorDisplayName, SensorConstants.ClockUnit, m => m.GpuEffectiveClockMhz, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuVrTemperatureSensorId, SensorConstants.GpuVrTemperatureSensorDisplayName, SensorConstants.TemperatureUnit, m => m.GpuVrTemperatureCelsius, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuFanSensorId, SensorConstants.GpuFanSensorDisplayName, SensorConstants.PercentUnit, m => m.GpuFanPercent, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuFanRpmSensorId, SensorConstants.GpuFanRpmSensorDisplayName, SensorConstants.RpmUnit, m => m.GpuFanRpm, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuRenderUtilizationSensorId, SensorConstants.GpuRenderUtilizationSensorDisplayName, SensorConstants.PercentUnit, m => m.GpuRenderComputeUtilizationPercent, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuMediaUtilizationSensorId, SensorConstants.GpuMediaUtilizationSensorDisplayName, SensorConstants.PercentUnit, m => m.GpuMediaUtilizationPercent, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuMemoryPowerSensorId, SensorConstants.GpuMemoryPowerSensorDisplayName, SensorConstants.PowerUnit, m => m.GpuMemoryPowerWatts, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuMemoryVoltageSensorId, SensorConstants.GpuMemoryVoltageSensorDisplayName, SensorConstants.VoltageUnit, m => m.GpuMemoryVoltageVolts, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuMemoryClockSensorId, SensorConstants.GpuMemoryClockSensorDisplayName, SensorConstants.ClockUnit, m => m.GpuMemoryClockMhz, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuMemoryEffectiveClockSensorId, SensorConstants.GpuMemoryEffectiveClockSensorDisplayName, SensorConstants.ClockUnit, m => m.GpuMemoryEffectiveClockMhz, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuMemoryEffectiveBandwidthSensorId, SensorConstants.GpuMemoryEffectiveBandwidthSensorDisplayName, SensorConstants.BandwidthUnit, m => m.GpuMemoryEffectiveBandwidthGbps, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuMemoryTemperatureSensorId, SensorConstants.GpuMemoryTemperatureSensorDisplayName, SensorConstants.TemperatureUnit, m => m.GpuMemoryTemperatureCelsius, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuMemoryUtilizationSensorId, SensorConstants.GpuMemoryUtilizationSensorDisplayName, SensorConstants.PercentUnit, m => m.GpuMemoryUtilizationPercent, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuMemoryTotalSensorId, SensorConstants.GpuMemoryTotalSensorDisplayName, SensorConstants.MemoryUnit, m => m.GpuMemoryTotalMb, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuMemoryMaxBandwidthSensorId, SensorConstants.GpuMemoryMaxBandwidthSensorDisplayName, SensorConstants.BandwidthUnit, m => m.GpuMemoryMaxBandwidthGbps, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuMemoryWriteBandwidthSensorId, SensorConstants.GpuMemoryWriteBandwidthSensorDisplayName, SensorConstants.BandwidthUnit, m => m.GpuMemoryWriteBandwidthGbps, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuMemoryReadBandwidthSensorId, SensorConstants.GpuMemoryReadBandwidthSensorDisplayName, SensorConstants.BandwidthUnit, m => m.GpuMemoryReadBandwidthGbps, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuOvervoltageSensorId, SensorConstants.GpuOvervoltageSensorDisplayName, SensorConstants.PercentUnit, m => m.GpuOvervoltagePercent, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuTemperaturePercentSensorId, SensorConstants.GpuTemperaturePercentSensorDisplayName, SensorConstants.PercentUnit, m => m.GpuTemperaturePercent, gpuTelemetry: true);
            AddMetricSensor(SensorConstants.GpuPowerPercentSensorId, SensorConstants.GpuPowerPercentSensorDisplayName, SensorConstants.PercentUnit, m => m.GpuPowerPercent, gpuTelemetry: true);

            AddTextSensor(SensorConstants.PresentFlagsSensorId, SensorConstants.PresentFlagsSensorDisplayName, m => m.PresentFlags);
            AddTextSensor(SensorConstants.GpuLimitSensorId, SensorConstants.GpuLimitSensorDisplayName, m => m.GpuLimit);

            Log.Debug("Sensor management service initialized with all sensors");
        }

        private void AddMetricSensor(string id, string displayName, string unit, Func<PerformanceMetrics, double> selector, bool gpuTelemetry = false)
        {
            // A metric starts unavailable: InfoPanel 2.0 shows "-" until the first frame.
            var sensor = new PluginSensor(id, displayName, float.NaN, unit);
            _extraEntries.Add(sensor);
            _metricSensors.Add((sensor, selector, gpuTelemetry));
        }

        private void AddTextSensor(string id, string displayName, Func<PerformanceMetrics, string> selector)
        {
            var sensor = new PluginText(id, displayName, "-");
            _extraEntries.Add(sensor);
            _extraTextSensors.Add((sensor, selector));
        }

        /// <summary>
        /// Creates and registers all sensors with the provided container.
        /// </summary>
        /// <param name="containers">List of plugin containers to add sensors to.</param>
        public void CreateAndRegisterSensors(List<IPluginContainer> containers)
        {
            var container = new PluginContainer("FPS");

            // Add all sensors to the container
            container.Entries.Add(_fpsSensor);
            container.Entries.Add(_onePercentLowFpsSensor);
            container.Entries.Add(_zeroPointOnePercentLowSensor);
            container.Entries.Add(_currentFrameTimeSensor);
            container.Entries.Add(_averageFpsSensor);
            container.Entries.Add(_minFpsSensor);
            container.Entries.Add(_maxFpsSensor);
            container.Entries.Add(_presentedFpsSensor);
            container.Entries.Add(_displayedFpsSensor);
            container.Entries.Add(_gpuBusySensor);
            container.Entries.Add(_gpuWaitSensor);
            container.Entries.Add(_gpuTimeSensor);
            container.Entries.Add(_cpuBusySensor);
            container.Entries.Add(_cpuWaitSensor);
            container.Entries.Add(_displayLatencySensor);
            container.Entries.Add(_gpuLatencySensor);
            container.Entries.Add(_animationErrorSensor);
            container.Entries.Add(_droppedFramesSensor);
            container.Entries.Add(_gpuUtilizationSensor);
            container.Entries.Add(_gpuPowerSensor);
            container.Entries.Add(_gpuTemperatureSensor);
            container.Entries.Add(_gpuClockSensor);
            container.Entries.Add(_gpuMemoryUsedSensor);
            container.Entries.Add(_windowTitleSensor);
            container.Entries.Add(_resolutionSensor);
            container.Entries.Add(_refreshRateSensor);
            container.Entries.Add(_gpuNameSensor);
            container.Entries.Add(_graphicsApiSensor);
            container.Entries.Add(_presentModeSensor);
            container.Entries.Add(_displayModeSensor);
            container.Entries.Add(_frameGenerationSensor);
            container.Entries.Add(_syncIntervalSensor);
            container.Entries.Add(_tearingSensor);
            container.Entries.Add(_statusSensor);

            foreach (var entry in _extraEntries)
                container.Entries.Add(entry);

            container.Entries.Add(_frameTimeGraph);
            container.Entries.Add(_frameHistoryTable);
            container.Entries.Add(_frameTimeHistoryTable);

            containers.Add(container);

            Log.Debug($"Registered {container.Entries.Count} sensors in FPS container");
        }

        /// <summary>
        /// Updates all sensors with the current monitoring state.
        /// </summary>
        /// <param name="state">Current monitoring state containing all metrics.</param>
        public void UpdateSensors(MonitoringState state)
        {
            try
            {
                UpdatePerformanceSensors(state.Performance);

                if (!string.IsNullOrWhiteSpace(state.Status))
                    _statusSensor.Value = state.Status;

                // Update window information
                if (state.Window.IsValid && state.IsMonitoring)
                {
                    _windowTitleSensor.Value = !string.IsNullOrWhiteSpace(state.Window.WindowTitle)
                        ? state.Window.WindowTitle
                        : "Untitled";
                }
                else
                {
                    _windowTitleSensor.Value = _configuration.Current.NoCaptureText;
                }

                // Update system information (always available)
                _resolutionSensor.Value = state.System.Resolution;
                _refreshRateSensor.Value = state.System.RefreshRate;
                _gpuNameSensor.Value = state.System.GpuName;

                Log.Debug($"Sensors updated - FPS: {_fpsSensor.Value}, " +
                                $"Frame Time: {_currentFrameTimeSensor.Value}ms, " +
                                $"1% Low: {_onePercentLowFpsSensor.Value}, " +
                                $"Title: {_windowTitleSensor.Value}, " +
                                $"Resolution: {_resolutionSensor.Value}, " +
                                $"Refresh: {_refreshRateSensor.Value}Hz");
            }
            catch (Exception ex)
            {
                Log.Debug($"Error updating sensors: {ex}");
            }
        }

        /// <summary>
        /// Resets all sensors to their default values.
        /// </summary>
        public void ResetSensors()
        {
            try
            {
                // Numbers the plugin can't read are NaN: InfoPanel 2.0 shows them as unavailable.
                SetUnavailable(
                    _fpsSensor, _onePercentLowFpsSensor, _zeroPointOnePercentLowSensor,
                    _currentFrameTimeSensor, _averageFpsSensor, _minFpsSensor, _maxFpsSensor,
                    _presentedFpsSensor, _displayedFpsSensor, _gpuBusySensor, _gpuWaitSensor,
                    _gpuTimeSensor, _cpuBusySensor, _cpuWaitSensor, _displayLatencySensor,
                    _gpuLatencySensor, _animationErrorSensor, _droppedFramesSensor,
                    _gpuUtilizationSensor, _gpuPowerSensor, _gpuTemperatureSensor, _gpuClockSensor,
                    _gpuMemoryUsedSensor, _refreshRateSensor);

                // Reset information sensors to defaults
                _windowTitleSensor.Value = _configuration.Current.NoCaptureText;
                _resolutionSensor.Value = SensorConstants.DefaultResolution;
                _gpuNameSensor.Value = SensorConstants.DefaultGpuName;
                _graphicsApiSensor.Value = "-";
                _presentModeSensor.Value = "-";
                _displayModeSensor.Value = "-";
                _frameGenerationSensor.Value = "-";
                _syncIntervalSensor.Value = "-";
                _tearingSensor.Value = "-";
                _statusSensor.Value = "Not started";

                foreach (var (sensor, _, _) in _metricSensors)
                    sensor.Value = float.NaN;
                foreach (var (sensor, _) in _extraTextSensors)
                    sensor.Value = "-";

                ClearFrameVisuals();

                Log.Debug("All sensors reset to default values");
            }
            catch (Exception ex)
            {
                Log.Debug($"Error resetting sensors: {ex}");
            }
        }

        /// <summary>
        /// Updates only the performance sensors with new metrics.
        /// </summary>
        /// <param name="metrics">Performance metrics to apply.</param>
        public void UpdatePerformanceSensors(PerformanceMetrics metrics)
        {
            try
            {
                // Text/status values are valid even when there is no frame data yet.
                if (!string.IsNullOrWhiteSpace(metrics.Status))
                    _statusSensor.Value = metrics.Status;
                if (!string.IsNullOrWhiteSpace(metrics.GpuName))
                    _gpuNameSensor.Value = metrics.GpuName;
                if (!string.IsNullOrWhiteSpace(metrics.GraphicsApi))
                    _graphicsApiSensor.Value = metrics.GraphicsApi;
                if (!string.IsNullOrWhiteSpace(metrics.PresentMode))
                    _presentModeSensor.Value = metrics.PresentMode;
                if (!string.IsNullOrWhiteSpace(metrics.DisplayMode))
                    _displayModeSensor.Value = metrics.DisplayMode;
                if (!string.IsNullOrWhiteSpace(metrics.FrameGeneration))
                    _frameGenerationSensor.Value = metrics.FrameGeneration;
                if (!string.IsNullOrWhiteSpace(metrics.SyncInterval))
                    _syncIntervalSensor.Value = metrics.SyncInterval;
                if (!string.IsNullOrWhiteSpace(metrics.AllowsTearing))
                    _tearingSensor.Value = metrics.AllowsTearing;

                bool gpuTelemetry = metrics.GpuTelemetryAvailable;

                if (metrics.IsValid)
                {
                    _fpsSensor.Value = metrics.Fps;
                    _currentFrameTimeSensor.Value = metrics.FrameTime;
                    _onePercentLowFpsSensor.Value = metrics.OnePercentLowFps;
                    _zeroPointOnePercentLowSensor.Value = metrics.ZeroPointOnePercentLowFps;
                    _averageFpsSensor.Value = metrics.AverageFps;
                    _minFpsSensor.Value = metrics.MinFps;
                    _maxFpsSensor.Value = metrics.MaxFps;
                    _presentedFpsSensor.Value = metrics.PresentedFps;
                    _displayedFpsSensor.Value = metrics.DisplayedFps;
                    _gpuBusySensor.Value = metrics.GpuBusyMs;
                    _gpuWaitSensor.Value = metrics.GpuWaitMs;
                    _gpuTimeSensor.Value = metrics.GpuTimeMs;
                    _cpuBusySensor.Value = metrics.CpuBusyMs;
                    _cpuWaitSensor.Value = metrics.CpuWaitMs;
                    _displayLatencySensor.Value = metrics.DisplayLatencyMs;
                    _gpuLatencySensor.Value = metrics.GpuLatencyMs;
                    _animationErrorSensor.Value = metrics.AnimationErrorMs;
                    _droppedFramesSensor.Value = metrics.DroppedFramesPercent;
                    _gpuUtilizationSensor.Value = gpuTelemetry ? metrics.GpuUtilizationPercent : float.NaN;
                    _gpuPowerSensor.Value = gpuTelemetry ? metrics.GpuPowerWatts : float.NaN;
                    _gpuTemperatureSensor.Value = gpuTelemetry ? metrics.GpuTemperatureCelsius : float.NaN;
                    _gpuClockSensor.Value = gpuTelemetry ? metrics.GpuClockMhz : float.NaN;
                    _gpuMemoryUsedSensor.Value = gpuTelemetry ? metrics.GpuMemoryUsedMb : float.NaN;

                    foreach (var (sensor, selector, isGpuTelemetry) in _metricSensors)
                        sensor.Value = isGpuTelemetry && !gpuTelemetry ? float.NaN : (float)selector(metrics);
                    foreach (var (sensor, selector) in _extraTextSensors)
                        sensor.Value = selector(metrics);

                    AppendFrameSample(metrics);

                    Log.Debug($"Performance sensors updated - FPS: {metrics.Fps:F1}, " +
                                    $"Frame Time: {metrics.FrameTime:F2}ms, " +
                                    $"1% Low: {metrics.OnePercentLowFps:F1}");
                }
                else
                {
                    SetUnavailable(
                        _fpsSensor, _currentFrameTimeSensor, _onePercentLowFpsSensor,
                        _zeroPointOnePercentLowSensor, _averageFpsSensor, _minFpsSensor, _maxFpsSensor,
                        _presentedFpsSensor, _displayedFpsSensor, _gpuBusySensor, _gpuWaitSensor,
                        _gpuTimeSensor, _cpuBusySensor, _cpuWaitSensor, _displayLatencySensor,
                        _gpuLatencySensor, _animationErrorSensor, _droppedFramesSensor,
                        _gpuUtilizationSensor, _gpuPowerSensor, _gpuTemperatureSensor, _gpuClockSensor,
                        _gpuMemoryUsedSensor);

                    foreach (var (sensor, _, _) in _metricSensors)
                        sensor.Value = float.NaN;
                    foreach (var (sensor, _) in _extraTextSensors)
                        sensor.Value = "-";

                    ClearFrameVisuals();
                }
            }
            catch (Exception ex)
            {
                Log.Debug($"Error updating performance sensors: {ex}");
            }
        }

        private static void SetUnavailable(params PluginSensor[] sensors)
        {
            foreach (var sensor in sensors)
                sensor.Value = float.NaN;
        }

        /// <summary>
        /// Keeps one sample per published second for the graph and the table. The engine can
        /// call the update twice for the same snapshot, so a repeated reference is ignored.
        /// </summary>
        private void AppendFrameSample(PerformanceMetrics metrics)
        {
            float[] frameTimes;
            lock (_sampleLock)
            {
                // The update and the poll loop can hand over the same snapshot at once.
                if (ReferenceEquals(_lastSampledMetrics, metrics))
                    return;

                _lastSampledMetrics = metrics;

                _samples.Enqueue(new FrameSample(DateTime.Now, metrics.Fps, metrics.FrameTime, metrics.OnePercentLowFps));
                while (_samples.Count > GraphSamples)
                    _samples.Dequeue();

                frameTimes = _samples.Select(sample => sample.FrameTimeMs).ToArray();
                _visualsCleared = false;
            }

            // InfoPanel 2.0 draws the picture as an image sensor; 1.x had no such entry.
            byte[]? png = FrameTimeGraphRenderer.Render(frameTimes);
            if (png != null)
                _frameTimeGraph.SetImage(png);

            _frameHistoryTable.Value = BuildFrameHistoryTable();
            _frameTimeHistoryTable.Value = BuildFrameTimeHistoryTable(metrics.RecentFrameTimes);
        }

        private void ClearFrameVisuals()
        {
            lock (_sampleLock)
            {
                if (_visualsCleared)
                    return;

                _samples.Clear();
                _lastSampledMetrics = null;
                _visualsCleared = true;
            }

            _frameTimeGraph.Clear();
            _frameHistoryTable.Value = BuildFrameHistoryTable();
            _frameTimeHistoryTable.Value = BuildFrameTimeHistoryTable(null);
        }

        private DataTable BuildFrameHistoryTable()
        {
            var table = new DataTable();
            table.Columns.Add("Time", typeof(PluginText));
            table.Columns.Add("FPS", typeof(PluginSensor));
            table.Columns.Add("Frame Time", typeof(PluginSensor));
            table.Columns.Add("1% Low", typeof(PluginSensor));

            FrameSample[] samples;
            lock (_sampleLock)
            {
                samples = _samples.Count > TableRows
                    ? _samples.Skip(_samples.Count - TableRows).ToArray()
                    : _samples.ToArray();
            }

            foreach (FrameSample sample in samples)
            {
                DataRow row = table.NewRow();
                row[0] = new PluginText("time", sample.Time.ToString("HH:mm:ss"));
                row[1] = new PluginSensor("fps", sample.Fps, "FPS");
                row[2] = new PluginSensor("frametime", sample.FrameTimeMs, "ms");
                row[3] = new PluginSensor("low", sample.OnePercentLowFps, "FPS");
                table.Rows.Add(row);
            }

            return table;
        }

        /// <summary>
        /// One frame time per row, oldest first, in a single <c>ms</c> column:
        /// the <c>frametime-history</c> shape the widgets read. The backend's
        /// per-frame ring is used when it has one; a backend that only keeps
        /// the per-second samples falls back to those.
        /// </summary>
        private DataTable BuildFrameTimeHistoryTable(float[]? recentFrameTimes)
        {
            var table = new DataTable();
            table.Columns.Add("ms", typeof(PluginSensor));

            float[] frameTimes;
            if (recentFrameTimes is { Length: > 0 })
            {
                frameTimes = recentFrameTimes.Length > HistoryRows
                    ? recentFrameTimes.Skip(recentFrameTimes.Length - HistoryRows).ToArray()
                    : recentFrameTimes;
            }
            else
            {
                lock (_sampleLock)
                {
                    frameTimes = _samples.Select(sample => sample.FrameTimeMs).ToArray();
                }
            }

            foreach (float frameTime in frameTimes)
            {
                if (!float.IsFinite(frameTime) || frameTime <= 0)
                    continue;

                DataRow row = table.NewRow();
                row[0] = new PluginSensor("frametime", frameTime, "ms");
                table.Rows.Add(row);
            }

            return table;
        }

        /// <summary>
        /// Updates only the window information sensor.
        /// </summary>
        /// <param name="windowInfo">Window information to apply.</param>
        public void UpdateWindowSensor(WindowInformation windowInfo)
        {
            try
            {
                if (windowInfo.IsValid)
                {
                    _windowTitleSensor.Value = !string.IsNullOrWhiteSpace(windowInfo.WindowTitle)
                        ? windowInfo.WindowTitle
                        : "Untitled";
                }
                else
                {
                    _windowTitleSensor.Value = _configuration.Current.NoCaptureText;
                }

                Log.Debug($"Window sensor updated - Title: {_windowTitleSensor.Value}");
            }
            catch (Exception ex)
            {
                Log.Debug($"Error updating window sensor: {ex}");
            }
        }

        /// <summary>
        /// Updates only the system information sensors.
        /// </summary>
        /// <param name="systemInfo">System information to apply.</param>
        public void UpdateSystemSensors(SystemInformation systemInfo)
        {
            try
            {
                _resolutionSensor.Value = systemInfo.Resolution;
                _refreshRateSensor.Value = systemInfo.RefreshRate;
                _gpuNameSensor.Value = systemInfo.GpuName;

                Log.Debug($"System sensors updated - Resolution: {systemInfo.Resolution}, " +
                                $"Refresh: {systemInfo.RefreshRate}Hz, GPU: {systemInfo.GpuName}");
            }
            catch (Exception ex)
            {
                Log.Debug($"Error updating system sensors: {ex}");
            }
        }

        /// <summary>
        /// Gets the current values of all sensors for debugging purposes.
        /// </summary>
        /// <returns>A dictionary containing sensor IDs and their current values.</returns>
        public Dictionary<string, object> GetSensorValues()
        {
            return new Dictionary<string, object>
            {
                [SensorConstants.FpsSensorId] = _fpsSensor.Value,
                [SensorConstants.OnePercentLowFpsSensorId] = _onePercentLowFpsSensor.Value,
                [SensorConstants.ZeroPointOnePercentLowSensorId] = _zeroPointOnePercentLowSensor.Value,
                [SensorConstants.CurrentFrameTimeSensorId] = _currentFrameTimeSensor.Value,
                [SensorConstants.AverageFpsSensorId] = _averageFpsSensor.Value,
                [SensorConstants.MinFpsSensorId] = _minFpsSensor.Value,
                [SensorConstants.MaxFpsSensorId] = _maxFpsSensor.Value,
                [SensorConstants.PresentedFpsSensorId] = _presentedFpsSensor.Value,
                [SensorConstants.DisplayedFpsSensorId] = _displayedFpsSensor.Value,
                [SensorConstants.GpuBusySensorId] = _gpuBusySensor.Value,
                [SensorConstants.GpuWaitSensorId] = _gpuWaitSensor.Value,
                [SensorConstants.GpuTimeSensorId] = _gpuTimeSensor.Value,
                [SensorConstants.CpuBusySensorId] = _cpuBusySensor.Value,
                [SensorConstants.CpuWaitSensorId] = _cpuWaitSensor.Value,
                [SensorConstants.DisplayLatencySensorId] = _displayLatencySensor.Value,
                [SensorConstants.GpuLatencySensorId] = _gpuLatencySensor.Value,
                [SensorConstants.AnimationErrorSensorId] = _animationErrorSensor.Value,
                [SensorConstants.DroppedFramesSensorId] = _droppedFramesSensor.Value,
                [SensorConstants.GpuUtilizationSensorId] = _gpuUtilizationSensor.Value,
                [SensorConstants.GpuPowerSensorId] = _gpuPowerSensor.Value,
                [SensorConstants.GpuTemperatureSensorId] = _gpuTemperatureSensor.Value,
                [SensorConstants.GpuClockSensorId] = _gpuClockSensor.Value,
                [SensorConstants.GpuMemoryUsedSensorId] = _gpuMemoryUsedSensor.Value,
                [SensorConstants.WindowTitleSensorId] = _windowTitleSensor.Value,
                [SensorConstants.ResolutionSensorId] = _resolutionSensor.Value,
                [SensorConstants.RefreshRateSensorId] = _refreshRateSensor.Value,
                [SensorConstants.GpuNameSensorId] = _gpuNameSensor.Value,
                [SensorConstants.GraphicsApiSensorId] = _graphicsApiSensor.Value,
                [SensorConstants.PresentModeSensorId] = _presentModeSensor.Value,
                [SensorConstants.DisplayModeSensorId] = _displayModeSensor.Value,
                [SensorConstants.FrameGenerationSensorId] = _frameGenerationSensor.Value,
                [SensorConstants.SyncIntervalSensorId] = _syncIntervalSensor.Value,
                [SensorConstants.TearingSensorId] = _tearingSensor.Value,
                [SensorConstants.StatusSensorId] = _statusSensor.Value,
            };
        }
    }
}
