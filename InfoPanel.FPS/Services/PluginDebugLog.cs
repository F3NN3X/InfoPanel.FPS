namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Optional file log next to the plugin DLL. Used to diagnose capture issues
    /// (window detection, native tracking start, and ETW frame delivery).
    /// </summary>
    internal static class PluginDebugLog
    {
        private static readonly object Gate = new();
        private static readonly string LogPath = BuildPath();
        private static readonly long MaxBytes = 2 * 1024 * 1024;

        public static bool Enabled { get; set; } = true;

        public static string Path => LogPath;

        public static void Write(string message)
        {
            if (!Enabled)
                return;

            try
            {
                lock (Gate)
                {
                    var info = new FileInfo(LogPath);
                    if (info.Exists && info.Length > MaxBytes)
                        File.WriteAllText(LogPath, string.Empty);

                    File.AppendAllText(
                        LogPath,
                        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
                }
            }
            catch
            {
                // Never let diagnostics affect capture.
            }
        }

        private static string BuildPath()
        {
            try
            {
                string? location = typeof(PluginDebugLog).Assembly.Location;
                if (!string.IsNullOrEmpty(location))
                    return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(location)!, "InfoPanel.FPS-debug.log");
            }
            catch
            {
                // Fall through.
            }

            return System.IO.Path.Combine(AppContext.BaseDirectory, "InfoPanel.FPS-debug.log");
        }
    }
}
