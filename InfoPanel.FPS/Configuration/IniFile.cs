namespace InfoPanel.FPS.Configuration
{
    /// <summary>
    /// Minimal INI reader. Keys are case-insensitive; comments start with # or ;
    /// and section headers are accepted but ignored.
    /// </summary>
    internal static class IniFile
    {
        public static Dictionary<string, string> Read(string? path)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return values;

            try
            {
                foreach (string rawLine in File.ReadAllLines(path))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';' || line[0] == '[')
                        continue;

                    int separator = line.IndexOf('=');
                    if (separator <= 0)
                        continue;

                    string key = line[..separator].Trim();
                    string value = line[(separator + 1)..].Trim();
                    if (key.Length > 0)
                        values[key] = value;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"IniFile: failed to read {path}: {ex.Message}");
            }

            return values;
        }
    }
}
