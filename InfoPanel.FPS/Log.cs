using InfoPanel.Plugins;

namespace InfoPanel.FPS
{
    /// <summary>
    /// One place the plugin writes its diagnostics to. In InfoPanel 2.0 the plugin runs in a
    /// host process whose stdout is discarded, so <see cref="Console"/> output never reaches
    /// anyone: lines go to the package log instead (logs/plugins/{package}-{date}.log in the
    /// engine's data folder) at the engine's log level. Outside InfoPanel (the plugin
    /// simulator, tests) the lines go nowhere and cost almost nothing.
    /// </summary>
    internal static class Log
    {
        public static void Debug(string message) => PluginLog.Debug(message);

        public static void Info(string message) => PluginLog.Info(message);

        public static void Warning(string message) => PluginLog.Warning(message);

        public static void Error(string message, Exception? exception = null) => PluginLog.Error(message, exception);
    }
}
