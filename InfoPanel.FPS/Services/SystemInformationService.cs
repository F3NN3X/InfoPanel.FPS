using System.Management;
using System.Runtime.InteropServices;
using InfoPanel.FPS.Interfaces;
using InfoPanel.FPS.Models;
using Vanara.PInvoke;
using static Vanara.PInvoke.User32;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Service responsible for gathering system information including display settings and GPU details.
    /// The WMI adapter lookup runs once in the background so plugin start-up never waits for it,
    /// and is skipped entirely once PresentMon has reported the adapter name.
    /// </summary>
    public class SystemInformationService : ISystemInformationService
    {
        private readonly object _gate = new();
        private string? _gpuNameOverride;
        private string? _wmiGpuName;
        private Task? _gpuLookup;
        private CancellationTokenSource? _gpuLookupCts;

        /// <summary>
        /// Raised when a name for the adapter becomes known (the background WMI lookup finishes).
        /// </summary>
        public event Action<SystemInformation>? InformationRefreshed;

        /// <summary>
        /// Gets the current system information including display settings and GPU name.
        /// Display settings are read every call (two cheap Win32 calls); the GPU name comes
        /// from PresentMon when it has reported one, else from the WMI lookup.
        /// </summary>
        public SystemInformation GetSystemInformation()
        {
            var (resolution, refreshRate) = GetPrimaryMonitorSettings();

            string gpuName;
            lock (_gate)
            {
                gpuName = _gpuNameOverride ?? _wmiGpuName ?? "Unknown GPU";
            }

            EnsureGpuNameLookup();

            return new SystemInformation
            {
                Resolution = resolution,
                RefreshRate = refreshRate,
                GpuName = gpuName,
            };
        }

        /// <summary>
        /// Uses the adapter name PresentMon reads for the captured process. It wins over WMI,
        /// which can name an idle integrated adapter instead, and cancels a pending lookup.
        /// </summary>
        public void SetGpuNameOverride(string? gpuName)
        {
            if (string.IsNullOrWhiteSpace(gpuName))
                return;

            lock (_gate)
            {
                if (string.Equals(_gpuNameOverride, gpuName, StringComparison.Ordinal))
                    return;

                _gpuNameOverride = gpuName;
                try { _gpuLookupCts?.Cancel(); } catch { }
            }

            Log.Info($"GPU name from PresentMon: {gpuName}");
            InformationRefreshed?.Invoke(GetSystemInformation());
        }

        private void EnsureGpuNameLookup()
        {
            lock (_gate)
            {
                if (_gpuNameOverride != null || _wmiGpuName != null || _gpuLookup != null)
                    return;

                _gpuLookupCts = new CancellationTokenSource();
                var token = _gpuLookupCts.Token;
                _gpuLookup = Task.Run(() => LookupGpuName(token), token);
            }
        }

        private void LookupGpuName(CancellationToken cancellationToken)
        {
            try
            {
                string? name = QueryGpuName(cancellationToken);
                if (name == null || cancellationToken.IsCancellationRequested)
                    return;

                lock (_gate)
                {
                    // PresentMon may have named the adapter while WMI was running.
                    if (_gpuNameOverride != null)
                        return;

                    _wmiGpuName = name;
                }

                Log.Info($"GPU detected: {name}");
                InformationRefreshed?.Invoke(GetSystemInformation());
            }
            catch (Exception ex)
            {
                Log.Warning($"WMI GPU lookup failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Gets the primary monitor's resolution and refresh rate.
        /// </summary>
        /// <returns>A tuple containing resolution string and refresh rate.</returns>
        public (string resolution, uint refreshRate) GetPrimaryMonitorSettings()
        {
            try
            {
                DEVMODE devMode = new DEVMODE();
                devMode.dmSize = (ushort)Marshal.SizeOf<DEVMODE>();

                if (EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref devMode))
                {
                    string resolution = $"{devMode.dmPelsWidth} x {devMode.dmPelsHeight}";
                    uint refreshRate = (uint)devMode.dmDisplayFrequency;
                    return (resolution, refreshRate);
                }

                Log.Debug("Failed to get primary monitor settings via EnumDisplaySettings");
            }
            catch (Exception ex)
            {
                Log.Warning($"Error getting primary monitor settings: {ex.Message}");
            }

            return ("0 x 0", 0u);
        }

        /// <summary>
        /// Queries WMI for the first video controller name. Runs off the update path.
        /// </summary>
        private static string? QueryGpuName(CancellationToken cancellationToken)
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            using var results = searcher.Get();

            foreach (var obj in results)
            {
                using (obj)
                {
                    if (cancellationToken.IsCancellationRequested)
                        return null;

                    var name = obj["Name"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(name))
                        return name;
                }
            }

            return null;
        }

        /// <summary>
        /// Gets the name of the system's graphics card. Blocks on WMI, so the plugin uses
        /// <see cref="GetSystemInformation"/> and the refresh event instead.
        /// </summary>
        /// <returns>GPU name or default value if not found.</returns>
        public string GetGpuName()
        {
            lock (_gate)
            {
                if (_gpuNameOverride != null)
                    return _gpuNameOverride;
                if (_wmiGpuName != null)
                    return _wmiGpuName;
            }

            try
            {
                return QueryGpuName(CancellationToken.None) ?? "Unknown GPU";
            }
            catch (Exception ex)
            {
                Log.Warning($"Error retrieving GPU name via WMI: {ex.Message}");
                return "Unknown GPU";
            }
        }

        /// <summary>
        /// Gets detailed monitor information for a specific monitor.
        /// </summary>
        /// <param name="monitorHandle">Handle to the monitor.</param>
        /// <returns>Monitor information or null if failed.</returns>
        public (string resolution, uint refreshRate)? GetMonitorSettings(IntPtr monitorHandle)
        {
            try
            {
                var monitorInfo = new MONITORINFOEX { cbSize = (uint)Marshal.SizeOf<MONITORINFOEX>() };
                if (!GetMonitorInfo(monitorHandle, ref monitorInfo))
                {
                    Log.Debug($"Failed to get monitor info for handle {monitorHandle}");
                    return null;
                }

                // Get device name and query its settings
                string deviceName = monitorInfo.szDevice;
                DEVMODE devMode = new DEVMODE();
                devMode.dmSize = (ushort)Marshal.SizeOf<DEVMODE>();

                if (EnumDisplaySettings(deviceName, ENUM_CURRENT_SETTINGS, ref devMode))
                {
                    string resolution = $"{devMode.dmPelsWidth} x {devMode.dmPelsHeight}";
                    uint refreshRate = (uint)devMode.dmDisplayFrequency;
                    return (resolution, refreshRate);
                }

                Log.Debug($"Failed to get display settings for device {deviceName}");
            }
            catch (Exception ex)
            {
                Log.Warning($"Error getting monitor settings for handle {monitorHandle}: {ex.Message}");
            }

            return null;
        }

        /// <summary>
        /// Gets information about all available monitors in the system.
        /// </summary>
        /// <returns>List of monitor information.</returns>
        public List<(IntPtr handle, string resolution, uint refreshRate)> GetAllMonitorSettings()
        {
            var monitors = new List<(IntPtr handle, string resolution, uint refreshRate)>();

            try
            {
                EnumDisplayMonitors(IntPtr.Zero, null, (hMonitor, hdcMonitor, lprcMonitor, dwData) =>
                {
                    var settings = GetMonitorSettings(hMonitor);
                    if (settings.HasValue)
                    {
                        monitors.Add((hMonitor, settings.Value.resolution, settings.Value.refreshRate));
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch (Exception ex)
            {
                Log.Warning($"Error enumerating monitors: {ex.Message}");
            }

            return monitors;
        }
    }
}
