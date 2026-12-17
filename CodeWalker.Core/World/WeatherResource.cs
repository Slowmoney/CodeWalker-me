using System;
using System.Collections.Generic;
using System.IO;

namespace CodeWalker.World
{
    /// <summary>
    /// A game resource folder with its own weather (alt:V style stream.toml): the timecycle files it overrides
    /// (w_*.xml) and the timecycle modifier files it adds. Lets the viewer show a ported map with the weather
    /// it will have in the game.
    /// </summary>
    public class WeatherResource
    {
        public const string TimecyclePrefix = "COMMON:/DATA/TIMECYCLE/";

        public string Folder;
        /// <summary>Upper-case file name of the overridden file (e.g. "W_OVERCAST.XML") → absolute path on disk.</summary>
        public Dictionary<string, string> TimecycleOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Absolute paths of the [meta] files of type TIMECYCLEMOD_FILE.</summary>
        public List<string> TimecycleModFiles = new List<string>();
        /// <summary>Why the folder could not be read; null when it was.</summary>
        public string Error;

        /// <summary>Reads folder/stream.toml. Never throws: on any problem the collections stay empty and Error says why.</summary>
        public static WeatherResource Load(string folder)
        {
            var res = new WeatherResource { Folder = folder };
            try
            {
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                {
                    res.Error = "Folder not found: " + folder;
                    return res;
                }
                var toml = Path.Combine(folder, "stream.toml");
                if (!File.Exists(toml))
                {
                    res.Error = "No stream.toml in " + folder;
                    return res;
                }
                string section = "";
                foreach (var rawline in File.ReadAllLines(toml))
                {
                    var line = StripComment(rawline).Trim();
                    if (line.Length == 0) continue;
                    if (line.StartsWith("["))
                    {
                        section = line.Trim('[', ']', ' ').ToLowerInvariant();
                        continue;
                    }
                    string key, value;
                    if (!ParsePair(line, out key, out value)) continue;
                    if (section == "overrides")
                    {
                        if (!key.StartsWith(TimecyclePrefix, StringComparison.OrdinalIgnoreCase)) continue;
                        var name = Path.GetFileName(key).ToUpperInvariant();
                        res.TimecycleOverrides[name] = ToAbsolute(folder, value);
                    }
                    else if (section == "meta")
                    {
                        if (string.Equals(value, "TIMECYCLEMOD_FILE", StringComparison.OrdinalIgnoreCase))
                        {
                            res.TimecycleModFiles.Add(ToAbsolute(folder, key));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                res.TimecycleOverrides.Clear();
                res.TimecycleModFiles.Clear();
                res.Error = ex.Message;
            }
            return res;
        }

        private static string ToAbsolute(string folder, string rel)
        {
            return Path.GetFullPath(Path.Combine(folder, rel.Replace('/', Path.DirectorySeparatorChar)));
        }

        /// <summary>Removes a # comment that is outside quotes.</summary>
        private static string StripComment(string line)
        {
            char quote = '\0';
            for (int i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (quote != '\0')
                {
                    if (c == quote) quote = '\0';
                }
                else if ((c == '\'') || (c == '"')) quote = c;
                else if (c == '#') return line.Substring(0, i);
            }
            return line;
        }

        /// <summary>'key' = 'value' (single or double quotes, bare keys too). False for anything else.</summary>
        private static bool ParsePair(string line, out string key, out string value)
        {
            key = value = null;
            int eq = -1;
            char quote = '\0';
            for (int i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; }
                else if ((c == '\'') || (c == '"')) quote = c;
                else if (c == '=') { eq = i; break; }
            }
            if (eq <= 0) return false;
            key = Unquote(line.Substring(0, eq).Trim());
            value = Unquote(line.Substring(eq + 1).Trim());
            return (key != null) && (value != null) && (key.Length > 0) && (value.Length > 0);
        }

        private static string Unquote(string s)
        {
            if (s.Length >= 2 && ((s[0] == '\'' && s[s.Length - 1] == '\'') || (s[0] == '"' && s[s.Length - 1] == '"')))
            {
                return s.Substring(1, s.Length - 2);
            }
            if ((s.Length > 0) && ((s[0] == '\'') || (s[0] == '"'))) return null; //unterminated quote
            return s;
        }
    }
}
