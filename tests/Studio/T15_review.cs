using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodeWalker;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Studio;
using CodeWalker.World;

// Findings of the whole-branch review: each block is the behaviour a person would expect, written before the fix.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static bool WaitFor(Func<bool> c, int ms) { var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { if (c()) return true; Thread.Sleep(20); } return c(); }
    static T OnUi<T>(Form f, Func<T> fn) { return (T)f.Invoke(fn); }
    static volatile bool pump = true;

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var layoutFile = Path.Combine(Path.GetTempPath(), "t15-studio-layout.xml");
        File.Delete(layoutFile);
        StudioForm.LayoutPath = layoutFile;

        var gfc = GameFileCacheFactory.Create();
        gfc.SetGTAFolder("D:\\Games\\GTAV", false);
        var pumper = new Thread(() => { while (true) { if (pump) gfc.ContentThreadProc(); Thread.Sleep(1); } }); pumper.IsBackground = true; pumper.Start();
        var loop = new DataLoop("t15", 4);

        // ---- 1. Studio opened before the cache is ready still gets its sky when the cache is ready ----
        var f = new StudioForm(gfc, loop);
        f.Shown += (s, e) => Task.Run(() =>
        {
            try
            {
                Thread.Sleep(1500);
                Check("sky-not-ready-while-cold", !f.WorldReady);
                WaitFor(() => f.Catalog.Ready, 150000);
                Check("sky-ready-after-cache", WaitFor(() => f.WorldReady, 30000), "status: " + f.StatusText);
            }
            catch (Exception ex) { Check("exception", false, ex.ToString()); }
            finally { f.BeginInvoke((Action)(() => f.Close())); }
        });
        var init = new Thread(() => gfc.Init(s => { }, s => { })); init.IsBackground = true; init.Start();
        Application.Run(f);
        f.Dispose();

        // ---- 2. a model that never finishes loading must not hold the loader for ever ----
        pump = false;
        Thread.Sleep(300);
        var sw = Stopwatch.StartNew();
        var stuck = new Vehicle();
        int polls = 0;
        stuck.Init("elegy2", gfc, true, () => { polls++; return sw.ElapsedMilliseconds > 700; });
        Check("init-gives-up-when-cancelled", polls > 0 && sw.ElapsedMilliseconds >= 700 && sw.ElapsedMilliseconds < 5000 && stuck.Yft == null, sw.ElapsedMilliseconds + " ms, polls " + polls + ", init data " + (stuck.InitData != null) + ", yft " + (stuck.Yft == null ? "null" : "set"));
        pump = true;

        // ---- 3. mods of the next car are built without touching the car on screen ----
        var rend = new Renderer(null, gfc);
        var ap = new VehicleModApplier(gfc, rend, s => { });
        var a = new Vehicle(); a.Init("adder", gfc);
        var b = new Vehicle(); b.Init("sultan", gfc);
        ap.Load(a);
        var before = ap.Current;
        var built = ap.Build(b);
        Check("build-leaves-current-alone", ReferenceEquals(ap.Current, before) && before != null && built != null && !ReferenceEquals(built, before));
        ap.Install(b, built);
        Check("install-swaps-current", ReferenceEquals(ap.Current, built));
        Check("load-null-drops-part-cache", ap.Load(null) == null && ap.PartCacheCount == 0, ap.PartCacheCount.ToString());

        // thumbnails need no external mod parts: not loading them keeps the applier's cache empty
        var apThumb = new VehicleModApplier(gfc, rend, s => { }) { LoadExternalParts = false };
        apThumb.Load(a);
        Check("no-external-parts-for-thumbnails", apThumb.PartCacheCount == 0 && apThumb.Current != null, apThumb.PartCacheCount.ToString());

        // ---- 4. window level: a failed load leaves the shown car and its panels consistent; typing; hidden-part notes; idle thumbnails ----
        var g = new StudioForm(gfc, loop);
        g.Shown += (s, e) => Task.Run(() =>
        {
            try
            {
                WaitFor(() => g.Browser.IsHandleCreated, 5000);
                g.PostUi(() => g.SelectVehicle("adder"));
                Check("adder-loaded", WaitFor(() => g.CurrentVehicle != null && g.CurrentVehicle.Name == "adder", 30000));
                OnUi(g, () => g.State.TrySet("primary", "12", out var _));
                var kitBefore = g.Mods.Current;
                string bad = Path.Combine(Path.GetTempPath(), "t15-not-a-vehicle.yft");
                File.WriteAllText(bad, "this is not a fragment");
                string why = null;
                Action<string, string> failed = (n, w) => why = w;
                g.VehicleLoadFailed += failed;
                g.PostUi(() => g.OpenYft(bad));
                Check("bad-file-reported", WaitFor(() => why != null, 15000), why);
                g.VehicleLoadFailed -= failed;
                Thread.Sleep(500);
                Check("failed-load-keeps-shown-car-name", OnUi(g, () => g.State.VehicleName) == "adder" && g.CurrentVehicle.Name == "adder", OnUi(g, () => g.State.VehicleName));
                Check("failed-load-mods-still-match-car", ReferenceEquals(g.Mods.Current, kitBefore) && kitBefore != null);

                // the search box counts as typing even though it sits inside a docked panel
                OnUi(g, () => { g.Activate(); g.Browser.FocusSearch(); return 0; });
                bool fg = WaitFor(() => OnUi(g, () => g.ContainsFocus), 3000);
                if (fg) Check("typing-in-search-box-is-detected", WaitFor(() => OnUi(g, () => g.IsTypingInPanel()), 2000));
                else Console.WriteLine("SKIP typing-in-search-box-is-detected (the window did not get the keyboard focus)");

                // hidden stock parts say what the preview shows
                g.PostUi(() => g.SelectVehicle("sultan"));
                WaitFor(() => g.CurrentVehicle != null && g.CurrentVehicle.Name == "sultan", 30000);
                Thread.Sleep(800);
                var modsPanel = g.ModsPanel;
                VehicleModSlot tslot = null; VehicleModOption topt = null;
                foreach (var sl in g.Mods.Current.Slots) { var o = sl.Options.FirstOrDefault(x => !x.IsStock && x.TurnOffBones != null && x.TurnOffBones.Count > 0); if (o != null) { tslot = sl; topt = o; break; } }
                if (topt != null)
                {
                    OnUi(g, () => { modsPanel.SelectOption((int)tslot.Type, topt.Index); return 0; });
                    WaitFor(() => OnUi(g, () => modsPanel.HiddenStockLines).Count > 0, 4000);
                    var lines = OnUi(g, () => modsPanel.HiddenStockLines.ToList());
                    Check("hidden-lines-say-what-the-preview-shows", lines.Count > 0 && lines.All(l => l.Contains("в превью")), string.Join(" | ", lines));
                    var meta = OnUi(g, () => VehicleMetaText.Build(g.CurrentVehicle, g.Mods.Current, g.Mods.HiddenStockParts));
                    Check("meta-says-it-too", meta.Contains("в превью"));
                }
                else Console.WriteLine("SKIP hidden-lines (no option with turnOffBones on adder)");

                // the picture host does nothing while no picture is wanted
                g.Thumbs.Request("sultan");
                Check("thumbnail-made", WaitFor(() => g.Thumbs.TryGet("sultan") != null, 60000));
                Thread.Sleep(1000);
                int f1 = g.Thumbs.HostFramesRendered; Thread.Sleep(2000); int f2 = g.Thumbs.HostFramesRendered;
                Check("thumbnail-host-idles", f2 - f1 <= 10, (f2 - f1) + " frames in 2 s");
            }
            catch (Exception ex) { Check("exception", false, ex.ToString()); }
            finally { try { g.BeginInvoke((Action)(() => g.Close())); } catch { } }
        });
        Application.Run(g);
        g.Dispose();
        loop.Dispose();
        return fails;
    }
}
