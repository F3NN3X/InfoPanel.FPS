using System.Globalization;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace InfoPanel.FPS.Etw
{
    /// <summary>
    /// Owns one persistent ETW session for the plugin lifetime. The session is created at
    /// plugin startup (before games and anti-cheat start) and providers are only enabled while a
    /// target is tracked, mirroring PresentMon 2.5+'s service lifecycle:
    ///   StartTraceW once at startup -> EnableTraceEx2/DisableTraceEx2 when tracking changes.
    /// </summary>
    public sealed class EtwSessionHost : IDisposable
    {
        private readonly object _gate = new();
        private readonly FrameTimeCalculator _calculator = new();

        // Stored as object so TraceEvent is not required while the host enumerates plugin types.
        private object? _session;
        private Task? _processingTask;
        private uint _targetPid;
        private IntPtr _targetWindow;
        private bool _providersEnabled;
        private bool _disposed;
        private long _acceptEventsAfterTicks;
        private string _status = "Not started";
        private int _lastFlipInterval;
        private uint _lastPresentFlags;

        public bool IsStarted
        {
            get
            {
                lock (_gate)
                {
                    return _session != null;
                }
            }
        }

        public string Status
        {
            get
            {
                lock (_gate)
                {
                    return _status;
                }
            }
        }

        public int LastFlipInterval
        {
            get
            {
                lock (_gate)
                {
                    return _lastFlipInterval;
                }
            }
        }

        public uint LastPresentFlags
        {
            get
            {
                lock (_gate)
                {
                    return _lastPresentFlags;
                }
            }
        }

        public void Start()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    _status = "Disposed";
                    return;
                }

                if (_session != null)
                    return;

                CleanupStaleSessions();

                try
                {
                    var session = new TraceEventSession(EtwProviders.SessionName);
                    _session = session;
                    session.Source.Dynamic.All += OnEvent;

                    _processingTask = Task.Factory.StartNew(
                        () => session.Source.Process(),
                        TaskCreationOptions.LongRunning);

                    _status = "ETW session ready";
                }
                catch (Exception ex)
                {
                    (_session as TraceEventSession)?.Dispose();
                    _session = null;
                    _status = $"ETW unavailable: {ex.Message}";
                    Console.WriteLine($"EtwSessionHost: {_status}");
                }
            }
        }

        public void SetTarget(uint processId, IntPtr windowHandle)
        {
            lock (_gate)
            {
                if (_session == null)
                {
                    _status = "ETW session is not available";
                    return;
                }

                _targetPid = processId;
                _targetWindow = windowHandle;
                _calculator.Reset();
                _lastFlipInterval = 0;
                _lastPresentFlags = 0;
                EnsureProvidersEnabled_NoLock();

                // Discard buffered/catch-up events from around the provider toggle.
                _acceptEventsAfterTicks = DateTime.Now.Ticks + TimeSpan.FromMilliseconds(750).Ticks;

                _status = $"Capturing PID {processId}";
            }
        }

        public void ClearTarget()
        {
            lock (_gate)
            {
                _targetPid = 0;
                _targetWindow = IntPtr.Zero;
                _acceptEventsAfterTicks = 0;
                _calculator.Reset();
                DisableProviders_NoLock();
                _status = _session == null ? _status : "ETW session ready";
            }
        }

        public FrameTimeSnapshot GetSnapshot()
        {
            lock (_gate)
            {
                return _calculator.GetSnapshot();
            }
        }

        private void OnEvent(object dataObject)
        {
            if (dataObject is not TraceEvent data)
                return;

            uint targetPid;
            IntPtr targetWindow;
            long acceptEventsAfter;

            lock (_gate)
            {
                targetPid = _targetPid;
                targetWindow = _targetWindow;
                acceptEventsAfter = _acceptEventsAfterTicks;
            }

            if (targetPid == 0 || data.ProcessID != targetPid)
                return;

            if (data.TimeStamp.Ticks < acceptEventsAfter)
                return;

            if (data.ProviderGuid == EtwProviders.DxgKrnl
                && (int)data.ID == EtwProviders.DxgKrnlPresentEventId)
            {
                long hwnd = GetPayloadLong(data, "hWindow");
                long source = GetPayloadLong(data, "hSrcAllocHandle");
                long context = GetPayloadLong(data, "hContext");
                int flipInterval = (int)GetPayloadLong(data, "FlipInterval");
                uint flags = (uint)GetPayloadLong(data, "Flags");

                string key = source != 0
                    ? $"src:{source}"
                    : context != 0 ? $"ctx:{context}" : "dxg";

                bool matchesWindow = targetWindow != IntPtr.Zero
                    && hwnd != 0
                    && hwnd == targetWindow.ToInt64();

                lock (_gate)
                {
                    if (_targetPid != targetPid)
                        return;

                    _calculator.OnPresent(
                        data.TimeStamp.Ticks,
                        key,
                        "DXGI",
                        matchesWindow,
                        flipInterval);

                    if (_calculator.IsPrimaryKey(key))
                    {
                        _lastFlipInterval = flipInterval;
                        _lastPresentFlags = flags;
                    }
                }
            }
            else if (data.ProviderGuid == EtwProviders.D3D9
                && (int)data.ID == EtwProviders.D3D9PresentStartEventId)
            {
                lock (_gate)
                {
                    if (_targetPid != targetPid)
                        return;

                    _calculator.OnPresent(
                        data.TimeStamp.Ticks,
                        "d3d9",
                        "D3D9",
                        false,
                        0);
                }
            }
        }

        private void EnsureProvidersEnabled_NoLock()
        {
            if (_providersEnabled || _session is not TraceEventSession session)
                return;

            try
            {
                session.EnableProvider(
                    EtwProviders.DxgKrnl,
                    TraceEventLevel.Informational,
                    0x1);

                session.EnableProvider(
                    EtwProviders.D3D9,
                    TraceEventLevel.Informational,
                    0x1);

                _providersEnabled = true;
            }
            catch (Exception ex)
            {
                _status = $"ETW provider enable failed: {ex.Message}";
                Console.WriteLine($"EtwSessionHost: {_status}");
            }
        }

        private void DisableProviders_NoLock()
        {
            if (!_providersEnabled || _session is not TraceEventSession session)
                return;

            try { session.DisableProvider(EtwProviders.DxgKrnl); }
            catch (Exception ex) { Console.WriteLine($"EtwSessionHost: disable DxgKrnl: {ex.Message}"); }

            try { session.DisableProvider(EtwProviders.D3D9); }
            catch (Exception ex) { Console.WriteLine($"EtwSessionHost: disable D3D9: {ex.Message}"); }

            _providersEnabled = false;
        }

        private static void CleanupStaleSessions()
        {
            try
            {
                foreach (var name in TraceEventSession.GetActiveSessionNames())
                {
                    if (name.StartsWith(EtwProviders.SessionNamePrefix, StringComparison.OrdinalIgnoreCase))
                        TraceSessionControl.Stop(name);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"EtwSessionHost: stale session cleanup skipped: {ex.Message}");
            }
        }

        private static long GetPayloadLong(object dataObject, string name)
        {
            if (dataObject is not TraceEvent data)
                return 0;

            try
            {
                var value = data.PayloadByName(name);
                return value switch
                {
                    null => 0,
                    long l => l,
                    int i => i,
                    uint u => u,
                    ulong ul => unchecked((long)ul),
                    short s => s,
                    ushort us => us,
                    byte b => b,
                    _ => Convert.ToInt64(value, CultureInfo.InvariantCulture),
                };
            }
            catch
            {
                return 0;
            }
        }

        public void Dispose()
        {
            TraceEventSession? session;
            Task? processingTask;

            lock (_gate)
            {
                if (_disposed)
                    return;

                _disposed = true;
                _targetPid = 0;
                DisableProviders_NoLock();
                session = _session as TraceEventSession;
                processingTask = _processingTask;
                _session = null;
                _processingTask = null;
            }

            if (session == null)
                return;

            try { session.Source.StopProcessing(); }
            catch (Exception ex) { Console.WriteLine($"EtwSessionHost: StopProcessing: {ex.Message}"); }

            try { processingTask?.Wait(2000); }
            catch (Exception ex) { Console.WriteLine($"EtwSessionHost: processing task: {ex.Message}"); }

            try { session.Dispose(); }
            catch (Exception ex) { Console.WriteLine($"EtwSessionHost: session dispose: {ex.Message}"); }
        }
    }
}
