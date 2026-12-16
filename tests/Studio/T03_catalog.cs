using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CodeWalker;
using CodeWalker.GameFiles;
using CodeWalker.Studio;

static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static VehicleEntry E(string n, string make, string disp, string cls) { return new VehicleEntry { Name = n, Make = make, DisplayName = disp, VehicleClass = cls, Source = "game" }; }
    static int Main()
    {
        var list = new List<VehicleEntry> { E("adder", "Truffade", "Adder", "VC_SUPER"), E("sultan", "Karin", "Sultan", "VC_SPORT"), E("Sultan2", "Karin", "Sultan Classic", "VC_SPORT") };
        Check("filter-empty-all", VehicleCatalog.Filter(list, "", null).Count() == 3);
        Check("filter-name-ci", VehicleCatalog.Filter(list, "ADD", null).Select(e => e.Name).SequenceEqual(new[] { "adder" }));
        Check("filter-make", VehicleCatalog.Filter(list, "karin", null).Count() == 2);
        Check("filter-display", VehicleCatalog.Filter(list, "classic", null).Single().Name == "Sultan2");
        Check("filter-class", VehicleCatalog.Filter(list, "", "VC_SUPER").Count() == 1);
        Check("filter-both", VehicleCatalog.Filter(list, "sultan", "VC_SPORT").Count() == 2);

        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var c = GameFileCacheFactory.Create();
        c.SetGTAFolder("D:\\Games\\GTAV", false);
        var loop = new DataLoop("t03", 2);
        var cat = new VehicleCatalog(c);
        int updated = 0;
        cat.Updated += () => Interlocked.Increment(ref updated);
        cat.BuildAsync(loop);                    // before the cache is ready: must wait, not throw
        Check("not-ready-before-init", !cat.Ready && cat.Entries.Count == 0);
        c.Init(s => { }, s => { });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cat.Ready && sw.ElapsedMilliseconds < 5000) Thread.Sleep(20);
        Check("ready-within-5s-of-init", cat.Ready, sw.ElapsedMilliseconds + " ms");
        Check("count", cat.Entries.Count > 250, cat.Entries.Count.ToString());
        var adder = cat.Entries.FirstOrDefault(e => e.Name == "adder");
        Check("adder", adder != null && !string.IsNullOrEmpty(adder.DisplayName), adder == null ? "missing" : adder.DisplayName + " / " + adder.Make + " / " + adder.VehicleClass);
        Check("updated-fired", updated >= 1, updated.ToString());
        int n = cat.Entries.Count;
        cat.BuildAsync(loop); Thread.Sleep(300);
        Check("idempotent", cat.Entries.Count == n && cat.Entries.Select(e => e.Name).Distinct().Count() == n);
        loop.Dispose();
        c.Clear();
        return fails;
    }
}
