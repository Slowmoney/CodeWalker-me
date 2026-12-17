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
        /// <summary>Why the folder could not be used; null when it was.</summary>
        public string Error;
        /// <summary>What was skipped: lines that are not key = value, files that are listed but missing.</summary>
        public List<string> Warnings = new List<string>();

        /// <summary>One status-bar line for a resource (null = vanilla weather).</summary>
        public static string StatusText(WeatherResource r)
        {
            if (r == null) return "Weather: vanilla";
            if (r.Error != null) return "Weather folder: " + r.Error;
            var s = "Weather: " + r.TimecycleOverrides.Count + " weather files and " + r.TimecycleModFiles.Count + " modifier files from " + r.Folder;
            if (r.Warnings.Count > 0) s += " (skipped: " + string.Join("; ", r.Warnings) + ")";
            return s;
        }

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
                int lineNo = 0;
                foreach (var rawline in File.ReadAllLines(toml))
                {
                    lineNo++;
                    var line = StripComment(rawline).Trim();
                    if (line.Length == 0) continue;
                    if (line.StartsWith("["))
                    {
                        section = line.Trim('[', ']', ' ').ToLowerInvariant();
                        continue;
                    }
                    string key, value;
                    if (!ParsePair(line, out key, out value))
                    {
                        res.Warnings.Add("stream.toml line " + lineNo + " not understood: " + line);
                        continue;
                    }
                    if (section == "overrides")
                    {
                        if (!key.StartsWith(TimecyclePrefix, StringComparison.OrdinalIgnoreCase)) continue;
                        var name = Path.GetFileName(key).ToUpperInvariant();
                        var path = ToAbsolute(folder, value);
                        if (!File.Exists(path)) { res.Warnings.Add("missing file " + value); continue; }
                        res.TimecycleOverrides[name] = path;
                    }
                    else if (section == "meta")
                    {
                        if (string.Equals(value, "TIMECYCLEMOD_FILE", StringComparison.OrdinalIgnoreCase))
                        {
                            var path = ToAbsolute(folder, key);
                            if (!File.Exists(path)) { res.Warnings.Add("missing file " + key); continue; }
                            res.TimecycleModFiles.Add(path);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                res.Warnings.Clear();
                res.TimecycleOverrides.Clear();
                res.TimecycleModFiles.Clear();
                res.Error = ex.Message;
            }
            if ((res.Error == null) && (res.TimecycleOverrides.Count == 0) && (res.TimecycleModFiles.Count == 0))
            {
                res.Error = "no weather or modifier files in stream.toml" + ((res.Warnings.Count > 0) ? " (" + string.Join("; ", res.Warnings) + ")" : "");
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
