using System.Runtime.InteropServices;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Infers rendering API, upscaler and frame-generation technology from the modules
    /// loaded by the game process. Uses a single Toolhelp snapshot and never reads process
    /// memory, which keeps the plugin's anti-cheat profile closer to a normal overlay.
    /// </summary>
    public static class GraphicsApiDetector
    {
        private const uint TH32CS_SNAPMODULE = 0x00000008;
        private const uint TH32CS_SNAPMODULE32 = 0x00000010;
        private const int MAX_MODULE_NAME32 = 255;
        private const int MAX_PATH = 260;
        private static readonly IntPtr InvalidHandleValue = new(-1);

        public readonly record struct ProcessInsights(
            string? GraphicsApi,
            string? Upscaler,
            string? FrameGeneration,
            string? ExecutablePath);

        /// <summary>
        /// Takes one module snapshot and returns all inferred rendering information.
        /// </summary>
        public static ProcessInsights DetectAll(uint processId)
        {
            var snapshot = GetModuleSnapshot(processId);
            if (snapshot == null)
                return default;

            var modules = snapshot.Value.Modules;
            return new ProcessInsights(
                DetectGraphicsApi(modules),
                DetectUpscaler(modules),
                DetectFrameGeneration(modules),
                snapshot.Value.ExecutablePath);
        }

        public static string? Detect(uint processId)
            => DetectAll(processId).GraphicsApi;

        public static string? DetectFrameGeneration(uint processId)
            => DetectAll(processId).FrameGeneration;

        private static string? DetectGraphicsApi(List<string> modules)
        {
            bool hasD3D12 = HasModule(modules, "d3d12.dll");
            bool hasD3D11 = HasModule(modules, "d3d11.dll");
            bool hasD3D10 = HasModule(modules, "d3d10.dll")
                            || HasModule(modules, "d3d10_1.dll")
                            || HasModule(modules, "d3d10core.dll");
            bool hasD3D9 = HasModule(modules, "d3d9.dll");
            bool hasVulkan = HasModule(modules, "vulkan-1.dll");
            bool hasOpenGl = HasModule(modules, "opengl32.dll");

            // Some applications load both runtimes (browsers, tools). Do not guess
            // in that case; report the ambiguity instead.
            if (hasD3D12 && hasD3D11) return "DirectX 11/12";
            if (hasD3D12) return "DirectX 12";
            if (hasD3D11) return "DirectX 11";
            if (hasD3D10) return "DirectX 10";
            if (hasD3D9) return "Direct3D 9";
            if (hasVulkan) return "Vulkan";
            if (hasOpenGl) return "OpenGL";
            return null;
        }

        private static string? DetectUpscaler(List<string> modules)
        {
            int technologies = 0;
            string? detected = null;

            if (HasModule(modules, "nvngx_dlss.dll"))
            {
                technologies++;
                detected = "NVIDIA DLSS";
            }

            if (HasModule(modules, "amd_fidelityfx_upscaler_dx12.dll")
                || HasModule(modules, "amd_fidelityfx_fsr3_dx12.dll")
                || HasModule(modules, "ffx_fsr2_dx12.dll")
                || HasModule(modules, "ffx_fsr3_dx12.dll"))
            {
                technologies++;
                detected = "AMD FSR";
            }

            if (HasModule(modules, "libxess.dll")
                || HasModule(modules, "libxess_dx11.dll")
                || HasModule(modules, "libxess_dx12.dll"))
            {
                technologies++;
                detected = "Intel XeSS";
            }

            return technologies > 1 ? "Multiple upscalers" : detected;
        }

        private static string? DetectFrameGeneration(List<string> modules)
        {
            int technologies = 0;
            string? detected = null;

            if (HasModule(modules, "nvngx_dlssg.dll") || HasModule(modules, "sl.dlss_g.dll"))
            {
                technologies++;
                detected = "NVIDIA DLSS";
            }

            if (HasModule(modules, "amd_fidelityfx_framegeneration_dx12.dll")
                || HasModule(modules, "ffx_framegeneration_dx12.dll"))
            {
                technologies++;
                detected = "AMD FSR FG";
            }

            if (HasModule(modules, "libxess_fg.dll") || HasModule(modules, "xess_fg.dll"))
            {
                technologies++;
                detected = "Intel XeFG";
            }

            return technologies > 1 ? "Multiple FG runtimes" : detected;
        }

        private static bool HasModule(List<string> modules, string name)
            => modules.Any(m => string.Equals(m, name, StringComparison.OrdinalIgnoreCase));

        private static ModuleSnapshot? GetModuleSnapshot(uint processId)
        {
            if (processId == 0)
                return null;

            IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, processId);
            if (snapshot == IntPtr.Zero || snapshot == InvalidHandleValue)
            {
                Console.WriteLine($"GraphicsApiDetector: module snapshot for PID {processId} unavailable (error {Marshal.GetLastWin32Error()})");
                return null;
            }

            try
            {
                var modules = new List<string>();
                string? executablePath = null;
                var entry = new MODULEENTRY32W
                {
                    dwSize = (uint)Marshal.SizeOf<MODULEENTRY32W>()
                };

                if (Module32FirstW(snapshot, ref entry))
                {
                    do
                    {
                        modules.Add(entry.szModule);
                        if (string.IsNullOrEmpty(executablePath) && !string.IsNullOrWhiteSpace(entry.szExePath))
                            executablePath = entry.szExePath;
                    }
                    while (Module32NextW(snapshot, ref entry));
                }

                return new ModuleSnapshot(modules, executablePath);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"GraphicsApiDetector: module scan for PID {processId} failed: {ex.Message}");
                return null;
            }
            finally
            {
                CloseHandle(snapshot);
            }
        }

        private readonly record struct ModuleSnapshot(List<string> Modules, string? ExecutablePath);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Module32FirstW(IntPtr hSnapshot, ref MODULEENTRY32W lpme);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Module32NextW(IntPtr hSnapshot, ref MODULEENTRY32W lpme);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MODULEENTRY32W
        {
            public uint dwSize;
            public uint th32ModuleID;
            public uint th32ProcessID;
            public uint GlblcntUsage;
            public uint ProccntUsage;
            public IntPtr modBaseAddr;
            public uint modBaseSize;
            public IntPtr hModule;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = MAX_MODULE_NAME32 + 1)]
            public string szModule;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = MAX_PATH)]
            public string szExePath;
        }
    }
}
