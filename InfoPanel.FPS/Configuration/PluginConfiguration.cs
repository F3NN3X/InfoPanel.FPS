using System.Text.RegularExpressions;

namespace InfoPanel.FPS.Configuration
{
    /// <summary>
    /// User-editable options stored in InfoPanel.FPS.dll.ini next to the plugin DLL.
    /// </summary>
    public sealed class PluginConfiguration
    {
        public const string DefaultNoCaptureText = "Nothing to capture";
        public const string DefaultCsvLogPath = "InfoPanel.FPS-frames.csv";

        private static readonly string[] DefaultExcludedProcesses =
        {
            "chrome",
            "msedge",
            "firefox",
            "brave",
            "opera",
            "vivaldi",
            "discord",
            "meldstudio",
        };

        public static PluginConfiguration Default { get; } = CreateDefault();

        public IReadOnlySet<string> ExcludedProcesses { get; }
        public bool OnlyFullscreen { get; }
        public bool KeepCapturingInBackground { get; }
        public bool KeepTrackedAppWhileRunning { get; }
        public bool EnableFrameTypeProvider { get; }
        public bool AdvancedMode { get; }
        public bool EnableCsvLog { get; }
        public string CsvLogPath { get; }
        public bool DebugLog { get; }
        public string NoCaptureText { get; }

        private PluginConfiguration(
            HashSet<string> excludedProcesses,
            bool onlyFullscreen,
            bool keepCapturingInBackground,
            bool keepTrackedAppWhileRunning,
            bool enableFrameTypeProvider,
            bool advancedMode,
            bool enableCsvLog,
            string csvLogPath,
            bool debugLog,
            string noCaptureText)
        {
            ExcludedProcesses = excludedProcesses;
            OnlyFullscreen = onlyFullscreen;
            KeepCapturingInBackground = keepCapturingInBackground;
            KeepTrackedAppWhileRunning = keepTrackedAppWhileRunning;
            EnableFrameTypeProvider = enableFrameTypeProvider;
            AdvancedMode = advancedMode;
            EnableCsvLog = enableCsvLog;
            CsvLogPath = csvLogPath;
            DebugLog = debugLog;
            NoCaptureText = noCaptureText;
        }

        /// <summary>
        /// Returns a copy with one option replaced. <paramref name="key"/> is the INI key, and
        /// an unknown key leaves the configuration unchanged. Used by the InfoPanel settings UI.
        /// </summary>
        public PluginConfiguration With(string key, string? value)
        {
            switch (key.ToLowerInvariant())
            {
                case "excludedprocesses":
                    return Copy(excludedProcesses: ParseExcludedProcesses(value));
                case "onlyfullscreen":
                    return Copy(onlyFullscreen: ParseBool(value, OnlyFullscreen));
                case "keepcapturinginbackground":
                    return Copy(keepCapturingInBackground: ParseBool(value, KeepCapturingInBackground));
                case "keeptrackedappwhilerunning":
                    return Copy(keepTrackedAppWhileRunning: ParseBool(value, KeepTrackedAppWhileRunning));
                case "enableframetypeprovider":
                    return Copy(enableFrameTypeProvider: ParseBool(value, EnableFrameTypeProvider));
                case "advancedmode":
                    return Copy(advancedMode: ParseBool(value, AdvancedMode));
                case "enablecsvlog":
                    return Copy(enableCsvLog: ParseBool(value, EnableCsvLog));
                case "csvlogpath":
                    string path = value?.Trim() ?? string.Empty;
                    return Copy(csvLogPath: path.Length == 0 ? DefaultCsvLogPath : path);
                case "debuglog":
                    return Copy(debugLog: ParseBool(value, DebugLog));
                case "nocapturetext":
                    return Copy(noCaptureText: value is null ? DefaultNoCaptureText : value);
                default:
                    return this;
            }
        }

        private PluginConfiguration Copy(
            IReadOnlySet<string>? excludedProcesses = null,
            bool? onlyFullscreen = null,
            bool? keepCapturingInBackground = null,
            bool? keepTrackedAppWhileRunning = null,
            bool? enableFrameTypeProvider = null,
            bool? advancedMode = null,
            bool? enableCsvLog = null,
            string? csvLogPath = null,
            bool? debugLog = null,
            string? noCaptureText = null)
            => new(
                new HashSet<string>(excludedProcesses ?? ExcludedProcesses, StringComparer.OrdinalIgnoreCase),
                onlyFullscreen ?? OnlyFullscreen,
                keepCapturingInBackground ?? KeepCapturingInBackground,
                keepTrackedAppWhileRunning ?? KeepTrackedAppWhileRunning,
                enableFrameTypeProvider ?? EnableFrameTypeProvider,
                advancedMode ?? AdvancedMode,
                enableCsvLog ?? EnableCsvLog,
                csvLogPath ?? CsvLogPath,
                debugLog ?? DebugLog,
                noCaptureText ?? NoCaptureText);

