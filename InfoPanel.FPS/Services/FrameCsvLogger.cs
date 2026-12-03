using System.Globalization;
using System.Text;
using InfoPanel.FPS.Configuration;
using InfoPanel.FPS.Native;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Optional per-frame CSV writer. Emits one row for every PresentMon frame with the
    /// frame metrics and the latest hardware telemetry snapshot, mirroring PresentMon's
    /// CSV output. Disabled unless EnableCsvLog is set in the plugin ini.
    /// </summary>
    public sealed class FrameCsvLogger : IDisposable
    {
        public const string DefaultFileName = PluginConfiguration.DefaultCsvLogPath;

        private static readonly string[] FrameColumns =
        {
            "timestamp",
            "process_id",
            "frame_id",
            "time_in_seconds",
            "present_start_ms",
            "cpu_start_ms",
            "present_qpc",
            "cpu_start_qpc",
            "display_qpc",
            "ms_between_presents",
            "ms_in_present_api",
            "ms_cpu_busy",
            "ms_cpu_wait",
            "ms_cpu_time",
            "ms_gpu_latency",
            "ms_gpu_busy",
            "ms_gpu_wait",
            "ms_gpu_time",
            "ms_gpu_duration",
            "ms_video_duration",
            "ms_video_busy",
            "ms_display_latency",
            "ms_until_displayed",
            "ms_displayed_time",
            "ms_between_display_change",
            "ms_until_render_start",
            "ms_until_render_complete",
            "ms_ready_time_to_display_latency",
            "ms_animation_error",
            "ms_animation_time",
            "ms_pc_latency",
            "ms_click_to_photon_latency",
            "ms_all_input_photon_latency",
            "ms_since_input",
            "ms_instrumented_input_time",
            "ms_instrumented_latency",
            "ms_instrumented_render_latency",
            "ms_instrumented_sleep",
            "ms_instrumented_gpu_latency",
            "ms_between_sim_starts",
            "ms_flip_delay",
            "pso_compile_count",
            "ms_pso_compile_time",
            "pso_compile_busy_percent",
            "present_mode",
            "frame_type",
            "sync_interval",
            "present_flags",
            "runtime",
            "allows_tearing",
            "is_displayed",
            "is_dropped",
            "present_id",
            "vidpn_source_id",
            "vidpn_layer_index",
            "thread_id",
            "app_frame_id",
            "pcl_frame_id",
            "swap_chain_address",
            "gpu_power_w",
            "gpu_card_power_w",
            "gpu_power_limit_w",
            "gpu_voltage_v",
            "gpu_temperature_c",
            "gpu_vr_temperature_c",
            "gpu_clock_mhz",
            "gpu_effective_clock_mhz",
            "gpu_utilization_percent",
            "gpu_render_compute_utilization_percent",
            "gpu_media_utilization_percent",
            "gpu_fan_rpm",
            "gpu_fan_percent",
            "gpu_power_percent",
            "gpu_temperature_percent",
            "gpu_overvoltage_percent",
            "gpu_memory_used_mb",
            "gpu_memory_size_mb",
            "gpu_memory_utilization_percent",
            "gpu_memory_power_w",
            "gpu_memory_voltage_v",
            "gpu_memory_clock_mhz",
            "gpu_memory_effective_clock_mhz",
            "gpu_memory_effective_bandwidth_gbps",
            "gpu_memory_temperature_c",
            "gpu_memory_max_bandwidth_bps",
            "gpu_memory_write_bandwidth_bps",
            "gpu_memory_read_bandwidth_bps",
            "gpu_power_limited",
            "gpu_temperature_limited",
            "gpu_current_limited",
            "gpu_voltage_limited",
            "gpu_utilization_limited",
            "gpu_memory_power_limited",
            "gpu_memory_temperature_limited",
            "gpu_memory_current_limited",
            "gpu_memory_voltage_limited",
            "gpu_memory_utilization_limited",
            "gpu_available",
        };

        private readonly object _gate = new();
        private readonly StringBuilder _line = new(4096);

        private StreamWriter? _writer;
        private string? _currentPath;
        private long _rowsSinceFlush;
        private DateTime _lastFlushUtc = DateTime.UtcNow;
        private bool _reportedFailure;

        public string? CurrentPath
        {
            get
            {
                lock (_gate)
                {
                    return _currentPath;
                }
            }
        }

        /// <summary>
        /// Applies the current configuration. Reopens the file when the target path changes.
        /// </summary>
        public void Configure(bool enabled, string? configuredPath, string pluginDirectory)
        {
            string? path = enabled ? ResolvePath(configuredPath, pluginDirectory) : null;

            lock (_gate)
            {
                if (!enabled)
                {
                    CloseWriter();
                    return;
                }

                if (_writer != null && string.Equals(_currentPath, path, StringComparison.OrdinalIgnoreCase))
                    return;

                CloseWriter();

                try
                {
                    string? directory = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(directory))
                        Directory.CreateDirectory(directory);

                    bool needsHeader = !File.Exists(path) || new FileInfo(path).Length == 0;
                    var stream = new FileStream(path!, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = false };
                    _currentPath = path;

                    if (needsHeader)
                        _writer.WriteLine(string.Join(",", FrameColumns));

                    _reportedFailure = false;
                    PluginDebugLog.Write($"CSV log enabled: {path}");
                }
                catch (Exception ex)
                {
                    _writer = null;
                    _currentPath = null;
                    if (!_reportedFailure)
                    {
                        _reportedFailure = true;
                        PluginDebugLog.Write($"CSV log open failed: {ex.Message}");
                        Console.WriteLine($"FrameCsvLogger: cannot open '{path}': {ex.Message}");
                    }
                }
            }
        }

        public void Write(in IpmFrameMetrics frame, in IpmTelemetry telemetry)
        {
            lock (_gate)
            {
                if (_writer == null)
                    return;

                try
                {
                    AppendFrame(frame);
                    AppendTelemetry(telemetry);
                    _writer.WriteLine(_line.ToString());
                    _rowsSinceFlush++;

                    DateTime now = DateTime.UtcNow;
                    if (_rowsSinceFlush >= 256 || (now - _lastFlushUtc).TotalSeconds >= 1)
                    {
                        _writer.Flush();
                        _rowsSinceFlush = 0;
                        _lastFlushUtc = now;
                    }
                }
                catch (Exception ex)
                {
                    if (!_reportedFailure)
                    {
                        _reportedFailure = true;
                        PluginDebugLog.Write($"CSV log write failed: {ex.Message}");
                        Console.WriteLine($"FrameCsvLogger: write failed: {ex.Message}");
                    }

                    CloseWriter();
                }
            }
        }

        public void Flush()
        {
            lock (_gate)
            {
                try { _writer?.Flush(); } catch { }
            }
        }

        private void AppendFrame(in IpmFrameMetrics f)
        {
            _line.Clear();
            AppendText(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));

            AppendInt(f.process_id);
            AppendInt(f.frame_id);
            AppendUInt(f.time_in_seconds);
            AppendDouble(f.present_start_ms);
            AppendDouble(f.cpu_start_ms);
            AppendUInt(f.present_qpc);
            AppendUInt(f.cpu_start_qpc);
            AppendUInt(f.display_qpc);

            AppendDouble(f.ms_between_presents);
            AppendDouble(f.ms_in_present_api);
            AppendDouble(f.ms_cpu_busy);
            AppendDouble(f.ms_cpu_wait);
            AppendDouble(f.ms_cpu_time);
            AppendDouble(f.ms_gpu_latency);
            AppendDouble(f.ms_gpu_busy);
            AppendDouble(f.ms_gpu_wait);
            AppendDouble(f.ms_gpu_time);
            AppendDouble(f.ms_gpu_duration);
            AppendDouble(f.ms_video_duration);
            AppendDouble(f.ms_video_busy);
            AppendDouble(f.ms_display_latency);
            AppendDouble(f.ms_until_displayed);
            AppendDouble(f.ms_displayed_time);
            AppendDouble(f.ms_between_display_change);
            AppendDouble(f.ms_until_render_start);
            AppendDouble(f.ms_until_render_complete);
            AppendDouble(f.ms_ready_time_to_display_latency);
            AppendDouble(f.ms_animation_error);
            AppendDouble(f.ms_animation_time);
            AppendDouble(f.ms_pc_latency);
            AppendDouble(f.ms_click_to_photon_latency);
            AppendDouble(f.ms_all_input_photon_latency);
            AppendDouble(f.ms_since_input);
            AppendDouble(f.ms_instrumented_input_time);
            AppendDouble(f.ms_instrumented_latency);
            AppendDouble(f.ms_instrumented_render_latency);
            AppendDouble(f.ms_instrumented_sleep);
            AppendDouble(f.ms_instrumented_gpu_latency);
            AppendDouble(f.ms_between_sim_starts);
            AppendDouble(f.ms_flip_delay);
            AppendUInt(f.pso_compile_count);
            AppendDouble(f.ms_pso_compile_time);
            AppendDouble(f.pso_compile_busy_percent);

            AppendInt(f.present_mode);
            AppendInt(f.frame_type);
            AppendInt(f.sync_interval);
            AppendUInt(f.present_flags);
            AppendInt(f.runtime);
            AppendInt(f.allows_tearing);
            AppendInt(f.is_displayed);
            AppendInt(f.is_dropped);
            AppendUInt(f.present_id);
            AppendUInt(f.vidpn_source_id);
            AppendInt(f.vidpn_layer_index);
            AppendInt(f.thread_id);
            AppendInt(f.app_frame_id);
            AppendInt(f.pcl_frame_id);
            AppendUInt(f.swap_chain_address);
        }

        private void AppendTelemetry(in IpmTelemetry t)
        {
            AppendDouble(t.gpu_power_w);
            AppendDouble(t.gpu_card_power_w);
            AppendDouble(t.gpu_power_limit_w);
            AppendDouble(t.gpu_voltage_v);
            AppendDouble(t.gpu_temperature_c);
            AppendDouble(t.gpu_vr_temperature_c);
            AppendDouble(t.gpu_clock_mhz);
            AppendDouble(t.gpu_effective_clock_mhz);
            AppendDouble(t.gpu_utilization_percent);
            AppendDouble(t.gpu_render_compute_utilization_percent);
            AppendDouble(t.gpu_media_utilization_percent);
            AppendDouble(t.gpu_fan_rpm);
            AppendDouble(t.gpu_fan_percent);
            AppendDouble(t.gpu_power_percent);
            AppendDouble(t.gpu_temperature_percent);
            AppendDouble(t.gpu_overvoltage_percent);
            AppendDouble(t.gpu_memory_used_mb);
            AppendDouble(t.gpu_memory_size_mb);
            AppendDouble(t.gpu_memory_utilization_percent);
            AppendDouble(t.gpu_memory_power_w);
            AppendDouble(t.gpu_memory_voltage_v);
            AppendDouble(t.gpu_memory_clock_mhz);
            AppendDouble(t.gpu_memory_effective_clock_mhz);
            AppendDouble(t.gpu_memory_effective_bandwidth_gbps);
            AppendDouble(t.gpu_memory_temperature_c);
            AppendDouble(t.gpu_memory_max_bandwidth_bps);
            AppendDouble(t.gpu_memory_write_bandwidth_bps);
            AppendDouble(t.gpu_memory_read_bandwidth_bps);
            AppendInt(t.gpu_power_limited);
            AppendInt(t.gpu_temperature_limited);
            AppendInt(t.gpu_current_limited);
            AppendInt(t.gpu_voltage_limited);
            AppendInt(t.gpu_utilization_limited);
            AppendInt(t.gpu_memory_power_limited);
            AppendInt(t.gpu_memory_temperature_limited);
            AppendInt(t.gpu_memory_current_limited);
            AppendInt(t.gpu_memory_voltage_limited);
            AppendInt(t.gpu_memory_utilization_limited);
            AppendInt(t.gpu_available);
        }

        private void AppendText(string value)
        {
            if (_line.Length > 0)
                _line.Append(',');
            _line.Append(value);
        }

        private void AppendInt(long value)
        {
            if (_line.Length > 0)
                _line.Append(',');
            _line.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private void AppendUInt(ulong value)
        {
            if (_line.Length > 0)
                _line.Append(',');
            _line.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private void AppendDouble(double value)
        {
            if (_line.Length > 0)
                _line.Append(',');
            if (double.IsFinite(value))
                _line.Append(value.ToString("G17", CultureInfo.InvariantCulture));
        }

        private static string? ResolvePath(string? configuredPath, string pluginDirectory)
        {
            string path = string.IsNullOrWhiteSpace(configuredPath)
                ? DefaultFileName
                : configuredPath.Trim();

            return Path.IsPathRooted(path)
                ? path
                : Path.Combine(pluginDirectory, path);
        }

        private void CloseWriter()
        {
            if (_writer == null)
                return;

            try { _writer.Flush(); } catch { }
            try { _writer.Dispose(); } catch { }
            _writer = null;
            _currentPath = null;
            _rowsSinceFlush = 0;
        }

        public void Dispose()
        {
            lock (_gate)
            {
                CloseWriter();
            }
        }
    }
}
