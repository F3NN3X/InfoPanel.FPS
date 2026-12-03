using System.Runtime.InteropServices;
using InfoPanel.FPS.Native;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Direct NVML supplement for the fields Intel PresentMon's NVAPI/NVML providers do
    /// not expose on every driver: fan percent/RPM, memory and board temperatures, the
    /// 3D/compute split, memory effective clock/bandwidth and clock-throttle reasons.
    /// GPU voltage and memory power/voltage are not part of the NVML API and stay at zero.
    /// </summary>
    public sealed class NvmlTelemetryReader : IDisposable
    {
        private const int NvmlSuccess = 0;
        private const int NvmlClockMem = 2;
        private const int NvmlClockSm = 1;
        private const int NvmlThermalTargetGpu = 1;
        private const int NvmlThermalTargetMemory = 2;
        private const int NvmlThermalTargetPowerSupply = 4;
        private const int NvmlThermalTargetBoard = 8;

        private const ulong NvmlClockReasonSwPowerCap = 0x4;
        private const ulong NvmlClockReasonHwSlowdown = 0x8;
        private const ulong NvmlClockReasonSwThermalSlowdown = 0x20;
        private const ulong NvmlClockReasonHwThermalSlowdown = 0x40;
        private const ulong NvmlClockReasonHwPowerBrakeSlowdown = 0x80;
        private const ulong NvmlClockReasonBoardLimit = 0x200;

        private IntPtr _device;
        private bool _initialized;
        private bool _ownsInit;

        public bool IsAvailable => _device != IntPtr.Zero;

        private NvmlTelemetryReader(IntPtr device, bool ownsInit)
        {
            _device = device;
            _initialized = true;
            _ownsInit = ownsInit;
        }

        /// <summary>
        /// Reuses the NVML session that PresentMon's ControlLib initializes when available.
        /// This is called after the first telemetry poll, so ControlLib has already had its
        /// chance; if NVML is still uninitialized, take ownership and initialize it here.
        /// </summary>
        public static NvmlTelemetryReader? TryCreate()
        {
            try
            {
                bool ownsInit = false;
                int result = NvmlDeviceGetHandleByIndex(0, out IntPtr device);
                if (result != NvmlSuccess || device == IntPtr.Zero)
                {
                    int initResult = NvmlInit();
                    if (initResult == NvmlSuccess)
                        ownsInit = true;
                    else if (initResult != 5) // 5 = already initialized by another component
                        return null;

                    result = NvmlDeviceGetHandleByIndex(0, out device);
                    if (result != NvmlSuccess || device == IntPtr.Zero)
                    {
                        if (ownsInit)
                            NvmlShutdown();
                        return null;
                    }
                }

                return new NvmlTelemetryReader(device, ownsInit);
            }
            catch (DllNotFoundException)
            {
                return null;
            }
            catch (EntryPointNotFoundException)
            {
                return null;
            }
            catch
            {
                return null;
            }
        }

        public void Poll(ref IpmTelemetry telemetry)
        {
            if (_device == IntPtr.Zero)
                return;

            bool available = false;

            if (NvmlDeviceGetPowerUsage(_device, out uint powerMw) == NvmlSuccess && powerMw > 0)
            {
                double watts = powerMw / 1000.0;
                if (telemetry.gpu_power_w <= 0)
                    telemetry.gpu_power_w = watts;
                telemetry.gpu_card_power_w = watts;
                available = true;
            }

            if (NvmlDeviceGetEnforcedPowerLimit(_device, out uint limitMw) == NvmlSuccess && limitMw > 0)
            {
                if (telemetry.gpu_power_limit_w <= 0)
                    telemetry.gpu_power_limit_w = limitMw / 1000.0;
            }

            if (telemetry.gpu_power_w > 0 && telemetry.gpu_power_limit_w > 0)
                telemetry.gpu_power_percent = telemetry.gpu_power_w / telemetry.gpu_power_limit_w * 100.0;

            if (NvmlDeviceGetFanSpeed(_device, out uint fanPercent) == NvmlSuccess)
            {
                telemetry.gpu_fan_percent = fanPercent;
                available = true;
            }

            var fanInfo = new NvmlFanSpeedInfo
            {
                Version = (uint)(Marshal.SizeOf<NvmlFanSpeedInfo>() | (1 << 24)),
            };
            if (NvmlDeviceGetFanSpeedRPM(_device, ref fanInfo) == NvmlSuccess && fanInfo.Speed > 0)
            {
                telemetry.gpu_fan_rpm = fanInfo.Speed;
                available = true;
            }

            var thermal = new NvmlGpuThermalSettings();
            if (NvmlDeviceGetThermalSettings(_device, 0, ref thermal) == NvmlSuccess)
            {
                int sensorCount = (int)Math.Min(thermal.Count, 3u);
                for (int i = 0; i < sensorCount; i++)
                {
                    var sensor = i switch
                    {
                        0 => thermal.Sensor0,
                        1 => thermal.Sensor1,
                        _ => thermal.Sensor2,
                    };

                    if (sensor.CurrentTemp <= 0 || sensor.CurrentTemp > 150)
                        continue;

                    switch (sensor.Target)
                    {
                        case NvmlThermalTargetGpu:
                            if (telemetry.gpu_temperature_c <= 0)
                                telemetry.gpu_temperature_c = sensor.CurrentTemp;
                            break;
                        case NvmlThermalTargetMemory:
                            telemetry.gpu_memory_temperature_c = sensor.CurrentTemp;
                            break;
                        case NvmlThermalTargetPowerSupply:
                            telemetry.gpu_vr_temperature_c = sensor.CurrentTemp;
                            break;
                        case NvmlThermalTargetBoard:
                            if (telemetry.gpu_vr_temperature_c <= 0)
                                telemetry.gpu_vr_temperature_c = sensor.CurrentTemp;
                            break;
                    }

                    available = true;
                }
            }

            var utilization = new NvmlUtilization();
            if (NvmlDeviceGetUtilizationRates(_device, ref utilization) == NvmlSuccess)
            {
                telemetry.gpu_render_compute_utilization_percent = utilization.Gpu;
                if (telemetry.gpu_utilization_percent <= 0)
                    telemetry.gpu_utilization_percent = utilization.Gpu;
                if (telemetry.gpu_memory_utilization_percent <= 0)
                    telemetry.gpu_memory_utilization_percent = utilization.Memory;
                available = true;
            }

            if (NvmlDeviceGetMemoryInfo(_device, out NvmlMemory memory) == NvmlSuccess && memory.Total > 0)
            {
                if (telemetry.gpu_memory_used_mb <= 0)
                    telemetry.gpu_memory_used_mb = memory.Used / (1024.0 * 1024.0);
                if (telemetry.gpu_memory_size_mb <= 0)
                    telemetry.gpu_memory_size_mb = memory.Total / (1024.0 * 1024.0);
                available = true;
            }

            if (NvmlDeviceGetMemoryBusWidth(_device, out uint busWidth) == NvmlSuccess
                && NvmlDeviceGetClockInfo(_device, NvmlClockMem, out uint memoryClockMhz) == NvmlSuccess
                && busWidth > 0
                && memoryClockMhz > 0)
            {
                if (telemetry.gpu_memory_clock_mhz <= 0)
                    telemetry.gpu_memory_clock_mhz = memoryClockMhz;
                telemetry.gpu_memory_effective_clock_mhz = memoryClockMhz;

                // GDDR memory transfers two bits per clock; the 5090's 14001 MHz x 512-bit
                // bus resolves to the expected 1792 Gbps.
                double effectiveGbps = memoryClockMhz * 2.0 * busWidth / 8.0 / 1000.0;
                telemetry.gpu_memory_effective_bandwidth_gbps = effectiveGbps;
                telemetry.gpu_memory_max_bandwidth_bps = effectiveGbps * 1e9;
                available = true;
            }

            if (NvmlDeviceGetClockInfo(_device, NvmlClockSm, out uint smClockMhz) == NvmlSuccess && smClockMhz > 0)
            {
                if (telemetry.gpu_clock_mhz <= 0)
                    telemetry.gpu_clock_mhz = smClockMhz;
                if (telemetry.gpu_effective_clock_mhz <= 0)
                    telemetry.gpu_effective_clock_mhz = smClockMhz;
                available = true;
            }

            if (NvmlDeviceGetCurrentClocksThrottleReasons(_device, out ulong reasons) == NvmlSuccess)
            {
                if ((reasons & (NvmlClockReasonSwPowerCap | NvmlClockReasonHwPowerBrakeSlowdown | NvmlClockReasonBoardLimit)) != 0)
                    telemetry.gpu_power_limited = 1;
                if ((reasons & (NvmlClockReasonHwSlowdown | NvmlClockReasonSwThermalSlowdown | NvmlClockReasonHwThermalSlowdown)) != 0)
                    telemetry.gpu_temperature_limited = 1;
                available = true;
            }

            if (available)
                telemetry.gpu_available = 1;
        }

        public void Dispose()
        {
            if (!_initialized)
                return;

            _initialized = false;
            _device = IntPtr.Zero;

            if (_ownsInit)
            {
                try { NvmlShutdown(); } catch { }
            }
        }

        [DllImport("nvml.dll", EntryPoint = "nvmlInit", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NvmlInit();

        [DllImport("nvml.dll", EntryPoint = "nvmlShutdown", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NvmlShutdown();

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NvmlDeviceGetHandleByIndex(uint index, out IntPtr device);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerUsage", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NvmlDeviceGetPowerUsage(IntPtr device, out uint power);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetEnforcedPowerLimit", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NvmlDeviceGetEnforcedPowerLimit(IntPtr device, out uint limit);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetFanSpeed", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NvmlDeviceGetFanSpeed(IntPtr device, out uint speed);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetFanSpeedRPM", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NvmlDeviceGetFanSpeedRPM(IntPtr device, ref NvmlFanSpeedInfo fanSpeed);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetThermalSettings", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NvmlDeviceGetThermalSettings(IntPtr device, uint sensorIndex, ref NvmlGpuThermalSettings settings);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NvmlDeviceGetUtilizationRates(IntPtr device, ref NvmlUtilization utilization);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NvmlDeviceGetMemoryInfo(IntPtr device, out NvmlMemory memory);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryBusWidth", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NvmlDeviceGetMemoryBusWidth(IntPtr device, out uint busWidth);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetClockInfo", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NvmlDeviceGetClockInfo(IntPtr device, int type, out uint clockMhz);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCurrentClocksThrottleReasons", CallingConvention = CallingConvention.Cdecl)]
        private static extern int NvmlDeviceGetCurrentClocksThrottleReasons(IntPtr device, out ulong reasons);

        [StructLayout(LayoutKind.Sequential)]
        private struct NvmlUtilization
        {
            public uint Gpu;
            public uint Memory;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NvmlMemory
        {
            public ulong Total;
            public ulong Free;
            public ulong Used;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NvmlFanSpeedInfo
        {
            public uint Version;
            public uint Fan;
            public uint Speed;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NvmlThermalSensor
        {
            public int Controller;
            public int DefaultMinTemp;
            public int DefaultMaxTemp;
            public int CurrentTemp;
            public int Target;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NvmlGpuThermalSettings
        {
            public uint Count;
            public NvmlThermalSensor Sensor0;
            public NvmlThermalSensor Sensor1;
            public NvmlThermalSensor Sensor2;
        }
    }
}