        public bool IsProcessExcluded(string? processName)
        {
            if (string.IsNullOrWhiteSpace(processName))
                return false;

            string name = NormalizeProcessName(processName);
            foreach (string pattern in ExcludedProcesses)
            {
                if (Matches(pattern, name))
                    return true;
            }

            return false;
        }

        public static PluginConfiguration Load(string? path)
        {
            var values = IniFile.Read(path);
            string? Get(string key) => values.TryGetValue(key, out string? value) ? value : null;

            string? excludedValue = Get("ExcludedProcesses");
            var excluded = excludedValue == null
                // Preserve the safe defaults when an older config has no key yet.
                ? new HashSet<string>(DefaultExcludedProcesses, StringComparer.OrdinalIgnoreCase)
                : ParseExcludedProcesses(excludedValue)!;

            bool onlyFullscreen = ParseBool(Get("OnlyFullscreen"), true);
            bool keepCapturingInBackground = ParseBool(Get("KeepCapturingInBackground"), true);
            bool keepTrackedAppWhileRunning = ParseBool(Get("KeepTrackedAppWhileRunning"), true);
            bool enableFrameTypeProvider = ParseBool(Get("EnableFrameTypeProvider"), true);
            bool advancedMode = ParseBool(Get("AdvancedMode"), false);
            bool enableCsvLog = ParseBool(Get("EnableCsvLog"), false);

            string? csvLogPathValue = Get("CsvLogPath");
            string csvLogPath = csvLogPathValue == null
                ? DefaultCsvLogPath
                : csvLogPathValue.Trim();
            if (csvLogPath.Length == 0)
                csvLogPath = DefaultCsvLogPath;

            bool debugLog = ParseBool(Get("DebugLog"), true);

            string? noCaptureText = Get("NoCaptureText");
            if (noCaptureText == null)
                noCaptureText = DefaultNoCaptureText;
            else if (noCaptureText.Length > 0)
                noCaptureText = noCaptureText.Trim();

            return new PluginConfiguration(
                excluded,
                onlyFullscreen,
                keepCapturingInBackground,
                keepTrackedAppWhileRunning,
                enableFrameTypeProvider,
                advancedMode,
                enableCsvLog,
                csvLogPath,
                debugLog,
                noCaptureText);
        }

        private static PluginConfiguration CreateDefault()
        {
            var excluded = new HashSet<string>(DefaultExcludedProcesses, StringComparer.OrdinalIgnoreCase);
            return new PluginConfiguration(
                excluded,
                onlyFullscreen: true,
                keepCapturingInBackground: true,
                keepTrackedAppWhileRunning: true,
                enableFrameTypeProvider: true,
                advancedMode: false,
                enableCsvLog: false,
                csvLogPath: DefaultCsvLogPath,
                debugLog: true,
                DefaultNoCaptureText);
        }

        private static string NormalizeProcessName(string value)
        {
            string name = value.Trim();
            if (name.Length == 0)
                return name;

            int separator = name.LastIndexOfAny(new[] { '\\', '/' });
            if (separator >= 0)
                name = name[(separator + 1)..];

            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                name = name[..^4];

            return name.ToLowerInvariant();
        }

        private static bool Matches(string pattern, string name)
        {
            if (pattern.Length == 0)
                return false;

            if (!pattern.Contains('*') && !pattern.Contains('?'))
                return string.Equals(pattern, name, StringComparison.OrdinalIgnoreCase);

            string regex = "^" + Regex.Escape(pattern)
                .Replace("\\*", ".*")
                .Replace("\\?", ".") + "$";

            return Regex.IsMatch(name, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static HashSet<string> ParseExcludedProcesses(string? value)
        {
            var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (value == null)
                return excluded;

            foreach (string part in value.Split(
                new[] { ',', ';', '|' },
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string normalized = NormalizeProcessName(part);
                if (normalized.Length > 0)
                    excluded.Add(normalized);
            }

            return excluded;
        }

        private static bool ParseBool(string? value, bool defaultValue)
        {
            if (string.IsNullOrWhiteSpace(value))
                return defaultValue;

            return value.Trim().ToLowerInvariant() switch
            {
                "true" or "1" or "yes" or "on" => true,
                "false" or "0" or "no" or "off" => false,
                _ => defaultValue,
            };
        }
    }
}
