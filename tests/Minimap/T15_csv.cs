using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CodeWalker.Minimap;
using CodeWalker.Project;
using CodeWalker.Project.Panels;
using System.Numerics;
using CodeWalker.Mathematics;

// CSV files: numbers stay numbers (no apostrophe in front of a minus), text that looks like a formula is made safe, and a file that can't be written says why.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }

    static int Main()
    {
        var ru = new CultureInfo("ru-RU");
        var rows = new[]
        {
            new ProjectProblem { Severity = ProblemSeverity.Error, Check = "mlo.manifest", File = "a.ymap", Name = "stk_int_10", Position = new Vector3(-1092.45f, -1331.04f, 852.657f), Text = "the ymap isn't in imapDependencies_2; say \"no\"" },
            new ProjectProblem { Severity = ProblemSeverity.Warning, Check = "x", File = "=cmd", Name = "-dash", Text = "+plus; semicolon" },
        };
        var csv = ProblemsPanel.BuildCsv(rows, ru);
        var lines = csv.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
        Check("header and two rows", lines.Length == 3 && lines[0] == "Severity;Check;File;Name;X;Y;Z;Problem", string.Join(" | ", lines.Select(l => l.Length > 60 ? l.Substring(0, 60) : l)));
        Check("coordinates are plain numbers, a minus stays a minus", lines[1].Contains(";-1092,45;-1331,04;852,657;"), lines[1]);
        Check("quotes in the text are doubled and the cell is quoted", lines[1].EndsWith("\"the ymap isn't in imapDependencies_2; say \"\"no\"\"\""), lines[1]);
        Check("text starting like a formula gets an apostrophe", lines[2].Contains(";'=cmd;'-dash;") && lines[2].EndsWith("\"'+plus; semicolon\""), lines[2]);
        Check("no position: three empty cells", lines[2].Contains(";;;;"), lines[2]);

        var inv = CultureInfo.InvariantCulture;
        var findings = new[]
        {
            new MapFinding { Id = "radar.tile-size", Level = FindingLevel.Warning, Text = "minimap_2_0.ytd is 4096x4096: the reason, \"not established\"", Assumption = true, Resource = new MapResource { Name = "minimap_2_0.ytd", Path = @"C:\x\minimap_2_0.ytd" } },
            new MapFinding { Id = "game.not-ready", Level = FindingLevel.Info, Text = "two\nlines" },
        };
        var fc = MapFindingsCsv.Build(findings, inv).Split(new[] { "\r\n" }, StringSplitOptions.None);
        Check("findings: header", fc[0] == "Level,Check,Assumption,Resource,Text", fc[0]);
        Check("findings: a row with the resource, the assumption flag and a quoted text", fc[1].StartsWith("Warning,radar.tile-size,yes,minimap_2_0.ytd,\"minimap_2_0.ytd is 4096x4096") && fc[1].Contains("\"\"not established\"\""), fc[1]);
        Check("findings: a text with a line break is quoted whole", MapFindingsCsv.Build(findings, inv).Contains("\"two\nlines\""));
        Check("findings: none -> only the header", MapFindingsCsv.Build(new MapFinding[0], inv).TrimEnd().Split('\n').Length == 1);

        // writing: a file that is locked is reported with its reason, never silently
        var dir = Path.Combine(Path.GetTempPath(), "minimap-t15-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var f = Path.Combine(dir, "out.csv");
            string err;
            Check("write: ok", CsvTable.TryWrite(f, "a;b\r\n", out err) && File.ReadAllBytes(f).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }), err);
            using (var held = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Check("write: a file held open by Excel gives a reason", !CsvTable.TryWrite(f, "x", out err) && !string.IsNullOrEmpty(err), err);
            }
            Check("write: a folder that isn't there gives a reason", !CsvTable.TryWrite(Path.Combine(dir, "no", "out.csv"), "x", out err) && !string.IsNullOrEmpty(err), err);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
        return fails == 0 ? 0 : 1;
    }
}
