using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using InfoPanel.FPS.Configuration;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Reads Unreal Engine GameUserSettings.ini files to determine which frame-generation
    /// mode the game has selected. This supplements module detection, which cannot tell
    /// which of several loaded FG runtimes is active.
    /// </summary>
    public static class FrameGenerationConfigDetector
    {
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        public static string? Detect(uint processId)
        {
            string? exePath = GetProcessPath(processId);
            return string.IsNullOrWhiteSpace(exePath)
                ? null
                : DetectFromExecutablePath(exePath);
        }

        /// <summary>
        /// Reads the Unreal GameUserSettings.ini associated with an executable path.
        /// Exposed for diagnostics and tests.
        /// </summary>
        public static string? DetectFromExecutablePath(string? exePath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(exePath))
                    return null;

                string? configPath = FindConfigPath(exePath);
                if (configPath == null || !File.Exists(configPath))
                    return null;

                var values = ReadSettings(configPath);
                string? activeTechnology = null;
                int? activeMultiplier = null;
                int activeCount = 0;
                bool sawFrameGenerationKey = false;

                foreach (var pair in values)
                {
                    if (!IsFrameGenerationKey(pair.Key))
                        continue;

                    sawFrameGenerationKey = true;
                    if (IsOff(pair.Value))
                        continue;

                    string? technology = TechnologyForKey(pair.Key);
                    if (technology == null)
                        continue;

                    activeCount++;
                    activeTechnology = technology;
                    activeMultiplier = ParseMultiplier(pair.Value);
                }

                if (activeCount > 1)
                    return "Multiple FG (config)";

                if (activeCount == 1)
                    return activeMultiplier.HasValue
                        ? $"{activeTechnology} {activeMultiplier}x"
                        : activeTechnology;

                return sawFrameGenerationKey ? "Off" : null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"FrameGenerationConfigDetector: {exePath} failed: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Reads the selected upscaling technology and quality from the game's settings.
        /// </summary>
        public static string? DetectUpscalerFromExecutablePath(string? exePath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(exePath))
                    return null;

                string? configPath = FindConfigPath(exePath);
                if (configPath == null || !File.Exists(configPath))
                    return null;

                var values = ReadSettings(configPath);
                string? method = null;
                if (values.TryGetValue("ResolutionScalingMethod", out string? scalingMethod))
                    method = scalingMethod;
                else if (values.TryGetValue("AntiAliasingMethod", out string? antiAliasingMethod))
                    method = antiAliasingMethod;
                else if (values.TryGetValue("AntiAliasing", out string? antiAliasing))
                    method = antiAliasing;

                string? technology = MapUpscalerMethod(method);
                if (technology == "Off")
                    return "Off";

                if (technology == null)
                    technology = InferUpscaler(values);

                if (technology == null)
                    return null;

                string? quality = string.Equals(method, "DLAA", StringComparison.OrdinalIgnoreCase)
                    ? "DLAA"
                    : FindQuality(values, technology);
                return string.IsNullOrWhiteSpace(quality)
                    ? technology
                    : $"{technology} ({quality})";
            }
            catch (Exception ex)
            {
                Console.WriteLine($"FrameGenerationConfigDetector: upscaler {exePath} failed: {ex.Message}");
                return null;
            }
        }

        private static string? MapUpscalerMethod(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            string normalized = value.Trim();
            if (normalized.Contains("DLSS", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("DLAA", StringComparison.OrdinalIgnoreCase))
                return "NVIDIA DLSS";
            if (normalized.Contains("FSR", StringComparison.OrdinalIgnoreCase))
                return "AMD FSR";
            if (normalized.Contains("XESS", StringComparison.OrdinalIgnoreCase))
                return "Intel XeSS";
            if (normalized.Equals("TSR", StringComparison.OrdinalIgnoreCase))
                return "TSR";
            if (normalized.Equals("None", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("Off", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("Disabled", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("TAA", StringComparison.OrdinalIgnoreCase))
                return "Off";

            return null;
        }

        private static string? InferUpscaler(Dictionary<string, string> values)
        {
            int technologies = 0;
            string? detected = null;

            if (HasUpscalerQuality(values, "DLSS"))
            {
                technologies++;
                detected = "NVIDIA DLSS";
            }

            if (HasUpscalerQuality(values, "FSR"))
            {
                technologies++;
                detected = "AMD FSR";
            }

            if (HasUpscalerQuality(values, "XESS") || HasUpscalerQuality(values, "XeSS"))
            {
                technologies++;
                detected = "Intel XeSS";
            }

            return technologies > 1 ? "Multiple upscalers" : detected;
        }

        private static bool HasUpscalerQuality(Dictionary<string, string> values, string technology)
        {
            foreach (var pair in values)
            {
                if (IsFrameGenerationKey(pair.Key))
                    continue;

                if (pair.Key.Contains(technology, StringComparison.OrdinalIgnoreCase)
                    && (pair.Key.Contains("Mode", StringComparison.OrdinalIgnoreCase)
                        || pair.Key.Contains("Quality", StringComparison.OrdinalIgnoreCase)
                        || pair.Key.Contains("Super", StringComparison.OrdinalIgnoreCase))
                    && !IsOff(pair.Value))
                {
                    return true;
                }
            }

            return false;
        }

        private static string? FindQuality(Dictionary<string, string> values, string technology)
        {
            string[] keys = technology switch
            {
                "NVIDIA DLSS" => new[] { "DLSSMode", "DLSSQuality", "DLSSSuperResolution", "DLSSSRPreset", "DLSSQualityMode" },
                "AMD FSR" => new[] { "FSRMode", "FSRQuality", "FSRSuperResolution", "FSR3Mode" },
                "Intel XeSS" => new[] { "XeSSMode", "XeSSQuality", "XeSSSuperSampling" },
                _ => Array.Empty<string>(),
            };

            foreach (string key in keys)
            {
                if (values.TryGetValue(key, out string? value) && !IsOff(value))
                    return value;
            }

            return null;
        }

        private static Dictionary<string, string> ReadSettings(string path)
        {
            // No Man's Sky and some other titles use an XML settings file in the game dir.
            if (path.EndsWith(".mxml", StringComparison.OrdinalIgnoreCase))
            {
                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in File.ReadLines(path))
                {
                    var nameMatch = Regex.Match(line, "name=\"([^\"]+)\"");
                    var valueMatch = Regex.Match(line, "value=\"([^\"]*)\"");
                    if (nameMatch.Success && valueMatch.Success)
                        values[nameMatch.Groups[1].Value] = valueMatch.Groups[1].Value;
                }
                return values;
            }

            return IniFile.Read(path);
        }

        private static string? FindConfigPath(string exePath)
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string exeName = Path.GetFileNameWithoutExtension(exePath);
            string? exeDirectory = Path.GetDirectoryName(exePath);

            if (!string.IsNullOrEmpty(exeDirectory))
            {
                string nmsSettings = Path.Combine(exeDirectory, "SETTINGS", "TKGRAPHICSSETTINGS.MXML");
                if (File.Exists(nmsSettings))
                    return nmsSettings;
            }

            var projectNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int binariesIndex = exePath.IndexOf("\\Binaries\\", StringComparison.OrdinalIgnoreCase);
            if (binariesIndex > 0)
            {
                string project = Path.GetFileName(exePath[..binariesIndex]);
                if (!string.IsNullOrEmpty(project))
                    projectNames.Add(project);
            }

            string cleanedExe = exeName
                .Replace("-Win64-Shipping", "", StringComparison.OrdinalIgnoreCase)
                .Replace("-Win64", "", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(cleanedExe))
                projectNames.Add(cleanedExe);

            string[] roots = { localAppData, roamingAppData };
            string[] configFolders = { "WindowsClient", "Windows", "WindowsNoEditor" };

            foreach (var root in roots)
            {
                foreach (var project in projectNames)
                {
                    foreach (var folder in configFolders)
                    {
                        string path = Path.Combine(root, project, "Saved", "Config", folder, "GameUserSettings.ini");
                        if (File.Exists(path))
                            return path;
                    }
                }
            }

            return null;
        }

        private static bool IsFrameGenerationKey(string key)
            => key.Contains("FrameGeneration", StringComparison.OrdinalIgnoreCase)
               || key.Contains("DLSSG", StringComparison.OrdinalIgnoreCase)
               || key.Contains("DLSSFrame", StringComparison.OrdinalIgnoreCase)
               || key.Contains("FSR3Frame", StringComparison.OrdinalIgnoreCase)
               || key.Contains("FSRFrame", StringComparison.OrdinalIgnoreCase)
               || key.Contains("XeSSFrame", StringComparison.OrdinalIgnoreCase);

        private static string? TechnologyForKey(string key)
        {
            if (key.Contains("DLSS", StringComparison.OrdinalIgnoreCase)
                || key.Contains("NvidiaDLSSG", StringComparison.OrdinalIgnoreCase))
                return "NVIDIA DLSS";

            if (key.Contains("FSR", StringComparison.OrdinalIgnoreCase))
                return "AMD FSR FG";

            if (key.Contains("XeSS", StringComparison.OrdinalIgnoreCase))
                return "Intel XeFG";

            return null;
        }

        private static bool IsOff(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return true;

            string normalized = value.Trim();
            return normalized.Equals("Off", StringComparison.OrdinalIgnoreCase)
                   || normalized.Equals("False", StringComparison.OrdinalIgnoreCase)
                   || normalized.Equals("Disabled", StringComparison.OrdinalIgnoreCase)
                   || normalized.Equals("None", StringComparison.OrdinalIgnoreCase)
                   || normalized.Equals("No", StringComparison.OrdinalIgnoreCase)
                   || normalized == "0";
        }

        private static int? ParseMultiplier(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            var match = Regex.Match(value, @"(?:on)?\s*([2-4])\s*x", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return match.Success && int.TryParse(match.Groups[1].Value, out int multiplier)
                ? multiplier
                : null;
        }

        private static string? GetProcessPath(uint processId)
        {
            IntPtr handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (handle == IntPtr.Zero)
                return null;

            try
            {
                var buffer = new StringBuilder(1024);
                int size = buffer.Capacity;
                return QueryFullProcessImageNameW(handle, 0, buffer, ref size)
                    ? buffer.ToString()
                    : null;
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);
    }
}
