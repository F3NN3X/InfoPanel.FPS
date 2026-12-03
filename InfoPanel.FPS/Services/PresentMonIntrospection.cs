using System.Runtime.InteropServices;
using InfoPanel.FPS.Native;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Managed view of a PresentMon introspection tree. The tree is copied out of native memory
    /// and the native root is freed immediately, so nothing here needs to be marshalled later.
    /// </summary>
    public sealed class PresentMonIntrospection
    {
        public sealed class MetricInfo
        {
            public PresentMonApi.PM_METRIC Id { get; init; }
            public PresentMonApi.PM_METRIC_TYPE Type { get; init; }
            public PresentMonApi.PM_UNIT Unit { get; init; }
            public PresentMonApi.PM_UNIT PreferredUnitHint { get; init; }
            public PresentMonApi.PM_DATA_TYPE PolledType { get; init; }
            public PresentMonApi.PM_DATA_TYPE FrameType { get; init; }
            public PresentMonApi.PM_ENUM EnumId { get; init; }
            public HashSet<PresentMonApi.PM_STAT> SupportedStats { get; } = new();
            public Dictionary<uint, DeviceMetricInfo> Devices { get; } = new();
        }

        public sealed class DeviceMetricInfo
        {
            public uint DeviceId { get; init; }
            public PresentMonApi.PM_METRIC_AVAILABILITY Availability { get; init; }
            public uint ArraySize { get; init; }
            public bool IsAvailable => Availability == PresentMonApi.PM_METRIC_AVAILABILITY.AVAILABLE;
        }

        public sealed class DeviceInfo
        {
            public uint Id { get; init; }
            public PresentMonApi.PM_DEVICE_TYPE Type { get; init; }
            public PresentMonApi.PM_DEVICE_VENDOR Vendor { get; init; }
            public string Name { get; init; } = string.Empty;
            public byte[] Luid { get; init; } = Array.Empty<byte>();
        }

        public sealed class UnitInfo
        {
            public PresentMonApi.PM_UNIT Id { get; init; }
            public PresentMonApi.PM_UNIT BaseUnitId { get; init; }
            public double Scale { get; init; }
        }

        public IReadOnlyDictionary<PresentMonApi.PM_METRIC, MetricInfo> Metrics { get; }
        public IReadOnlyDictionary<uint, DeviceInfo> Devices { get; }
        public IReadOnlyDictionary<PresentMonApi.PM_UNIT, UnitInfo> Units { get; }

        private PresentMonIntrospection(
            Dictionary<PresentMonApi.PM_METRIC, MetricInfo> metrics,
            Dictionary<uint, DeviceInfo> devices,
            Dictionary<PresentMonApi.PM_UNIT, UnitInfo> units)
        {
            Metrics = metrics;
            Devices = devices;
            Units = units;
        }

        public MetricInfo? GetMetric(PresentMonApi.PM_METRIC metric)
            => Metrics.TryGetValue(metric, out var info) ? info : null;

        /// <summary>
        /// Returns true when the metric is available on the given device.
        /// Device id 0 is the universal device; static metrics may be reported only for
        /// the system device, which PresentMon tolerates for device 0.
        /// </summary>
        public bool IsAvailable(PresentMonApi.PM_METRIC metric, uint deviceId)
        {
            var info = GetMetric(metric);
            if (info == null)
                return false;

            if (info.Devices.TryGetValue(deviceId, out var deviceMetric))
                return deviceMetric.IsAvailable;

            // PresentMon allows static system metrics to be queried on device 0 even when
            // they are only listed for the system device.
            if (info.Type == PresentMonApi.PM_METRIC_TYPE.STATIC
                && deviceId == PresentMonApi.UniversalDeviceId
                && info.Devices.TryGetValue(PresentMonApi.SystemDeviceId, out var systemMetric))
            {
                return systemMetric.IsAvailable;
            }

            return false;
        }

        public bool SupportsStat(PresentMonApi.PM_METRIC metric, PresentMonApi.PM_STAT stat)
        {
            var info = GetMetric(metric);
            return info != null && info.SupportedStats.Contains(stat);
        }

        /// <summary>
        /// Converts a value from one unit to another using the scale information in the
        /// introspection tree. Returns the value unchanged when the units are unrelated.
        /// </summary>
        public double ConvertUnit(double value, PresentMonApi.PM_UNIT from, PresentMonApi.PM_UNIT to)
        {
            if (from == to)
                return value;

            if (from == PresentMonApi.PM_UNIT.RATIO && to == PresentMonApi.PM_UNIT.PERCENT)
                return value * 100.0;
            if (from == PresentMonApi.PM_UNIT.PERCENT && to == PresentMonApi.PM_UNIT.RATIO)
                return value / 100.0;

            if (!Units.TryGetValue(from, out var fromUnit) || !Units.TryGetValue(to, out var toUnit))
                return value;

            if (fromUnit.BaseUnitId != toUnit.BaseUnitId)
                return value;

            if (toUnit.Scale == 0)
                return value;

            return value * (fromUnit.Scale / toUnit.Scale);
        }

        public static PresentMonIntrospection Parse(IntPtr rootPointer)
        {
            var root = Marshal.PtrToStructure<PresentMonApi.PM_INTROSPECTION_ROOT>(rootPointer);

            var metrics = new Dictionary<PresentMonApi.PM_METRIC, MetricInfo>();
            foreach (var metricPointer in ReadPointerArray(root.pMetrics))
            {
                var native = Marshal.PtrToStructure<PresentMonApi.PM_INTROSPECTION_METRIC>(metricPointer);
                var typeInfo = native.pTypeInfo != IntPtr.Zero
                    ? Marshal.PtrToStructure<PresentMonApi.PM_INTROSPECTION_DATA_TYPE_INFO>(native.pTypeInfo)
                    : default;

                var metric = new MetricInfo
                {
                    Id = (PresentMonApi.PM_METRIC)native.id,
                    Type = (PresentMonApi.PM_METRIC_TYPE)native.type,
                    Unit = (PresentMonApi.PM_UNIT)native.unit,
                    PreferredUnitHint = (PresentMonApi.PM_UNIT)native.preferredUnitHint,
                    PolledType = (PresentMonApi.PM_DATA_TYPE)typeInfo.polledType,
                    FrameType = (PresentMonApi.PM_DATA_TYPE)typeInfo.frameType,
                    EnumId = (PresentMonApi.PM_ENUM)typeInfo.enumId,
                };

                foreach (var statPointer in ReadPointerArray(native.pStatInfo))
                {
                    var stat = Marshal.PtrToStructure<PresentMonApi.PM_INTROSPECTION_STAT_INFO>(statPointer);
                    metric.SupportedStats.Add((PresentMonApi.PM_STAT)stat.stat);
                }

                foreach (var devicePointer in ReadPointerArray(native.pDeviceMetricInfo))
                {
                    var deviceMetric = Marshal.PtrToStructure<PresentMonApi.PM_INTROSPECTION_DEVICE_METRIC_INFO>(devicePointer);
                    metric.Devices[deviceMetric.deviceId] = new DeviceMetricInfo
                    {
                        DeviceId = deviceMetric.deviceId,
                        Availability = (PresentMonApi.PM_METRIC_AVAILABILITY)deviceMetric.availability,
                        ArraySize = deviceMetric.arraySize,
                    };
                }

                metrics[metric.Id] = metric;
            }

            var devices = new Dictionary<uint, DeviceInfo>();
            foreach (var devicePointer in ReadPointerArray(root.pDevices))
            {
                var native = Marshal.PtrToStructure<PresentMonApi.PM_INTROSPECTION_DEVICE>(devicePointer);
                byte[] luid = Array.Empty<byte>();

                if (native.pLuid != IntPtr.Zero)
                {
                    var nativeLuid = Marshal.PtrToStructure<PresentMonApi.PM_INTROSPECTION_DEVICE_LUID>(native.pLuid);
                    if (nativeLuid.pData != IntPtr.Zero && nativeLuid.size > 0)
                    {
                        luid = new byte[nativeLuid.size];
                        Marshal.Copy(nativeLuid.pData, luid, 0, luid.Length);
                    }
                }

                devices[native.id] = new DeviceInfo
                {
                    Id = native.id,
                    Type = (PresentMonApi.PM_DEVICE_TYPE)native.type,
                    Vendor = (PresentMonApi.PM_DEVICE_VENDOR)native.vendor,
                    Name = ReadString(native.pName),
                    Luid = luid,
                };
            }

            var units = new Dictionary<PresentMonApi.PM_UNIT, UnitInfo>();
            foreach (var unitPointer in ReadPointerArray(root.pUnits))
            {
                var native = Marshal.PtrToStructure<PresentMonApi.PM_INTROSPECTION_UNIT>(unitPointer);
                units[(PresentMonApi.PM_UNIT)native.id] = new UnitInfo
                {
                    Id = (PresentMonApi.PM_UNIT)native.id,
                    BaseUnitId = (PresentMonApi.PM_UNIT)native.baseUnitId,
                    Scale = native.scale,
                };
            }

            return new PresentMonIntrospection(metrics, devices, units);
        }

        private static IEnumerable<IntPtr> ReadPointerArray(IntPtr objectArrayPointer)
        {
            if (objectArrayPointer == IntPtr.Zero)
                yield break;

            var array = Marshal.PtrToStructure<PresentMonApi.PM_INTROSPECTION_OBJARRAY>(objectArrayPointer);
            if (array.pData == IntPtr.Zero)
                yield break;

            ulong count = (ulong)array.size;
            if (count == 0)
                yield break;

            // Guard against corrupt/hostile introspection data.
            if (count > 1_000_000)
                throw new InvalidOperationException($"PresentMon introspection array is implausibly large ({count}).");

            for (ulong i = 0; i < count; i++)
            {
                yield return Marshal.ReadIntPtr(array.pData, checked((int)(i * (ulong)IntPtr.Size)));
            }
        }

        private static string ReadString(IntPtr stringPointer)
        {
            if (stringPointer == IntPtr.Zero)
                return string.Empty;

            var str = Marshal.PtrToStructure<PresentMonApi.PM_INTROSPECTION_STRING>(stringPointer);
            return str.pData == IntPtr.Zero ? string.Empty : Marshal.PtrToStringAnsi(str.pData) ?? string.Empty;
        }
    }
}
