using System;
using System.IO;
using System.Linq;
using CodeWalker.Project;

// The project keeps a list of map resources (files and folders), saved in the project file and loaded back.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static int Main()
    {
        var root = Path.Combine(Path.GetTempPath(), "minimap-t02-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var tile = Path.Combine(root, "res", "stream", "minimap_2_0.ytd");
            var dir = Path.Combine(root, "res", "data");
            Directory.CreateDirectory(Path.GetDirectoryName(tile)); Directory.CreateDirectory(dir);
            File.WriteAllBytes(tile, new byte[] { 1 });
            var projPath = Path.Combine(root, "p", "test.cwproj");
            Directory.CreateDirectory(Path.GetDirectoryName(projPath));

            var pf = new ProjectFile { Name = "t", Filepath = projPath, Filename = "test.cwproj" };
            Check("add a file", pf.AddMapResource(tile));
            Check("add a folder", pf.AddMapResource(dir));
            Check("the same file in another case is not added twice", !pf.AddMapResource(tile.ToUpperInvariant()));
            Check("two items listed", pf.MapResourceFilenames.Count == 2, "count " + pf.MapResourceFilenames.Count);
            pf.Save();

            var back = new ProjectFile();
            back.Load(projPath);
            Check("the list survives save and load", back.MapResourceFilenames.SequenceEqual(pf.MapResourceFilenames));
            var full = back.GetMapResourcePaths().Select(p => p.TrimEnd('\\').ToLowerInvariant()).ToList();
            Check("full paths come back", full.Contains(tile.ToLowerInvariant()) && full.Contains(dir.ToLowerInvariant()), string.Join(" | ", full));

            Check("remove", back.RemoveMapResource(tile) && (back.MapResourceFilenames.Count == 1));
            Check("removing what isn't there is false", !back.RemoveMapResource(tile));

            // a project saved before the list existed has no node: loads with an empty list
            var old = Path.Combine(root, "p", "old.cwproj");
            File.WriteAllText(old, "<?xml version=\"1.0\"?><CodeWalkerProject><Name>old</Name><Version value=\"1\" /></CodeWalkerProject>");
            var o = new ProjectFile(); o.Load(old);
            Check("an old project loads with an empty list", o.MapResourceFilenames.Count == 0);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
        return fails == 0 ? 0 : 1;
    }
}
