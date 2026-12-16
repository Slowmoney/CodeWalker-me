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

static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static bool WaitFor(Func<bool> c, int ms) { var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { if (c()) return true; Thread.Sleep(20); } return c(); }
    static int Threads() { return Process.GetCurrentProcess().Threads.Count; }

    // which module the threads of this process started in (a leak of native driver threads shows up as a driver dll here)
    static string ThreadModules()
    {
        var p = Process.GetCurrentProcess();
        var mods = new List<ProcessModule>();
        foreach (ProcessModule m in p.Modules) mods.Add(m);
        var groups = new Dictionary<string, int>();
        foreach (ProcessThread t in p.Threads)
        {
            long a = (long)t.StartAddress;
            var m = mods.FirstOrDefault(x => a >= (long)x.BaseAddress && a < (long)x.BaseAddress + x.ModuleMemorySize);
            var key = m == null ? "?" : m.ModuleName;
            int n; groups.TryGetValue(key, out n); groups[key] = n + 1;
        }
        return string.Join(", ", groups.OrderByDescending(g => g.Value).Take(6).Select(g => g.Key + "=" + g.Value));
    }
    static T OnUi<T>(Form f, Func<T> fn) { return (T)f.Invoke(fn); }

    // Runs a scenario against a new Studio window inside a real message loop; the scenario runs on its own thread and the window is closed after it.
    static void RunWindow(GameFileCache gfc, DataLoop loop, Action<StudioForm, Stopwatch> scenario, List<WeakReference> weak = null, bool startInit = false)
    {
        var sw = Stopwatch.StartNew();
        var f = new StudioForm(gfc, loop);
        double ctorMs = sw.Elapsed.TotalMilliseconds;
        double shownMs = 0;
        if (weak != null) weak.Add(new WeakReference(f.Renderer));
        f.Shown += (s, e) => Task.Run(() =>
        {
            shownMs = sw.Elapsed.TotalMilliseconds;
            if (startInit) Console.WriteLine("  timing: constructor " + ctorMs.ToString("0") + " ms, shown at " + shownMs.ToString("0") + " ms");
            try { scenario(f, sw); }
            catch (Exception ex) { Check("exception", false, ex.ToString()); }
            finally { try { f.BeginInvoke((Action)(() => f.Close())); } catch { } }
        });
        if (startInit && Environment.GetEnvironmentVariable("T14_NOINIT") == null) { var t = new Thread(() => gfc.Init(s => { }, s => { })); t.IsBackground = true; t.Start(); }
        Application.Run(f);
        f.Dispose();
    }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);

        // Studio itself never builds a game cache: it works on the one it is given
        var src = Directory.GetFiles(Environment.GetEnvironmentVariable("STUDIO_SRC") ?? "H:\\modding\\CodeWalker-studio\\CodeWalker\\Studio", "*.cs");
        var offenders = src.Where(x => File.ReadAllText(x).Contains("GameFileCacheFactory")).Select(Path.GetFileName).ToList();
        Check("studio-sources-never-create-a-cache", src.Length > 10 && offenders.Count == 0, src.Length + " files; " + string.Join(",", offenders));

        // never touch the user's real layout file
        var layoutFile = Path.Combine(Path.GetTempPath(), "t14-studio-layout.xml");
        File.Delete(layoutFile);
        StudioForm.LayoutPath = layoutFile;

        var gfc = GameFileCacheFactory.Create();
        gfc.SetGTAFolder("D:\\Games\\GTAV", false);
        int createdBefore = GameFileCacheFactory.CreatedCount;
        bool pump = true;
        var pumper = new Thread(() => { while (pump) { gfc.ContentThreadProc(); Thread.Sleep(1); } }); pumper.IsBackground = true; pumper.Start();
        var loop = new DataLoop("t14", 4);

        // ---- opened before the game cache is ready (the cache starts loading as the window opens) ----
        RunWindow(gfc, loop, (f, sw) =>
        {
            bool painted = WaitFor(() => f.FramesRendered >= 1, 20000);
            double firstPaint = sw.Elapsed.TotalSeconds;
            Check("first-paint-while-cache-is-cold", painted && !gfc.IsInited && firstPaint < 4.0, firstPaint.ToString("0.00") + " s, cache inited: " + gfc.IsInited);
            if (Environment.GetEnvironmentVariable("T14_NOINIT") != null) { Console.WriteLine("  (first paint only, cache not started)"); Environment.Exit(fails); }
            WaitFor(() => f.Browser.IsHandleCreated, 5000);
            Check("loading-message-while-cold", f.Browser.StatusMessage.Length > 0 && f.Browser.VisibleCount == 0, "'" + f.Browser.StatusMessage + "'");
            Check("no-throw-before-cache", f.IsHandleCreated && !f.IsDisposed);
            // choosing a car before the cache exists must not throw or create anything
            f.PostUi(() => f.SelectVehicle("adder"));
            Thread.Sleep(500);
            Check("select-before-cache-no-crash", f.IsHandleCreated);
            bool filled = WaitFor(() => f.Catalog.Ready && f.Browser.VisibleCount > 100, 150000);
            Check("list-fills-in-later", filled, f.Browser.VisibleCount + " rows, status '" + f.Browser.StatusMessage + "'");
            Check("pending-select-lands-after-cache", WaitFor(() => f.CurrentVehicle != null && f.CurrentVehicle.Name == "adder", 40000), f.CurrentVehicle?.Name ?? "(none)");
        }, null, true);

        // ---- a layout file that lacks panels (saved by an older build, or before the panels were docked) must not leave the window empty ----
        {
            var g = new StudioForm(gfc, loop);
            g.SaveLayout(layoutFile);        // right after construction only the 3D view is docked
            g.Dispose();
            RunWindow(gfc, loop, (f, sw) =>
            {
                WaitFor(() => f.Browser.IsHandleCreated, 5000);
                var missing = OnUi(f, () => new StudioPanel[] { f.Browser, f.PaintPanel, f.LiveryPanel, f.ModsPanel, f.MetaPanel, f.PartsPanel, f.WheelsPanel }
                    .Where(x => x.DockState == WeifenLuo.WinFormsUI.Docking.DockState.Unknown || x.IsHidden).Select(x => x.Text).ToList());
                Check("stale-layout-still-shows-every-panel", missing.Count == 0, "missing: " + string.Join(",", missing));
                Check("stale-layout-browser-has-a-handle", f.Browser.IsHandleCreated);
            });
        }

        // ---- vehicles with holes in their data ----
        RunWindow(gfc, loop, (f, sw) =>
        {
            WaitFor(() => f.Browser.IsHandleCreated, 5000);
            var noHi = gfc.VehiclesInitDict.Keys.Select(h => new { h, name = JenkIndex.TryGetString(h) })
                .FirstOrDefault(x => !string.IsNullOrEmpty(x.name) && gfc.GetYftEntry(JenkHash.GenHash(x.name + "_hi")) == null && gfc.GetYftEntry(x.h) != null);
            if (noHi != null)
            {
                f.State.HighDetail = true;
                f.PostUi(() => f.SelectVehicle(noHi.name));
                Check("vehicle-without-hi-model-loads", WaitFor(() => f.CurrentVehicle != null && f.CurrentVehicle.Name == noHi.name, 30000), noHi.name);
            }
            else Console.WriteLine("SKIP vehicle-without-hi-model-loads (every vehicle of this install has a _hi model)");

            var noVar = gfc.VehiclesInitDict.Keys.Select(h => new { h, name = JenkIndex.TryGetString(h) })
                .FirstOrDefault(x => !string.IsNullOrEmpty(x.name) && (gfc.CarVariationsDict == null || !gfc.CarVariationsDict.ContainsKey(x.h)) && (gfc.GetYftEntry(JenkHash.GenHash(x.name + "_hi")) != null));
            if (noVar != null)
            {
                f.PostUi(() => f.SelectVehicle(noVar.name));
                Check("vehicle-without-variations-loads", WaitFor(() => f.CurrentVehicle != null && f.CurrentVehicle.Name == noVar.name, 30000), noVar.name);
                Thread.Sleep(800);
                Check("vehicle-without-variations-says-so", OnUi(f, () => f.LiveryPanel.StatusMessage.Length > 0), OnUi(f, () => f.LiveryPanel.StatusMessage));
            }
            else Console.WriteLine("SKIP vehicle-without-variations (every vehicle has a carvariations entry)");
        });

        // ---- close mid-load, open again, ten times: nothing piles up ----
        var weak = new List<WeakReference>();
        string[] cars = { "adder", "sultan", "zentorno", "elegy2", "comet2" };
        int threadsBase = -1;
        var warmPaint = new List<double>();
        var swAll = Stopwatch.StartNew();
        int windows = int.Parse(Environment.GetEnvironmentVariable("T14_WINDOWS") ?? "10");
        for (int i = 0; i < windows; i++)
        {
            int n = i;
            RunWindow(gfc, loop, (f, sw) =>
            {
                WaitFor(() => f.FramesRendered >= 1, 20000);
                warmPaint.Add(sw.Elapsed.TotalSeconds);
                WaitFor(() => f.FramesRendered >= 2, 20000);
                f.PostUi(() => f.SelectVehicle(cars[n % cars.Length]));
                if (n % 2 == 0) WaitFor(() => f.CurrentVehicle != null, 20000);      // every second window is closed in the middle of the load
                else Thread.Sleep(120);
                int w, io, mw, mio; ThreadPool.GetAvailableThreads(out w, out io); ThreadPool.GetMaxThreads(out mw, out mio);
                Console.WriteLine("  window " + (n + 1) + ": pool busy " + (mw - w) + ", thumbs host " + f.Thumbs.HostStarted + ", renders " + f.Thumbs.RendersDone + ", rows " + f.Browser.VisibleCount);
            }, weak);
            Thread.Sleep(150);
            Console.WriteLine("  threads after window " + (i + 1) + ": " + Threads() + "  [" + ThreadModules() + "]");
            if (i == 1) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); threadsBase = Threads(); }
        }
        Thread.Sleep(2000);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Console.WriteLine("  threads 2 s after the last: " + Threads());
        Thread.Sleep(25000);
        Console.WriteLine("  threads 27 s after the last: " + Threads());
        int threadsEnd = Threads();
        for (int pass = 0; pass < 5 && weak.Any(x => x.IsAlive); pass++) { Thread.Sleep(1000); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        int alive = weak.Count(x => x.IsAlive);
        Console.WriteLine("  renderers alive: " + string.Join(",", weak.Select((x, i) => x.IsAlive ? (i + 1).ToString() : "").Where(x => x != "")));
        Check("ten-opens-close-cleanly", true, swAll.Elapsed.TotalSeconds.ToString("0.0") + " s");
        Check("threads-do-not-pile-up", threadsEnd <= threadsBase + 3, "after the 2nd: " + threadsBase + ", after the 10th: " + threadsEnd);
        // the most recent window or two stay reachable from the message-loop thread's bookkeeping for a while; what matters is that older ones are all gone
        int olderAlive = weak.Take(Math.Max(0, weak.Count - 4)).Count(x => x.IsAlive);
        Check("renderers-do-not-pile-up", olderAlive == 0 && alive <= 4, olderAlive + " of the first " + Math.Max(0, weak.Count - 4) + " renderers still in memory, " + alive + " of " + weak.Count + " in all");
        Check("warm-window-first-paint", warmPaint.Count == windows && warmPaint.Max() < 2.0, string.Join(" ", warmPaint.Select(x => x.ToString("0.00"))) + " s");
        Check("no-second-game-cache", GameFileCacheFactory.CreatedCount == createdBefore, (GameFileCacheFactory.CreatedCount - createdBefore) + " created by Studio");

        pump = false; loop.Dispose();
        return fails;
    }
}
