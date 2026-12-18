using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeWalker;
using CodeWalker.GameFiles;
using CodeWalker.Minimap;

// The set of map resources: what the project lists wins over the game, an archive replaces its whole role, nothing breaks on bad input.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    const string Res = @"C:\Users\Yaroslav\Desktop\work\apps\modules\streams\map\stalker-new\stalker-minimap";

    static int Main()
    {
        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var root = Path.Combine(Path.GetTempPath(), "minimap-t03-" + Guid.NewGuid().ToString("N"));
        try
        {
            var a = Path.Combine(root, "a"); var b = Path.Combine(root, "b"); var nested = Path.Combine(a, "nested");
            Directory.CreateDirectory(nested); Directory.CreateDirectory(b);
            File.WriteAllBytes(Path.Combine(a, "minimap_2_0.ytd"), new byte[] { 1, 2, 3 });   // not a valid ytd: Build must not read it
            File.WriteAllText(Path.Combine(a, "readme.txt"), "x");
            File.WriteAllBytes(Path.Combine(nested, "minimap.ymt"), new byte[] { 9 });
            File.WriteAllBytes(Path.Combine(b, "MINIMAP_2_0.YTD"), new byte[] { 4, 5 });

            // (a) a folder is walked, other files are set aside
            var s1 = MapResourceResolver.Build(new[] { a }, null);
            Check("folder: ytd found", s1.All.Any(r => r.Kind == MapResourceKind.RadarTile && r.A == 2 && r.B == 0 && r.Source == MapSource.Project));
            Check("folder: ymt found in a sub folder", s1.All.Any(r => r.Kind == MapResourceKind.Tunables));
            Check("folder: readme set aside", s1.Ignored.Any(i => i.EndsWith("readme.txt")) && !s1.All.Any(r => r.Name == "readme.txt"));
            Check("Build did not read the bytes", s1.All.All(r => r.Read != null));

            // (b) the same name twice: the last one wins, one entry
            var s2 = MapResourceResolver.Build(new[] { Path.Combine(a, "minimap_2_0.ytd"), Path.Combine(b, "MINIMAP_2_0.YTD") }, null);
            var tiles = s2.All.Where(r => r.Kind == MapResourceKind.RadarTile).ToList();
            Check("duplicate: one entry", tiles.Count == 1, "count " + tiles.Count);
            Check("duplicate: the last wins", tiles.Count == 1 && tiles[0].Path.StartsWith(b, StringComparison.OrdinalIgnoreCase));
            Check("duplicate: reads the winner", tiles.Count == 1 && tiles[0].Read().Length == 2);

            // (c) a path that has gone
            var s3 = MapResourceResolver.Build(new[] { Path.Combine(root, "gone"), Path.Combine(a, "minimap_2_0.ytd") }, null);
            Check("missing path: the rest is built", s3.All.Count == 1);
            Check("missing path: reported", s3.Ignored.Any(i => i.Contains("gone")));

            // (d) an archive named minimap.rpf replaces the whole vector role, even when it is empty
            var emptyRpf = Path.Combine(Res, "data", "minimap.rpf");
            Check("fixture exists", File.Exists(emptyRpf));
            var s4 = MapResourceResolver.Build(new[] { emptyRpf }, null);
            Check("empty minimap.rpf: vector role is the project's", s4.ProjectVectorArchive);
            Check("empty minimap.rpf: no vector tile, no game fallback", s4.Resolve(MapResourceKind.VectorTile, 3, 5).Source == MapSource.Missing);
            Check("empty minimap.rpf: raster role untouched", !s4.ProjectBitmapArchive);

            // scaleform_web.rpf (13 raster tiles) takes the bitmap role
            var web = Path.Combine(Res, "data", "scaleform_web.rpf");
            var s5 = MapResourceResolver.Build(new[] { web }, null);
            Check("scaleform_web.rpf: bitmap role", s5.ProjectBitmapArchive && !s5.ProjectVectorArchive);
            var t5 = s5.Resolve(MapResourceKind.RadarTile, 2, 0);
            Check("scaleform_web.rpf: its tile is found inside", t5.Source == MapSource.Project && t5.EntryPath != null && t5.Read().Length > 100, t5.Source + " " + t5.EntryPath);

            // (f) a broken archive doesn't stop the build
            var junk = Path.Combine(a, "junk.rpf"); File.WriteAllBytes(junk, new byte[64]);
            var s6 = MapResourceResolver.Build(new[] { junk, Path.Combine(a, "minimap_2_0.ytd") }, null);
            Check("broken rpf: the rest is built", s6.All.Any(r => r.Kind == MapResourceKind.RadarTile));
            Check("broken rpf: noted", s6.All.Concat(new MapResource[0]).Any(r => r.Kind == MapResourceKind.Archive && !string.IsNullOrEmpty(r.Note)) || s6.Ignored.Any(i => i.Contains("junk")));

            // (e) the game as the fallback
            var game = GameFileCacheFactory.Create();
            game.SetGTAFolder("D:\\Games\\GTAV", false);
            game.Init(s => { }, s => { });
            int gx = -1, gy = -1;
            for (int x = 0; x < 8 && gx < 0; x++) for (int y = 0; y < 9 && gx < 0; y++) if (game.GetYddEntry(JenkHash.GenHash("minimap_" + x + "_" + y)) != null) { gx = x; gy = y; }
            Check("the game has a vector tile", gx >= 0);
            var s7 = MapResourceResolver.Build(new string[0], game);
            var v = s7.Resolve(MapResourceKind.VectorTile, gx, gy);
            Check("no project file: the game's tile", v.Source == MapSource.Game && v.Read().Length > 100, v.Source + "");
            Check("game radar tile", s7.Resolve(MapResourceKind.RadarTile, 2, 0).Source == MapSource.Game);
            Check("nothing anywhere is Missing", s7.Resolve(MapResourceKind.RadarTile, 99, 99).Source == MapSource.Missing);
            var s8 = MapResourceResolver.Build(new[] { emptyRpf }, game);
            Check("with the game too, the empty archive still hides the game vector", s8.Resolve(MapResourceKind.VectorTile, gx, gy).Source == MapSource.Missing);
            game.Clear();
        }
        finally { try { Directory.Delete(root, true); } catch { } }
        return fails == 0 ? 0 : 1;
    }
}
