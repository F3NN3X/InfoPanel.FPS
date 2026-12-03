using System.Runtime.InteropServices;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Infers the rendering API version from the modules loaded by the game process.
    /// PresentMon's ETW runtime only distinguishes DXGI from D3D9, so D3D11/D3D12,
    /// Vulkan and OpenGL are detected separately.
    ///
    /// Uses a Toolhelp module snapshot instead of reading process memory, which keeps
    /// the plugin's anti-cheat profile closer to a normal overlay.
    /// </summary>
    public static class GraphicsApiDetector
    {
        private const uint TH32CS_SNAPMODULE = 0x00000008;
        private const uint TH32CS_SNAPMODULE32 = 0x00000010;
        private const int MAX_MODULE_NAME32 = 255;
        private const int MAX_PATH = 260;
        private static readonly IntPtr InvalidHandleValue = new(-1);

        /// <summary>
        /// Returns a friendly API name such as "DirectX 12" or null when the modules
        /// cannot be inspected (for example, a protected anti-cheat process).
        /// </summary>
        public static string? Detect(uint processId)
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
                bool hasD3D12 = false;
                bool hasD3D11 = false;
                bool hasD3D10 = false;
                bool hasD3D9 = false;
                bool hasVulkan = false;
                bool hasOpenGl = false;

                var entry = new MODULEENTRY32W
                {
                    dwSize = (uint)Marshal.SizeOf<MODULEENTRY32W>()
                };

                if (Module32FirstW(snapshot, ref entry))
                {
                    do
                    {
                        string name = entry.szModule;

                        if (name.Equals("d3d12.dll", StringComparison.OrdinalIgnoreCase))
                            hasD3D12 = true;
                        else if (name.Equals("d3d11.dll", StringComparison.OrdinalIgnoreCase))
                            hasD3D11 = true;
                        else if (name.Equals("d3d10.dll", StringComparison.OrdinalIgnoreCase)
                                 || name.Equals("d3d10_1.dll", StringComparison.OrdinalIgnoreCase)
                                 || name.Equals("d3d10core.dll", StringComparison.OrdinalIgnoreCase))
                            hasD3D10 = true;
                        else if (name.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase))
                            hasD3D9 = true;
                        else if (name.Equals("vulkan-1.dll", StringComparison.OrdinalIgnoreCase))
                            hasVulkan = true;
                        else if (name.Equals("opengl32.dll", StringComparison.OrdinalIgnoreCase))
                            hasOpenGl = true;
                    }
                    while (Module32NextW(snapshot, ref entry));
                }

                // Some applications load both runtimes (browsers, tools). Do not guess
                // in that case; report the ambiguity instead.
                if (hasD3D12 && hasD3D11) return "DirectX 11/12";
                if (hasD3D12) return "DirectX 12";
                if (hasD3D11) return "DirectX 11";
                if (hasD3D10) return "DirectX 10";
                if (hasD3D9) return "Direct3D 9";
                if (hasVulkan) return "Vulkan";
                if (hasOpenGl) return "OpenGL";
            }
            catch (Exception ex)
            {
                Console.WriteLine($"GraphicsApiDetector: module scan for PID {processId} failed: {ex.Message}");
            }
            finally
            {
                CloseHandle(snapshot);
            }

            return null;
        }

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
