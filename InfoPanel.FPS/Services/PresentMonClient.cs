using System.Runtime.InteropServices;
using InfoPanel.FPS.Native;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Thin, managed wrapper over PresentMonAPI2.dll: session, introspection, dynamic queries
    /// and frame queries. All native calls are serialised through <see cref="_gate"/> because the
    /// polling loop and the plugin shutdown path can touch the session from different threads.
    /// </summary>
    public sealed class PresentMonClient : IDisposable
    {
        public const int MaxSwapChains = 8;
        private const int FrameBlobFrames = 1024;

        public sealed class QueryRequest
        {
            public required string Name { get; init; }
            public required PresentMonApi.PM_METRIC Metric { get; init; }
            public required PresentMonApi.PM_STAT Stat { get; init; }
            public uint DeviceId { get; init; }
            public uint ArrayIndex { get; init; }
        }

        private sealed class QueryBinding
        {
            public required QueryRequest Request { get; init; }
            public PresentMonApi.PM_QUERY_ELEMENT Element { get; set; }
            public PresentMonApi.PM_DATA_TYPE OutputType { get; init; }
        }

        public sealed class DynamicSample
        {
            public required IReadOnlyDictionary<string, object> Values { get; init; }
            public int SwapChainIndex { get; init; }
        }

        private readonly object _gate = new();

        private PresentMonNative? _native;
        private IntPtr _session;
        private bool _disposed;

        private IntPtr _dynamicQuery;
        private QueryBinding[] _dynamicBindings = Array.Empty<QueryBinding>();
        private IntPtr _dynamicBlob;
        private int _dynamicBlobSize;
        private int _dynamicBlobAllocation;

        private IntPtr _frameQuery;
        private QueryBinding? _frameBinding;
        private IntPtr _frameBlob;
        private int _frameBlobSize;
        private int _frameBlobAllocation;

        public PresentMonIntrospection? Introspection { get; private set; }
        public PresentMonApi.PM_VERSION ApiVersion { get; private set; }
        public PresentMonApi.PM_STATUS LastPollStatus { get; private set; } = PresentMonApi.PM_STATUS.SUCCESS;
        public bool IsOpen => _session != IntPtr.Zero;
        public bool HasDynamicQuery => _dynamicQuery != IntPtr.Zero;
        public bool HasFrameQuery => _frameQuery != IntPtr.Zero;

        /// <summary>
        /// Loads PresentMonAPI2.dll and opens a session. When <paramref name="pipeName"/> is supplied
        /// the client talks to a private service instance, otherwise it uses the default pipe of an
        /// installed shared service.
        /// </summary>
        public bool Open(string dllPath, string? pipeName, int timeoutMs, out string error)
        {
            error = string.Empty;
            lock (_gate)
            {
                if (_session != IntPtr.Zero)
                    return true;

                try
                {
                    _native ??= new PresentMonNative(dllPath);
                }
                catch (Exception ex)
                {
                    error = $"Could not load PresentMonAPI2.dll: {ex.Message}";
                    return false;
                }

                var deadline = Environment.TickCount64 + timeoutMs;
                PresentMonApi.PM_STATUS status;

                while (true)
                {
                    status = pipeName == null
                        ? _native.OpenSession(out _session)
                        : _native.OpenSessionWithPipe(out _session, pipeName);

                    if (status == PresentMonApi.PM_STATUS.SUCCESS && _session != IntPtr.Zero)
                        break;

                    _session = IntPtr.Zero;
                    if (Environment.TickCount64 >= deadline)
                    {
                        error = $"Could not open a PresentMon session ({status}).";
                        return false;
                    }

                    Thread.Sleep(200);
                }

                var versionStatus = _native.GetApiVersion(out var version);
                if (versionStatus == PresentMonApi.PM_STATUS.SUCCESS)
                {
                    ApiVersion = version;
                }

                // These are best-effort: older services or restricted environments may refuse them.
                _native.SetTelemetryPollingPeriod(_session, 0, 250);
                _native.SetEtwFlushPeriod(_session, 100);

                if (!LoadIntrospection(out error))
                {
                    CloseSession();
                    return false;
                }

                return true;
            }
        }

        private bool LoadIntrospection(out string error)
        {
            error = string.Empty;
            if (_native == null || _session == IntPtr.Zero)
            {
                error = "PresentMon session is not open.";
                return false;
            }

            var status = _native.GetIntrospectionRoot(_session, out var root);
            if (status != PresentMonApi.PM_STATUS.SUCCESS || root == IntPtr.Zero)
            {
                error = $"Could not read PresentMon introspection ({status}).";
                return false;
            }

            try
            {
                Introspection = PresentMonIntrospection.Parse(root);
                return true;
            }
            catch (Exception ex)
            {
                error = $"Could not parse PresentMon introspection: {ex.Message}";
                return false;
            }
            finally
            {
                _native.FreeIntrospectionRoot(root);
            }
        }

        public PresentMonApi.PM_STATUS StartTracking(uint processId)
        {
            lock (_gate)
            {
                if (_native == null || _session == IntPtr.Zero)
                    return PresentMonApi.PM_STATUS.SESSION_NOT_OPEN;

                var status = _native.StartTrackingProcess(_session, processId);
                return status == PresentMonApi.PM_STATUS.ALREADY_TRACKING_PROCESS
                    ? PresentMonApi.PM_STATUS.SUCCESS
                    : status;
            }
        }

        public void StopTracking(uint processId)
        {
            lock (_gate)
            {
                if (_native == null || _session == IntPtr.Zero)
                    return;

                try
                {
                    _native.StopTrackingProcess(_session, processId);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"PresentMonClient: StopTrackingProcess failed: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Registers one dynamic query containing all requested metrics. Requests must already be
        /// filtered against introspection; PresentMon 2.5+ rejects unsupported elements.
        /// </summary>
        public bool RegisterDynamicQuery(IReadOnlyList<QueryRequest> requests, double windowMs, double metricOffsetMs, out string error)
        {
            error = string.Empty;
            lock (_gate)
            {
                if (_native == null || _session == IntPtr.Zero)
                {
                    error = "PresentMon session is not open.";
                    return false;
                }

                if (requests.Count == 0)
                {
                    error = "No PresentMon metrics are available.";
                    return false;
                }

                FreeDynamicQuery();

                var bindings = new QueryBinding[requests.Count];
                var elements = new PresentMonApi.PM_QUERY_ELEMENT[requests.Count];

                for (int i = 0; i < requests.Count; i++)
                {
                    var request = requests[i];
                    var metricInfo = Introspection?.GetMetric(request.Metric);
                    if (metricInfo == null)
                    {
                        error = $"Metric {request.Metric} is not exposed by this PresentMon build.";
                        return false;
                    }

                    elements[i] = new PresentMonApi.PM_QUERY_ELEMENT
                    {
                        metric = (int)request.Metric,
                        stat = (int)request.Stat,
                        deviceId = request.DeviceId,
                        arrayIndex = request.ArrayIndex,
                        dataOffset = 0,
                        dataSize = 0,
                    };

                    // Averages are always returned as doubles; other stats keep the metric's type.
                    var outputType = request.Stat is PresentMonApi.PM_STAT.AVG or PresentMonApi.PM_STAT.NON_ZERO_AVG
                        ? PresentMonApi.PM_DATA_TYPE.DOUBLE
                        : metricInfo.PolledType;

                    bindings[i] = new QueryBinding
                    {
                        Request = request,
                        OutputType = outputType,
                    };
                }

                var status = _native.RegisterDynamicQuery(
                    _session,
                    out var query,
                    elements,
                    (ulong)elements.Length,
                    windowMs,
                    metricOffsetMs);

                if (status != PresentMonApi.PM_STATUS.SUCCESS || query == IntPtr.Zero)
                {
                    error = $"PresentMon rejected the dynamic query ({status}).";
                    return false;
                }

                // Registration fills in dataOffset/dataSize. The service lays elements out in order,
                // so the last element marks the end of one swap-chain blob.
                int blobSize = checked((int)(elements[^1].dataOffset + elements[^1].dataSize));
                if (blobSize <= 0)
                {
                    _native.FreeDynamicQuery(query);
                    error = "PresentMon returned an empty dynamic query blob.";
                    return false;
                }

                for (int i = 0; i < bindings.Length; i++)
                {
                    bindings[i].Element = elements[i];
                }

                _dynamicQuery = query;
                _dynamicBindings = bindings;
                _dynamicBlobSize = blobSize;
                _dynamicBlobAllocation = blobSize * MaxSwapChains;
                _dynamicBlob = Marshal.AllocHGlobal(_dynamicBlobAllocation);

                return true;
            }
        }

        /// <summary>
        /// Polls the registered dynamic query for the given process. Returns null when the process
        /// has no swap chain yet or the poll fails.
        /// </summary>
        public DynamicSample? PollDynamic(uint processId)
        {
            lock (_gate)
            {
                if (_native == null || _dynamicQuery == IntPtr.Zero || _dynamicBlob == IntPtr.Zero)
                    return null;

                uint swapChains = MaxSwapChains;
                var status = _native.PollDynamicQuery(_dynamicQuery, processId, _dynamicBlob, ref swapChains);
                LastPollStatus = status;
                if (status != PresentMonApi.PM_STATUS.SUCCESS || swapChains == 0)
                    return null;

                int count = Math.Min((int)swapChains, MaxSwapChains);
                int bestIndex = 0;
                double bestFps = double.MinValue;
                Dictionary<string, object>? bestValues = null;

                for (int i = 0; i < count; i++)
                {
                    var blob = IntPtr.Add(_dynamicBlob, i * _dynamicBlobSize);
                    var values = ReadBindings(blob, _dynamicBindings);

                    double fps = 0;
                    if (values.TryGetValue(MetricNames.DisplayedFps, out var displayed) && displayed is double d1)
                        fps = d1;
                    else if (values.TryGetValue(MetricNames.PresentedFps, out var presented) && presented is double d2)
                        fps = d2;
                    else if (values.TryGetValue(MetricNames.ApplicationFps, out var application) && application is double d3)
                        fps = d3;

                    if (bestValues == null || fps > bestFps)
                    {
                        bestValues = values;
                        bestFps = fps;
                        bestIndex = i;
                    }
                }

                return bestValues == null
                    ? null
                    : new DynamicSample { Values = bestValues, SwapChainIndex = bestIndex };
            }
        }

        /// <summary>
        /// Registers a frame query that yields one CPU frame-time value per presented frame.
        /// Used for accurate 1% / 0.1% low calculation.
        /// </summary>
        public bool RegisterFrameQuery(PresentMonApi.PM_METRIC metric, uint deviceId, out string error)
        {
            error = string.Empty;
            lock (_gate)
            {
                if (_native == null || _session == IntPtr.Zero)
                {
                    error = "PresentMon session is not open.";
                    return false;
                }

                var metricInfo = Introspection?.GetMetric(metric);
                if (metricInfo == null)
                {
                    error = $"Metric {metric} is not exposed by this PresentMon build.";
                    return false;
                }

                if (metricInfo.Type is not (PresentMonApi.PM_METRIC_TYPE.FRAME_EVENT or PresentMonApi.PM_METRIC_TYPE.DYNAMIC_FRAME))
                {
                    error = $"Metric {metric} is not a frame metric.";
                    return false;
                }

                FreeFrameQuery();

                var elements = new[]
                {
                    new PresentMonApi.PM_QUERY_ELEMENT
                    {
                        metric = (int)metric,
                        stat = (int)PresentMonApi.PM_STAT.NONE,
                        deviceId = deviceId,
                        arrayIndex = 0,
                    },
                };

                var status = _native.RegisterFrameQuery(_session, out var query, elements, 1, out var blobSize);
                if (status != PresentMonApi.PM_STATUS.SUCCESS || query == IntPtr.Zero || blobSize == 0)
                {
                    error = $"PresentMon rejected the frame query ({status}).";
                    return false;
                }

                _frameQuery = query;
                _frameBinding = new QueryBinding
                {
                    Request = new QueryRequest
                    {
                        Name = MetricNames.FrameTimeRaw,
                        Metric = metric,
                        Stat = PresentMonApi.PM_STAT.NONE,
                        DeviceId = deviceId,
                    },
                    Element = elements[0],
                    OutputType = metricInfo.FrameType,
                };
                _frameBlobSize = checked((int)blobSize);
                _frameBlobAllocation = _frameBlobSize * FrameBlobFrames;
                _frameBlob = Marshal.AllocHGlobal(_frameBlobAllocation);

                return true;
            }
        }

        /// <summary>
        /// Consumes up to <see cref="FrameBlobFrames"/> frames and returns their values.
        /// </summary>
        public IReadOnlyList<double> ConsumeFrameTimes(uint processId)
        {
            lock (_gate)
            {
                if (_native == null || _frameQuery == IntPtr.Zero || _frameBlob == IntPtr.Zero || _frameBinding == null)
                    return Array.Empty<double>();

                uint count = FrameBlobFrames;
                var status = _native.ConsumeFrames(_frameQuery, processId, _frameBlob, ref count);
                if (status != PresentMonApi.PM_STATUS.SUCCESS || count == 0)
                    return Array.Empty<double>();

                var values = new List<double>((int)Math.Min(count, FrameBlobFrames));
                for (int i = 0; i < count && i < FrameBlobFrames; i++)
                {
                    var blob = IntPtr.Add(_frameBlob, i * _frameBlobSize);
                    var value = ReadValue(blob, _frameBinding);
                    if (value is double d && d > 0)
                        values.Add(d);
                    else if (value is uint ui && ui > 0)
                        values.Add(ui);
                    else if (value is ulong ul && ul > 0)
                        values.Add(ul);
                    else if (value is int n && n > 0)
                        values.Add(n);
                }

                return values;
            }
        }

        private static Dictionary<string, object> ReadBindings(IntPtr blob, QueryBinding[] bindings)
        {
            var values = new Dictionary<string, object>(bindings.Length, StringComparer.Ordinal);
            foreach (var binding in bindings)
            {
                var value = ReadValue(blob, binding);
                if (value != null)
                    values[binding.Request.Name] = value;
            }

            return values;
        }

        private static object? ReadValue(IntPtr blob, QueryBinding binding)
        {
            var pointer = IntPtr.Add(blob, checked((int)binding.Element.dataOffset));

            return binding.OutputType switch
            {
                PresentMonApi.PM_DATA_TYPE.DOUBLE => Marshal.PtrToStructure<double>(pointer),
                PresentMonApi.PM_DATA_TYPE.INT32 => Marshal.ReadInt32(pointer),
                PresentMonApi.PM_DATA_TYPE.UINT32 => (uint)Marshal.ReadInt32(pointer),
                PresentMonApi.PM_DATA_TYPE.UINT64 => (ulong)Marshal.ReadInt64(pointer),
                PresentMonApi.PM_DATA_TYPE.BOOL => Marshal.ReadByte(pointer) != 0,
                PresentMonApi.PM_DATA_TYPE.ENUM => Marshal.ReadInt32(pointer),
                PresentMonApi.PM_DATA_TYPE.STRING => Marshal.PtrToStringAnsi(pointer) ?? string.Empty,
                _ => null,
            };
        }

        private void FreeDynamicQuery()
        {
            if (_dynamicQuery != IntPtr.Zero && _native != null)
            {
                try { _native.FreeDynamicQuery(_dynamicQuery); }
                catch (Exception ex) { Console.WriteLine($"PresentMonClient: FreeDynamicQuery failed: {ex.Message}"); }
            }

            _dynamicQuery = IntPtr.Zero;
            _dynamicBindings = Array.Empty<QueryBinding>();
            _dynamicBlobSize = 0;
            _dynamicBlobAllocation = 0;

            if (_dynamicBlob != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_dynamicBlob);
                _dynamicBlob = IntPtr.Zero;
            }
        }

        private void FreeFrameQuery()
        {
            if (_frameQuery != IntPtr.Zero && _native != null)
            {
                try { _native.FreeFrameQuery(_frameQuery); }
                catch (Exception ex) { Console.WriteLine($"PresentMonClient: FreeFrameQuery failed: {ex.Message}"); }
            }

            _frameQuery = IntPtr.Zero;
            _frameBinding = null;
            _frameBlobSize = 0;
            _frameBlobAllocation = 0;

            if (_frameBlob != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_frameBlob);
                _frameBlob = IntPtr.Zero;
            }
        }

        private void CloseSession()
        {
            if (_session != IntPtr.Zero && _native != null)
            {
                try { _native.CloseSession(_session); }
                catch (Exception ex) { Console.WriteLine($"PresentMonClient: CloseSession failed: {ex.Message}"); }
            }

            _session = IntPtr.Zero;
        }

        public void Close()
        {
            lock (_gate)
            {
                FreeDynamicQuery();
                FreeFrameQuery();
                CloseSession();
                Introspection = null;
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            Close();
            _native?.Dispose();
            _native = null;
        }
    }

    internal static class MetricNames
    {
        public const string DisplayedFps = "displayed-fps";
        public const string PresentedFps = "presented-fps";
        public const string ApplicationFps = "application-fps";
        public const string FrameTime = "frame-time";
        public const string FrameTimeP99 = "frame-time-p99";
        public const string FrameTimeRaw = "frame-time-raw";
        public const string GpuTime = "gpu-time";
        public const string GpuBusy = "gpu-busy";
        public const string GpuWait = "gpu-wait";
        public const string CpuBusy = "cpu-busy";
        public const string CpuWait = "cpu-wait";
        public const string DisplayLatency = "display-latency";
        public const string GpuLatency = "gpu-latency";
        public const string DroppedFrames = "dropped-frames";
        public const string AnimationError = "animation-error";
        public const string GpuPower = "gpu-power";
        public const string GpuTemperature = "gpu-temperature";
        public const string GpuClock = "gpu-clock";
        public const string GpuMemoryUsed = "gpu-memory-used";
        public const string GpuUtilization = "gpu-utilization";
        public const string CpuUtilization = "cpu-utilization";
        public const string CpuPower = "cpu-power";
        public const string CpuTemperature = "cpu-temperature";
        public const string CpuClock = "cpu-clock";
        public const string GpuName = "gpu-name";
        public const string PresentMode = "present-mode";
        public const string GraphicsApi = "graphics-api";
        public const string FrameType = "frame-type";
        public const string SyncInterval = "sync-interval";
        public const string AllowsTearing = "allows-tearing";
    }
}
