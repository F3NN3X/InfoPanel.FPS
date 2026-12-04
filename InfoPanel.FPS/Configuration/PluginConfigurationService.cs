using System.Globalization;
using InfoPanel.Plugins;

namespace InfoPanel.FPS.Configuration
{
    /// <summary>
    /// Loads the plugin ini and reloads it when the file timestamp changes, so edits
    /// can be tested without restarting InfoPanel. In InfoPanel 2.0 the same options are
    /// exposed through <see cref="IPluginConfigurable"/>; a change from the settings UI is
    /// applied live and written back to the ini, so the next start reads it from one place.
    /// </summary>
    public sealed class PluginConfigurationService
    {
        private readonly object _gate = new();
        private readonly string _path;
        private DateTime _lastWriteUtc;
        private PluginConfiguration _current;

        public PluginConfigurationService(string path)
        {
            _path = path;
            _lastWriteUtc = GetLastWriteUtc();
            _current = PluginConfiguration.Load(path);
            LogConfiguration("loaded", _current);
        }

        public string FilePath => _path;

        public PluginConfiguration Current
        {
            get
            {
                lock (_gate)
                {
                    return _current;
                }
            }
        }

        public bool ReloadIfChanged()
        {
            DateTime lastWrite = GetLastWriteUtc();

            lock (_gate)
            {
                if (lastWrite == _lastWriteUtc)
                    return false;

                _lastWriteUtc = lastWrite;
                _current = PluginConfiguration.Load(_path);
                LogConfiguration("reloaded", _current);
                return true;
            }
        }

        /// <summary>Re-reads the ini whether or not its timestamp changed.</summary>
        public void Reload()
        {
            lock (_gate)
            {
                _lastWriteUtc = GetLastWriteUtc();
                _current = PluginConfiguration.Load(_path);
                LogConfiguration("reloaded", _current);
            }
        }

        /// <summary>
        /// Applies one settings-UI change: updates the live configuration and writes the value
        /// back to the ini so both stay in agreement. The key is logged, never the value.
        /// </summary>
        public void Apply(string key, object? value)
        {
            string text = Format(value);

            lock (_gate)
            {
                _current = _current.With(key, text);
                if (IniFile.WriteValue(_path, key, text))
                    _lastWriteUtc = GetLastWriteUtc();
            }

            Log.Info($"Configuration changed: {key}");
        }

        /// <summary>The options InfoPanel 2.0 lists on the plugin's settings page.</summary>
        public IReadOnlyList<PluginConfigProperty> GetConfigProperties()
        {
            var c = Current;
            return
            [
                new PluginConfigProperty
                {
                    Key = "ExcludedProcesses",
                    DisplayName = "Excluded processes",
                    Description = "Processes that are never captured. Comma-separated; * and ? wildcards are allowed. Leave empty to capture every application.",
                    Type = PluginConfigType.String,
                    Value = string.Join(", ", c.ExcludedProcesses),
                },
                new PluginConfigProperty
                {
                    Key = "OnlyFullscreen",
                    DisplayName = "Only capture fullscreen apps",
                    Description = "When off, a regular foreground window is captured too.",
                    Type = PluginConfigType.Boolean,
                    Value = c.OnlyFullscreen,
                },
                new PluginConfigProperty
                {
                    Key = "KeepCapturingInBackground",
                    DisplayName = "Keep capturing while alt-tabbed",
                    Description = "Keeps updating while the tracked game is still running but no longer focused.",
                    Type = PluginConfigType.Boolean,
                    Value = c.KeepCapturingInBackground,
                },
                new PluginConfigProperty
                {
                    Key = "KeepTrackedAppWhileRunning",
                    DisplayName = "Keep the tracked app",
                    Description = "Keeps the game that is already being captured when another fullscreen app comes forward, as long as it is still running.",
                    Type = PluginConfigType.Boolean,
                    Value = c.KeepTrackedAppWhileRunning,
                },
                new PluginConfigProperty
                {
                    Key = "EnableFrameTypeProvider",
                    DisplayName = "Frame-generation provider",
                    Description = "Tracks whether frames are generated (XeFG, AFMF) and reports the frame type. Takes effect after an InfoPanel restart.",
                    Type = PluginConfigType.Boolean,
                    Value = c.EnableFrameTypeProvider,
                },
                new PluginConfigProperty
                {
                    Key = "AdvancedMode",
                    DisplayName = "Advanced sensors",
                    Description = "Adds 14 conditional sensors (instrumented timings, PSO compiles, input latency, video timing) and their providers. Takes effect after an InfoPanel restart.",
                    Type = PluginConfigType.Boolean,
                    Value = c.AdvancedMode,
                },
                new PluginConfigProperty
                {
                    Key = "EnableCsvLog",
                    DisplayName = "Per-frame CSV log",
                    Description = "Writes one row per captured frame with every frame metric and the latest GPU telemetry.",
                    Type = PluginConfigType.Boolean,
                    Value = c.EnableCsvLog,
                },
                new PluginConfigProperty
                {
                    Key = "CsvLogPath",
                    DisplayName = "CSV log path",
                    Description = "Relative paths are resolved from the plugin folder; absolute paths are used as-is.",
                    Type = PluginConfigType.String,
                    Value = c.CsvLogPath,
                },
                new PluginConfigProperty
                {
                    Key = "DebugLog",
                    DisplayName = "Debug log file",
                    Description = "Writes tracking and capture diagnostics to InfoPanel.FPS-debug.log next to the plugin DLL.",
                    Type = PluginConfigType.Boolean,
                    Value = c.DebugLog,
                },
                new PluginConfigProperty
                {
                    Key = "NoCaptureText",
                    DisplayName = "Text when no game is detected",
                    Description = "Returned by the \"Currently Capturing\" sensor when nothing is being captured. Any text, for example \"No Game\". Leave empty for a blank title.",
                    Type = PluginConfigType.String,
                    Value = c.NoCaptureText,
                },
            ];
        }

        private static string Format(object? value) => value switch
        {
            null => string.Empty,
            bool flag => flag ? "true" : "false",
            string text => text,
            double number => number.ToString("0.###", CultureInfo.InvariantCulture),
            float number => number.ToString("0.###", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
            _ => value.ToString() ?? string.Empty,
        };

        private DateTime GetLastWriteUtc()
        {
            try
            {
                return File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : DateTime.MinValue;
            }
            catch
            {
                return DateTime.MinValue;
            }
        }

        private void LogConfiguration(string action, PluginConfiguration configuration)
        {
            Log.Info(
                $"Configuration {action} from {_path}: " +
                $"OnlyFullscreen={configuration.OnlyFullscreen}, " +
                $"KeepCapturingInBackground={configuration.KeepCapturingInBackground}, " +
                $"KeepTrackedAppWhileRunning={configuration.KeepTrackedAppWhileRunning}, " +
                $"EnableFrameTypeProvider={configuration.EnableFrameTypeProvider}, " +
                $"AdvancedMode={configuration.AdvancedMode}, " +
                $"EnableCsvLog={configuration.EnableCsvLog}, " +
                $"CsvLogPath='{configuration.CsvLogPath}', " +
                $"DebugLog={configuration.DebugLog}, " +
                $"NoCaptureText='{configuration.NoCaptureText}', " +
                $"ExcludedProcesses=[{string.Join(", ", configuration.ExcludedProcesses)}]");
        }
    }
}
