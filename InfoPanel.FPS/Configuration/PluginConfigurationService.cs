namespace InfoPanel.FPS.Configuration
{
    /// <summary>
    /// Loads the plugin ini and reloads it when the file timestamp changes, so edits
    /// can be tested without restarting InfoPanel.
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
            Log("loaded", _current);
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
                Log("reloaded", _current);
                return true;
            }
        }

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

        private void Log(string action, PluginConfiguration configuration)
        {
            Console.WriteLine(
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
