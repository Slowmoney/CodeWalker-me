using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodeWalker;
using CodeWalker.GameFiles;
using CodeWalker.Studio;
using CodeWalker.World;

// Vehicles that sit in the project (a pack opened in Project form) show up in the Studio list and open like game vehicles.
// The project's .yft files are registered in the game cache (GameFileCache.AddProjectFile), exactly as ProjectForm does.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static bool WaitFor(Func<bool> cond, int ms) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { if (cond()) return true; Thread.Sleep(30); } return cond(); }

    // a project copy of a game model under another name, loaded the way the project loads files
    static YftFile ProjectYft(GameFileCache gfc, string gameModel, string fileName)
    {
        var entry = gfc.GetYftEntry(JenkHash.GenHash(gameModel));
        var data = entry.File.ExtractFile(entry);
        var yft = RpfFile.GetFile<YftFile>(entry, data);     // a loaded copy of the game's model
        var stem = System.IO.Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
        var e = new RpfResourceFileEntry();
        e.Name = fileName; e.NameLower = fileName.ToLowerInvariant();
        e.ShortNameHash = JenkHash.GenHash(stem);
        JenkIndex.Ensure(stem);
        yft.RpfFileEntry = e; yft.Name = fileName; yft.FilePath = "C:\\pack\\stream\\" + fileName;
        return yft;
    }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var gfc = GameFileCacheFactory.Create();
        gfc.SetGTAFolder("D:\\Games\\GTAV", false);
        gfc.Init(s => { }, s => { });
        bool pump = true;
        var pumper = new Thread(() => { while (pump) { gfc.ContentThreadProc(); Thread.Sleep(1); } }); pumper.IsBackground = true; pumper.Start();
        var loop = new DataLoop("t17", 4);

        var hi = ProjectYft(gfc, "adder_hi", "myproj_hi.yft");
        var lo = ProjectYft(gfc, "adder", "myproj.yft");
        var other = new YftFile { Name = "other.yft", FilePath = "C:\\pack\\stream\\other.yft" };   // not loaded yet (streamed on demand)
        gfc.AddProjectFile(hi); gfc.AddProjectFile(lo);

        // names: model names of the project's .yft files, one per vehicle
        var names = ProjectVehicles.Names(new[] { hi, lo, other }).ToList();
        Check("names-one-per-vehicle", names.Count == 2 && names.Contains("myproj") && names.Contains("other"), string.Join(",", names));
        Check("names-hi-only", ProjectVehicles.Names(new[] { hi }).SequenceEqual(new[] { "myproj" }));
        Check("names-empty", !ProjectVehicles.Names(null).Any() && !ProjectVehicles.Names(new YftFile[0]).Any());

        // catalog: game list + project list, refreshed on demand
        var cat = new VehicleCatalog(gfc);
        var current = new List<string> { "myproj" };
        cat.ProjectSource = () => current;
        int updated = 0; cat.Updated += () => Interlocked.Increment(ref updated);
        cat.BuildAsync(loop);
        Check("catalog-ready", WaitFor(() => cat.Ready, 30000));
        int gameCount = cat.Entries.Count(x => x.Source == "game");
        cat.RefreshProject();
        var mine = cat.Entries.FirstOrDefault(x => x.Name == "myproj");
        Check("project-entry-listed", mine != null && mine.Source == "project", mine == null ? "missing" : mine.Source);
        Check("game-entries-kept", cat.Entries.Count(x => x.Source == "game") == gameCount && gameCount > 250, gameCount.ToString());
        Check("list-stays-sorted", cat.Entries.Select(x => x.Name).SequenceEqual(cat.Entries.Select(x => x.Name).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)));
        int u = updated; cat.RefreshProject();
        Check("unchanged-refresh-is-silent", updated == u);
        current = new List<string> { "myproj", "adder" };
        u = updated; cat.RefreshProject();
        Check("changed-refresh-fires", updated == u + 1);
        Check("game-name-not-doubled", cat.Entries.Count(x => x.Name == "adder") == 1);
        current = new List<string>();
        cat.RefreshProject();
        Check("removed-from-project-leaves-list", !cat.Entries.Any(x => x.Name == "myproj") && cat.Entries.Count == gameCount);
        current = new List<string> { "myproj" };
        cat.RefreshProject();
        Check("filter-finds-project", VehicleCatalog.Filter(cat.Entries, "myproj", null).Count() == 1);

        // loading
        var v = new Vehicle();
        VehicleLoader.Init(v, "myproj", gfc, true, () => false);
        Check("loader-project-model", v.Yft != null && v.Yft.Loaded && v.Yft.Fragment?.Drawable != null && v.InitData == null, v.Yft == null ? "no yft" : "yft");
        Check("loader-names-it", v.Name == "myproj" && v.NameHash == JenkHash.GenHash("myproj"));
        Check("loader-has-parts", VehicleParts.List(v).Count(p => p.IsWheel) >= 4);
        var g = new Vehicle(); VehicleLoader.Init(g, "adder", gfc, true, () => false);
        Check("loader-game-unchanged", g.Yft != null && g.InitData != null && g.DisplayMake != "(project)");
        var none = new Vehicle(); VehicleLoader.Init(none, "nosuchcar", gfc, true, () => false);
        Check("loader-unknown-stays-unknown", none.Yft == null && none.InitData == null);

        // the window
        var f = new StudioForm(gfc, loop);
        f.ProjectVehicleSource = () => new[] { "myproj" };
        var failed = new List<string>();
        f.VehicleLoadFailed += (n, why) => { lock (failed) failed.Add(n + ": " + why); };
        f.Shown += (s, e) => Task.Run(() =>
        {
            try
            {
                Check("window-list-has-project-vehicle", WaitFor(() => f.Catalog.Ready && f.Catalog.Entries.Any(x => x.Name == "myproj"), 30000));
                f.SelectVehicle("myproj");
                Check("window-opens-it", WaitFor(() => f.CurrentVehicle != null && f.CurrentVehicle.Name == "myproj", 30000));
                Check("window-no-error", failed.Count == 0, string.Join(";", failed));
                Check("window-state", f.State.VehicleName == "myproj");
            }
            catch (Exception ex) { Check("exception", false, ex.ToString()); }
            finally { f.BeginInvoke((Action)(() => f.Close())); }
        });
        Application.Run(f);
        pump = false; loop.Dispose(); gfc.Clear();
        return fails;
    }
}
