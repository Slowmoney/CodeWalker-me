using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using CodeWalker;
using CodeWalker.Studio;

static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static void Pump(Func<bool> until, int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms && !until()) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
        Application.DoEvents();
    }
    static VehicleEntry E(int i, string cls) { return new VehicleEntry { Name = "veh" + i.ToString("0000"), Make = "Make" + (i % 7), DisplayName = "Car " + i, VehicleClass = cls, Source = "game" }; }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        var loop = new DataLoop("t08", 2);
        var cat = new VehicleCatalog(null);
        var picked = new List<string>();
        var panel = new BrowserPanel(cat, loop, n => picked.Add(n));
        panel.Show();
        Pump(() => false, 200);

        Check("loading-text-when-empty", panel.StatusMessage.Contains("Загрузка") && panel.VisibleCount == 0, panel.StatusMessage);

        var all = Enumerable.Range(0, 5000).Select(i => E(i, i % 2 == 0 ? "VC_SPORT" : "VC_SUV")).ToList();
        cat.Publish(all);
        Pump(() => panel.VisibleCount == 5000, 3000);
        Check("shows-rows-after-publish", panel.VisibleCount == 5000 && panel.StatusMessage == "", panel.VisibleCount + " / '" + panel.StatusMessage + "'");

        panel.SearchText = "veh12";
        Pump(() => panel.VisibleCount == 100, 2000);
        Check("search-filters", panel.VisibleCount == 100, panel.VisibleCount.ToString());
        Check("filter-work-under-100ms", panel.LastFilterMs < 100, panel.LastFilterMs.ToString("0.0") + " ms");

        panel.SearchText = "";
        panel.ClassFilter = "VC_SUV";
        Pump(() => panel.VisibleCount == 2500, 2000);
        Check("class-filter", panel.VisibleCount == 2500, panel.VisibleCount.ToString());
        panel.ClassFilter = null;
        Pump(() => panel.VisibleCount == 5000, 2000);

        panel.SelectIndex(3);
        Check("select-raises-once", picked.Count == 1 && picked[0] == "veh0003", string.Join(",", picked));
        panel.SelectIndex(3);
        Check("same-row-silent", picked.Count == 1);
        panel.SelectIndex(4);
        Check("next-row-raises", picked.Count == 2 && picked[1] == "veh0004" && panel.SelectedName == "veh0004");

        panel.SearchText = "veh0007";
        Pump(() => panel.VisibleCount == 1, 2000);
        panel.SelectIndex(0);
        Check("select-after-filter-uses-visible-row", picked.Last() == "veh0007", picked.Last());

        panel.Close();
        loop.Dispose();
        return fails;
    }
}
