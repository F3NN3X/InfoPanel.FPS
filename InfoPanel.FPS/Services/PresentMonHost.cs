using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Owns a private PresentMonService.exe instance. The service is started when the plugin
    /// initialises (before any game/anti-cheat is running) so the ETW session already exists when
    /// capture starts, and it is tied to InfoPanel's lifetime with a kill-on-close job object.
    /// </summary>
    public sealed class PresentMonHost : IDisposable
    {
        private const uint JobObjectLimitKillOnJobClose = 0x2000;
        private const int JobObjectExtendedLimitInformation = 9;

        private readonly string _servicePath;
        private readonly string _pipeName;
        private readonly string _etwSessionName;
        private readonly string _shmPrefix;
        private readonly object _gate = new();
        private readonly object _logGate = new();
        private readonly StringBuilder _recentLog = new();

        private Process? _process;
        private IntPtr _jobHandle;
        private bool _disposed;

        public PresentMonHost(string pluginDirectory, string pipeName, string etwSessionName, string shmPrefix)
        {
            _servicePath = Path.Combine(pluginDirectory, "ThirdParty", "PresentMon", "PresentMonService.exe");
            _pipeName = pipeName;
            _etwSessionName = etwSessionName;
            _shmPrefix = shmPrefix;
        }

        public string ServicePath => _servicePath;
        public string PipeName => _pipeName;
        public bool IsRunning
        {
            get
            {
                lock (_gate)
                {
                    return _process is { HasExited: false };
                }
            }
        }

        public string RecentLog
        {
            get
            {
                lock (_logGate)
                {
                    return _recentLog.ToString();
                }
            }
        }

        public bool Start(out string error)
        {
            error = string.Empty;
            lock (_gate)
            {
                if (_disposed)
                {
                    error = "PresentMon host is disposed.";
                    return false;
                }

                if (_process is { HasExited: false })
                    return true;

                StopProcess_NoLock();
                StopStaleEtwSession();

                if (!File.Exists(_servicePath))
                {
                    error = $"PresentMonService.exe was not found at {_servicePath}.";
                    return false;
                }

                try
                {
                    var startInfo = new ProcessStartInfo
                    {
                        FileName = _servicePath,
                        WorkingDirectory = Path.GetDirectoryName(_servicePath)!,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    };

                    startInfo.ArgumentList.Add("--control-pipe");
                    startInfo.ArgumentList.Add(_pipeName);
                    startInfo.ArgumentList.Add("--etw-session-name");
                    startInfo.ArgumentList.Add(_etwSessionName);
                    startInfo.ArgumentList.Add("--shm-name-prefix");
                    startInfo.ArgumentList.Add(_shmPrefix);
                    startInfo.ArgumentList.Add("--log-level");
                    startInfo.ArgumentList.Add("warning");
                    startInfo.ArgumentList.Add("--enable-stdio-log");

                    lock (_logGate)
                    {
                        _recentLog.Clear();
                    }

                    var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
                    process.OutputDataReceived += (_, e) => AppendLog(e.Data);
                    process.ErrorDataReceived += (_, e) => AppendLog(e.Data);

                    if (!process.Start())
                    {
                        error = "PresentMonService.exe did not start.";
                        return false;
                    }

                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    _process = process;

                    TryAssignToJob(process);

                    return true;
                }
                catch (Exception ex)
                {
                    error = $"Could not start PresentMonService.exe: {ex.Message}";
                    StopProcess_NoLock();
                    return false;
                }
            }
        }

        public void Stop()
        {
            lock (_gate)
            {
                StopProcess_NoLock();
                StopStaleEtwSession();
            }
        }

        private void StopProcess_NoLock()
        {
            var process = _process;
            _process = null;

            if (process != null)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                        process.WaitForExit(3000);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"PresentMonHost: could not stop service: {ex.Message}");
                }
                finally
                {
                    process.Dispose();
                }
            }

            if (_jobHandle != IntPtr.Zero)
            {
                CloseHandle(_jobHandle);
                _jobHandle = IntPtr.Zero;
            }
        }

        private void StopStaleEtwSession()
        {
            try
            {
                // A crashed previous instance can leave its ETW session behind. Stopping it here
                // makes the next service start deterministic. This is best-effort only.
                var startInfo = new ProcessStartInfo
                {
                    FileName = "logman.exe",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
                startInfo.ArgumentList.Add("stop");
                startInfo.ArgumentList.Add(_etwSessionName);
                startInfo.ArgumentList.Add("-ets");

                using var process = Process.Start(startInfo);
                process?.WaitForExit(5000);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"PresentMonHost: stale ETW cleanup skipped: {ex.Message}");
            }
        }

        private void AppendLog(string? line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return;

            lock (_logGate)
            {
                _recentLog.AppendLine(line);
                if (_recentLog.Length > 8192)
                    _recentLog.Remove(0, _recentLog.Length - 8192);
            }
        }

        private void TryAssignToJob(Process process)
        {
            try
            {
                _jobHandle = CreateJobObject(IntPtr.Zero, null);
                if (_jobHandle == IntPtr.Zero)
                    return;

                var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
                {
                    BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
                    {
                        LimitFlags = JobObjectLimitKillOnJobClose,
                    },
                };

                int size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
                IntPtr pointer = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(info, pointer, false);
                    if (!SetInformationJobObject(_jobHandle, JobObjectExtendedLimitInformation, pointer, (uint)size))
                    {
                        CloseHandle(_jobHandle);
                        _jobHandle = IntPtr.Zero;
                        return;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(pointer);
                }

                if (!AssignProcessToJobObject(_jobHandle, process.Handle))
                {
                    // Nested jobs should work on Windows 8+, but if the parent job forbids it we
                    // still manage the process directly through Process.Kill on shutdown.
                    CloseHandle(_jobHandle);
                    _jobHandle = IntPtr.Zero;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"PresentMonHost: job object setup skipped: {ex.Message}");
                if (_jobHandle != IntPtr.Zero)
                {
                    CloseHandle(_jobHandle);
                    _jobHandle = IntPtr.Zero;
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            Stop();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string? lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr hJob, int jobObjectInfoClass, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);
    }
}
