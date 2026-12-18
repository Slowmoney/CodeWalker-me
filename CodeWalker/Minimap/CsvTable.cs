using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CodeWalker.Minimap
{
    /// <summary>CSV text that Excel opens as it should: the list separator of the culture, quoting, a BOM, and no number turned into text.</summary>
    public static class CsvTable
    {
        /// <summary>The list separator of the culture (what Excel splits on); ';' when the culture has none usable.</summary>
        public static char Separator(CultureInfo ci)
        {
            var sep = ci.TextInfo.ListSeparator;
            return (string.IsNullOrEmpty(sep) || (sep.Length != 1)) ? ';' : sep[0];
        }

        /// <summary>A text cell. One that starts like a formula gets an apostrophe so that it stays text; numbers go through <see cref="Number"/> instead.</summary>
        public static string Text(string s, char sep)
        {
            s = s ?? "";
            if ((s.Length > 0) && ("=+-@\t\r".IndexOf(s[0]) >= 0)) s = "'" + s;
            return Quote(s, sep);
        }

        /// <summary>A number or other cell that is already safe: only quoted when it has to be.</summary>
        public static string Raw(string s, char sep) { return Quote(s ?? "", sep); }

        private static string Quote(string s, char sep)
        {
            return (s.IndexOfAny(new[] { sep, '"', '\r', '\n' }) >= 0) ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }

        public static string Number(float v, CultureInfo ci) { return v.ToString("0.###", ci); }

        public static string Line(char sep, IEnumerable<string> cells) { return string.Join(sep.ToString(), cells) + "\r\n"; }

        /// <summary>Writes the text as UTF-8 with a BOM. False with the reason (a file held open by Excel, a missing folder, no rights) instead of an exception.</summary>
        public static bool TryWrite(string path, string content, out string error)
        {
            error = null;
            try
            {
                File.WriteAllText(path, content, new UTF8Encoding(true));
                return true;
            }
            catch (Exception ex)
            {
                error = "Couldn't write " + path + ": " + ex.Message + ((ex is IOException) ? " (is the file open in another program, Excel for instance?)" : "");
                return false;
            }
        }
    }

    /// <summary>The "what is needed" list of the map emulator as CSV.</summary>
    public static class MapFindingsCsv
    {
        public static string Build(IEnumerable<MapFinding> findings, CultureInfo ci)
        {
            char sep = CsvTable.Separator(ci);
            var sb = new StringBuilder();
            sb.Append(CsvTable.Line(sep, new[] { "Level", "Check", "Assumption", "Resource", "Text" }));
            foreach (var f in (findings ?? new MapFinding[0]).OrderBy(x => x.Level).ThenBy(x => x.Id))
                sb.Append(CsvTable.Line(sep, new[]
                {
                    CsvTable.Raw(f.Level.ToString(), sep), CsvTable.Text(f.Id, sep), f.Assumption ? "yes" : "",
                    CsvTable.Text(f.Resource?.Name, sep), CsvTable.Text(f.Text, sep),
                }));
            return sb.ToString();
        }
    }
}
