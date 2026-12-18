using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeWalker.GameFiles;
using CodeWalker.Minimap;

// An int<hash>.gfx inside an archive inside the project's dlc.rpf (stk_agr_mm.rpf in dlc.rpf\x64\data\cdimages): found and readable.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    const string Dlc = @"C:\Users\Yaroslav\Desktop\work\apps\modules\streams\map\stalker-new\stalker-world\stk_agr\dlc.rpf";
    const uint Hash = 909492773;

    static int Main()
    {
        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var set = MapResourceResolver.Build(new[] { Dlc }, null);
        Console.WriteLine("scan " + sw.ElapsedMilliseconds + " ms, items " + set.All.Count);
        var mv = set.ResolveInterior(Hash);
        Check("the movie inside the nested archive is found", mv.Source == MapSource.Project, mv.Source + " " + string.Join("|", set.Ignored.Take(3)));
        if (mv.Source == MapSource.Project)
        {
            Check("it names the archive that holds it", (mv.EntryPath != null) && mv.EntryPath.ToLowerInvariant().Contains("stk_agr_mm.rpf"), mv.EntryPath);
            var info = MapInteriors.Read(mv);
            Check("and it reads: label, clip, the game call", (info.Error == null) && info.Labels.Contains("INT" + Hash) && info.HasInteriorClip && info.GameCalls.Any(c => c.StartsWith("INTERIOR_IS_LOADED(3,")), info.Error + " labels=" + string.Join(",", info.Labels));
        }
        // a folder holding the archive gives the same
        var set2 = MapResourceResolver.Build(new[] { Path.GetDirectoryName(Dlc) }, null);
        Check("listing the folder finds it too", set2.ResolveInterior(Hash).Source == MapSource.Project);
        Check("the archives themselves are listed (dlc.rpf)", set.All.Any(r => r.Kind == MapResourceKind.Archive && r.Name == "dlc.rpf"));
        // the whole world folder: every MLO movie is found, and archives with the same name are all listed
        var world = MapResourceResolver.Build(new[] { @"C:\Users\Yaroslav\Desktop\work\apps\modules\streams\map\stalker-new\stalker-world" }, null);
        int movies = world.All.Count(r => r.Kind == MapResourceKind.InteriorMovie), arcs = world.All.Count(r => r.Kind == MapResourceKind.Archive);
        Check("the world folder holds interior movies", movies >= 70, "movies " + movies);
        Check("every dlc.rpf is listed, not one of them", arcs > 1, "archives " + arcs);
        return fails == 0 ? 0 : 1;
    }
}
