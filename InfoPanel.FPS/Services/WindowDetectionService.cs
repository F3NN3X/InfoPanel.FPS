using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using InfoPanel.FPS.Configuration;
using InfoPanel.FPS.Constants;
using InfoPanel.FPS.Interfaces;
using InfoPanel.FPS.Models;
using Vanara.PInvoke;
using static Vanara.PInvoke.DwmApi;
using static Vanara.PInvoke.User32;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Service responsible for detecting fullscreen windows and monitoring window changes.
    /// Uses Windows API hooks to detect when applications enter or exit fullscreen mode.
    /// </summary>
    public class WindowDetectionService : IWindowDetectionService
    {
        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void WinEventDelegate(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint idEventThread,
            uint dwmsEventTime);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWinEventHook(
            uint eventMin,
            uint eventMax,
            IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc,
            uint idProcess,
            uint idThread,
            uint dwFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        // An out-of-context WinEvent hook is delivered through the message queue of the thread
        // that installed it, so that thread has to pump messages. InfoPanel 2.0 runs a plugin
        // in a host process with no UI thread, so the service creates its own pump thread;
        // without one the hook never fires and detection falls back to the 1 s poll only.
        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int x;
            public int y;
            public uint lPrivate;
        }

        private const uint WM_QUIT = 0x0012;

        [DllImport("user32.dll")]
        private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll")]
        private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG lpMsg);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        private IntPtr _eventHook;
        private Thread? _hookThread;
        private uint _hookThreadId;
        private volatile bool _hookRunning;
        private readonly WinEventDelegate _winEventProcDelegate;
        private readonly PluginConfigurationService _configuration;
        private DateTime _lastEventTime = DateTime.MinValue;
        private uint _lastLoggedPid;
        private IntPtr _lastForegroundHwnd;
        private volatile bool _isMonitoring;

        /// <summary>
        /// Event fired when a target window is detected or lost.
        /// </summary>
        public event Action<WindowInformation>? WindowChanged;

        /// <summary>
        /// Initializes a new instance of the WindowDetectionService.
        /// </summary>
        public WindowDetectionService(PluginConfigurationService configuration)
        {
            _configuration = configuration;
            _winEventProcDelegate = new WinEventDelegate(WinEventProc);
        }

        /// <summary>
        /// Starts monitoring for fullscreen window changes.
        /// </summary>
        public void StartMonitoring()
        {
            if (_isMonitoring)
            {
                Log.Debug("Window detection already started");
                return;
            }

            SetupEventHook();
            _isMonitoring = true;
            Log.Info("Window detection service started");
        }

        /// <summary>
        /// Stops monitoring for window changes.
        /// </summary>
        public void StopMonitoring()
        {
            _hookRunning = false;

            if (_hookThreadId != 0)
                PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);

            _hookThread?.Join(TimeSpan.FromSeconds(1));
            _hookThread = null;
            _hookThreadId = 0;

            if (_eventHook != IntPtr.Zero)
            {
                UnhookWinEvent(_eventHook);
                _eventHook = IntPtr.Zero;
            }

            _isMonitoring = false;
            Log.Info("Window detection service stopped");
        }

        /// <summary>
        /// Gets information about the current target window. Fullscreen is required when
        /// OnlyFullscreen is enabled; otherwise a regular foreground window is returned too.
        /// </summary>
        /// <returns>Window information or null if no eligible window is detected.</returns>
        public WindowInformation? GetCurrentTargetWindow()
        {
            bool onlyFullscreen = _configuration.Current.OnlyFullscreen;

            HWND hWnd = GetForegroundWindow();
            if (hWnd == IntPtr.Zero)
            {
                Log.Debug("GetCurrentTargetWindow: No foreground window");
                return null;
            }

            if (!GetWindowRect(hWnd, out RECT windowRect))
            {
                Log.Debug($"GetCurrentTargetWindow: Failed to get window rectangle for hWnd {hWnd}");
                return null;
            }

            // Get the monitor hosting the window for fullscreen detection
            HMONITOR hMonitor = MonitorFromWindow(hWnd, MonitorFlags.MONITOR_DEFAULTTONEAREST);
            if (hMonitor == IntPtr.Zero)
            {
                Log.Debug($"GetCurrentTargetWindow: No monitor found for hWnd {hWnd}");
                return null;
            }

            var monitorInfo = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(hMonitor, ref monitorInfo))
            {
                Log.Debug($"GetCurrentTargetWindow: Failed to get monitor info for monitor {hMonitor}");
                return null;
            }

            // Only monitor applications on the primary display
            bool isPrimaryMonitor = monitorInfo.dwFlags.HasFlag(User32.MonitorInfoFlags.MONITORINFOF_PRIMARY);
            if (!isPrimaryMonitor)
            {
                Log.Debug($"GetCurrentTargetWindow: Window {hWnd} is not on primary monitor, skipping");
                return null;
            }

            var monitorRect = monitorInfo.rcMonitor;

            // Calculate areas for fullscreen detection
            long windowArea = (long)(windowRect.right - windowRect.left) * (windowRect.bottom - windowRect.top);
            long monitorArea = (long)(monitorRect.right - monitorRect.left) * (monitorRect.bottom - monitorRect.top);
            bool isFullscreen = windowArea >= monitorArea * MonitoringConstants.FullscreenAreaThreshold;

            if (!isFullscreen) // Check extended bounds for borderless fullscreen
            {
                if (DwmGetWindowAttribute(hWnd, DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, out RECT extendedFrameBounds).Succeeded)
                {
                    long extendedArea = (long)(extendedFrameBounds.right - extendedFrameBounds.left) *
                                      (extendedFrameBounds.bottom - extendedFrameBounds.top);
                    isFullscreen = extendedArea >= monitorArea * MonitoringConstants.FullscreenAreaThreshold;

                    Log.Debug($"Extended bounds check - hWnd: {hWnd}, Area: {extendedArea}, Monitor: {monitorArea}, Fullscreen: {isFullscreen}");
                }
                else
                {
                    Log.Debug($"Failed to get extended frame bounds for hWnd {hWnd}");
                }
            }
            else
            {
                Log.Debug($"Window bounds check - hWnd: {hWnd}, Area: {windowArea}, Monitor: {monitorArea}, Fullscreen: {isFullscreen}");
            }

            if (!isFullscreen && onlyFullscreen)
            {
                if (hWnd != _lastForegroundHwnd)
                {
                    _lastForegroundHwnd = (IntPtr)hWnd;
                    GetWindowThreadProcessId(hWnd, out uint foregroundPid);
                    PluginDebugLog.Write(
                        $"Foreground non-fullscreen: hWnd={hWnd}, pid={foregroundPid}, " +
                        $"title='{GetWindowTitle((IntPtr)hWnd)}'");
                }
                Log.Debug($"Window hWnd {hWnd} is not fullscreen and OnlyFullscreen is enabled");
                return null;
            }

            // Get process ID and validate
            GetWindowThreadProcessId(hWnd, out uint pid);
            if (!IsValidApplicationPid(pid, out string processName))
            {
                Log.Debug($"Invalid or excluded PID {pid} for hWnd {hWnd}");
                return null;
            }

            // Get window title
            string windowTitle = GetWindowTitle((IntPtr)hWnd);

            var windowInfo = new WindowInformation
            {
                ProcessId = pid,
                ProcessName = processName,
                WindowHandle = (IntPtr)hWnd,
                WindowTitle = windowTitle,
                IsFullscreen = isFullscreen
            };

            if (pid != _lastLoggedPid)
            {
                _lastLoggedPid = pid;
                PluginDebugLog.Write(
                    $"Target window: pid={pid}, process={processName}, fullscreen={isFullscreen}, " +
                    $"hWnd={hWnd}, title='{windowTitle}'");
            }

            Log.Debug($"Target window detected - hWnd: {hWnd}, PID: {pid}, Process: {processName}, Fullscreen: {isFullscreen}, Title: {windowTitle}");
            return windowInfo;
        }

        /// <summary>
        /// Sets up the Windows event hook to monitor foreground window changes.
        /// </summary>
        private void SetupEventHook()
        {
            if (_hookThread != null)
                return;

            var ready = new ManualResetEventSlim(false);
            _hookThread = new Thread(() =>
            {
                _hookThreadId = GetCurrentThreadId();

                // Create this thread's message queue before signaling readiness, so
                // StopMonitoring's PostThreadMessage(WM_QUIT) can never race the first GetMessage.
                PeekMessage(out _, IntPtr.Zero, 0, 0, 0);

                _eventHook = SetWinEventHook(
                    EVENT_SYSTEM_FOREGROUND,
                    EVENT_SYSTEM_FOREGROUND,
                    IntPtr.Zero,
                    _winEventProcDelegate,
                    0,
                    0,
                    WINEVENT_OUTOFCONTEXT);

                ready.Set();

                if (_eventHook == IntPtr.Zero)
                    return;

                try
                {
                    // Dispatch foreground-change notifications until StopMonitoring posts WM_QUIT.
                    while (_hookRunning && GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
                    {
                        TranslateMessage(ref msg);
                        DispatchMessage(ref msg);
                    }
                }
                catch (Exception ex)
                {
                    Log.Warning($"Window event hook loop failed: {ex.Message}");
                }
            })
            {
                IsBackground = true,
                Name = "InfoPanel.FPS window hook",
            };

            _hookRunning = true;
            _hookThread.Start();

            if (!ready.Wait(TimeSpan.FromSeconds(2)))
            {
                Log.Warning("Window event hook did not start in time");
            }
            else if (_eventHook == IntPtr.Zero)
            {
                Log.Warning("Failed to set up window event hook");
            }
            else
            {
                Log.Info("Window event hook established");
            }
        }

        /// <summary>
        /// Handles foreground window change events with debouncing.
        /// </summary>
        private void WinEventProc(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint idEventThread,
            uint dwmsEventTime)
        {
            DateTime now = DateTime.Now;
            if ((now - _lastEventTime).TotalMilliseconds < MonitoringConstants.EventDebounceMs)
                return;

            _lastEventTime = now;
            _ = Task.Run(() => HandleWindowChangeAsync(hwnd));
        }

        /// <summary>
        /// Handles window change events asynchronously.
        /// </summary>
        private async Task HandleWindowChangeAsync(IntPtr hwnd)
        {
            try
            {
                await Task.Delay(50).ConfigureAwait(false); // Small delay for window stabilization
                
                var windowInfo = AnalyzeWindow(hwnd);
                
                Log.Debug($"Window change detected - PID: {windowInfo.ProcessId}, " +
                                $"Title: {windowInfo.WindowTitle}, " +
                                $"Fullscreen: {windowInfo.IsFullscreen}");

                WindowChanged?.Invoke(windowInfo);
            }
            catch (Exception ex)
            {
                Log.Debug($"Error handling window change: {ex}");
            }
        }

        /// <summary>
        /// Analyzes a window to determine if it's fullscreen and gathers information.
        /// </summary>
        private WindowInformation AnalyzeWindow(IntPtr hWnd)
        {
            var windowInfo = new WindowInformation
            {
                WindowHandle = hWnd
            };

            if (hWnd == IntPtr.Zero)
                return windowInfo;

            try
            {
                var handle = (HWND)hWnd;

                // Get process ID
                GetWindowThreadProcessId(handle, out uint pid);
                windowInfo.ProcessId = pid;

                // Get window title
                windowInfo.WindowTitle = GetWindowTitle(hWnd);

                // Check if window is fullscreen
                windowInfo.IsFullscreen = IsWindowFullscreen(hWnd);

                // Validate process and apply the user's exclusion list
                if (!IsValidApplicationPid(pid, out string processName))
                {
                    windowInfo.ProcessId = 0;
                    windowInfo.ProcessName = string.Empty;
                    windowInfo.IsFullscreen = false;
                }
                else
                {
                    windowInfo.ProcessName = processName;
                }
            }
            catch (Exception ex)
            {
                Log.Debug($"Error analyzing window {hWnd}: {ex}");
            }

            return windowInfo;
        }

        /// <summary>
        /// Gets the title of the specified window.
        /// </summary>
        private static string GetWindowTitle(IntPtr hWnd)
        {
            try
            {
                int length = GetWindowTextLength((HWND)hWnd);
                if (length <= 0)
                    return "Untitled";

                StringBuilder title = new StringBuilder(length + 1);
                GetWindowText((HWND)hWnd, title, title.Capacity);
                return title.ToString();
            }
            catch
            {
                return "Untitled";
            }
        }

        /// <summary>
        /// Determines if a window is currently fullscreen.
        /// </summary>
        private static bool IsWindowFullscreen(IntPtr hWnd)
        {
            try
            {
                var handle = (HWND)hWnd;
                if (!GetWindowRect(handle, out RECT windowRect))
                    return false;

                // Get the monitor hosting the window
                HMONITOR hMonitor = MonitorFromWindow(handle, MonitorFlags.MONITOR_DEFAULTTONEAREST);
                if (hMonitor == IntPtr.Zero)
                    return false;

                var monitorInfo = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
                if (!GetMonitorInfo(hMonitor, ref monitorInfo))
                    return false;

                // Only consider fullscreen on primary monitor
                bool isPrimaryMonitor = monitorInfo.dwFlags.HasFlag(User32.MonitorInfoFlags.MONITORINFOF_PRIMARY);
                if (!isPrimaryMonitor)
                {
                    Log.Debug($"IsWindowFullscreen: Window {hWnd} is not on primary monitor");
                    return false;
                }

                var monitorRect = monitorInfo.rcMonitor;
                
                // Calculate areas for fullscreen detection
                long windowArea = (long)(windowRect.right - windowRect.left) * (windowRect.bottom - windowRect.top);
                long monitorArea = (long)(monitorRect.right - monitorRect.left) * (monitorRect.bottom - monitorRect.top);
                bool isFullscreen = windowArea >= monitorArea * MonitoringConstants.FullscreenAreaThreshold;

                if (!isFullscreen)
                {
                    // Check extended bounds for borderless fullscreen
                    if (DwmGetWindowAttribute(hWnd, DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, out RECT extendedFrameBounds).Succeeded)
                    {
                        long extendedArea = (long)(extendedFrameBounds.right - extendedFrameBounds.left) * 
                                          (extendedFrameBounds.bottom - extendedFrameBounds.top);
                        isFullscreen = extendedArea >= monitorArea * MonitoringConstants.FullscreenAreaThreshold;
                        
                        Log.Debug($"Extended bounds check - Area: {extendedArea}, Monitor: {monitorArea}, Fullscreen: {isFullscreen}");
                    }
                }
                else
                {
                    Log.Debug($"Window bounds check - Area: {windowArea}, Monitor: {monitorArea}, Fullscreen: {isFullscreen}");
                }

                return isFullscreen;
            }
            catch (Exception ex)
            {
                Log.Debug($"Error checking fullscreen status for window {hWnd}: {ex}");
                return false;
            }
        }

        /// <summary>
        /// Validates if a PID belongs to a legitimate application with a main window.
        /// </summary>
        private bool IsValidApplicationPid(uint pid, out string processName)
        {
            processName = string.Empty;

            try
            {
                using var process = Process.GetProcessById((int)pid);

                // Exclude InfoPanel's own process
                uint currentProcessId = (uint)Environment.ProcessId;
                if (pid == currentProcessId)
                {
                    Log.Debug($"PID validation - Excluding own process: {pid}");
                    return false;
                }

                // Basic validation
                if (pid <= 4 || process.MainWindowHandle == IntPtr.Zero)
                {
                    Log.Debug($"PID validation - PID: {pid}, MainWindow: {process.MainWindowHandle}, Invalid: basic validation failed");
                    return false;
                }

                processName = process.ProcessName;
                string lowerName = processName.ToLowerInvariant();

                // Exclude common system processes and overlays
                string[] excludedProcesses =
                {
                    "dwm", "explorer", "winlogon", "csrss", "lsass", "services", "svchost",
                    "infopanel", "displaywindow", "windowsshell", "systemsettings", "shell"
                };

                foreach (string excluded in excludedProcesses)
                {
                    if (lowerName.Contains(excluded))
                    {
                        Log.Debug($"PID validation - Excluding process: {pid} ({processName})");
                        return false;
                    }
                }

                // Apply the user's exclusion list from InfoPanel.FPS.dll.ini
                if (_configuration.Current.IsProcessExcluded(processName))
                {
                    Log.Debug($"PID validation - Excluding process from config: {pid} ({processName})");
                    return false;
                }

                Log.Debug($"PID validation - PID: {pid}, Process: {processName}, Valid: true");
                return true;
            }
            catch (ArgumentException)
            {
                Log.Debug($"PID {pid} not found");
                return false;
            }
            catch (Exception ex)
            {
                Log.Debug($"Error validating PID {pid}: {ex}");
                return false;
            }
        }

        /// <summary>
        /// Disposes the service and releases resources.
        /// </summary>
        public void Dispose()
        {
            StopMonitoring();
        }
    }
}