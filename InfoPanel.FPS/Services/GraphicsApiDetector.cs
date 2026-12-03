using System.Diagnostics;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Infers the rendering API version from the modules loaded by the game process.
    /// PresentMon's ETW runtime only distinguishes DXGI from D3D9, so D3D11/D3D12,
    /// Vulkan and OpenGL are detected separately.
    /// </summary>
    public static class GraphicsApiDetector
    {
        /// <summary>
        /// Returns a friendly API name such as "DirectX 12" or null when the modules
        /// cannot be inspected (for example, a protected anti-cheat process).
        /// </summary>
        public static string? Detect(uint processId)
        {
            if (processId == 0)
                return null;

            try
            {
                using var process = Process.GetProcessById((int)processId);

                bool hasD3D12 = false;
                bool hasD3D11 = false;
                bool hasD3D10 = false;
                bool hasD3D9 = false;
                bool hasVulkan = false;
                bool hasOpenGl = false;

                foreach (ProcessModule module in process.Modules)
                {
                    string name = Path.GetFileName(module.ModuleName);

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

            return null;
        }
    }
}
