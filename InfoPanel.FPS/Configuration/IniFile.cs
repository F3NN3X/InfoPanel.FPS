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
                Log.Warning($"IniFile: failed to read {path}: {ex.Message}");
            }

            return values;
        }

        /// <summary>
        /// Sets one key in place, keeping the file's comments and layout. A key that isn't
        /// there is appended at the end.
        /// </summary>
        public static bool WriteValue(string? path, string key, string value)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            try
            {
                var lines = File.Exists(path)
                    ? new List<string>(File.ReadAllLines(path))
                    : new List<string>();

                bool replaced = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';' || line[0] == '[')
                        continue;

                    int separator = line.IndexOf('=');
                    if (separator <= 0)
                        continue;

                    if (!string.Equals(line[..separator].Trim(), key, StringComparison.OrdinalIgnoreCase))
                        continue;

                    lines[i] = $"{key}={value}";
                    replaced = true;
                    break;
                }

                if (!replaced)
                    lines.Add($"{key}={value}");

                File.WriteAllLines(path, lines);
                return true;
            }
            catch (Exception ex)
            {
                Log.Warning($"IniFile: failed to write {key} to {path}: {ex.Message}");
                return false;
            }
        }
    }
}
