using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using CodeWalker;
using CodeWalker.GameFiles;
using CodeWalker.Studio;

static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }

    static int Distinct(Bitmap b)
    {
        var set = new HashSet<int>();
        for (int y = 0; y < b.Height; y += 2) for (int x = 0; x < b.Width; x += 2) set.Add(b.GetPixel(x, y).ToArgb() & 0xFCFCFC);
        return set.Count;
    }

    [STAThread]
    static int Main()
    {
        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var gfc = GameFileCacheFactory.Create();
        gfc.SetGTAFolder("D:\\Games\\GTAV", false);
        gfc.Init(s => { }, s => { });
        bool pump = true;
        var pumper = new Thread(() => { while (pump) { gfc.ContentThreadProc(); Thread.Sleep(1); } }); pumper.IsBackground = true; pumper.Start();
        var loop = new DataLoop("t12", 2);
        string dir = Path.Combine(Path.GetTempPath(), "studio-thumbs-test-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string shots = Environment.GetEnvironmentVariable("STUDIO_SHOTS");

        // the build key follows gta5.exe
        var k1 = ThumbnailService.BuildKey("D:\\Games\\GTAV");
        Check("build-key-stable", k1.Length >= 6 && k1 == ThumbnailService.BuildKey("D:\\Games\\GTAV"), k1);
        Check("build-key-missing-exe-is-ok", ThumbnailService.BuildKey("C:\\no\\such\\folder").Length > 0);

        // 1) a request renders, saves and announces
        var svc = new ThumbnailService(gfc, loop, dir, "key1");
        Check("nothing-before-request", svc.TryGet("adder") == null && !svc.HostStarted);
        var ready = new ManualResetEvent(false); string readyName = null;
        svc.Ready += n => { readyName = n; ready.Set(); };
        var sw = Stopwatch.StartNew();
        svc.Request("adder");
        bool got = ready.WaitOne(60000);
        Check("ready-raised", got && readyName == "adder", sw.Elapsed.TotalSeconds.ToString("0.0") + " s (first request includes starting the host)");
        string file = Path.Combine(dir, "adder.key1.png");
        Check("png-written", File.Exists(file), file);
        var img = svc.TryGet("adder") as Bitmap;
        Check("tryget-after-ready", img != null && img.Width == 256 && img.Height == 160, img == null ? "null" : img.Width + "x" + img.Height);
        if (img != null)
        {
            Check("picture-has-a-car", Distinct(img) > 40, Distinct(img) + " distinct colours");
            if (!string.IsNullOrEmpty(shots)) { Directory.CreateDirectory(shots); img.Save(Path.Combine(shots, "thumb_adder.png")); }
        }

        // a second one is quicker: the host is already up
        var ready2 = new ManualResetEvent(false);
        svc.Ready += n => { if (n == "sultan") ready2.Set(); };
        sw.Restart();
        svc.Request("sultan");
        bool got2 = ready2.WaitOne(30000);
        Check("second-request-ready", got2, sw.Elapsed.TotalSeconds.ToString("0.0") + " s");
        if (got2 && !string.IsNullOrEmpty(shots)) { using (var b = (Image)svc.TryGet("sultan")) { b.Save(Path.Combine(shots, "thumb_sultan.png")); } }
        Check("renders-counted", svc.RendersDone == 2, svc.RendersDone + "");

        // an unknown name is reported, not retried forever, and does not break the queue
        var failed = new ManualResetEvent(false); string failedName = null;
        svc.Failed += (n, why) => { failedName = n; failed.Set(); };
        svc.Request("nosuchcar");
        Check("unknown-reported", failed.WaitOne(20000) && failedName == "nosuchcar");
        svc.Request("nosuchcar");
        Thread.Sleep(300);
        Check("unknown-not-requeued", svc.RendersDone == 2);
        svc.Dispose();

        // 2) a new process (a new service over the same folder) reads it from disk: no host, no render
        var svc2 = new ThumbnailService(gfc, loop, dir, "key1");
        var disk = svc2.TryGet("adder");
        Check("from-disk-at-once", disk != null && !svc2.HostStarted && svc2.RendersDone == 0);
        svc2.Request("adder");
        Thread.Sleep(500);
        Check("request-for-cached-does-not-render", !svc2.HostStarted && svc2.RendersDone == 0);
        svc2.Dispose();

        // 3) another build of the game: the old file is not used
        var svc3 = new ThumbnailService(gfc, loop, dir, "key2");
        Check("new-build-key-invalidates", svc3.TryGet("adder") == null);
        svc3.Dispose();

        // the browser asks only for the rows it shows, top row first, and redraws when a picture arrives
        {
            var svc6 = new ThumbnailService(gfc, loop, dir, "key6");
            var cat = new VehicleCatalog(null);
            var asked = new List<string>();
            var panel = new BrowserPanel(cat, loop, n => { });
            panel.ThumbnailProvider = n => { lock (asked) asked.Add(n); var im = svc6.TryGet(n); if (im == null) svc6.Request(n); return im; };
            var all = new List<VehicleEntry>();
            all.Add(new VehicleEntry { Name = "adder", DisplayName = "Adder", Make = "Truffade", VehicleClass = "VC_SUPER" });
            for (int i = 0; i < 400; i++) all.Add(new VehicleEntry { Name = "fake" + i, DisplayName = "Fake " + i, Make = "X", VehicleClass = "VC_SUPER" });
            panel.Show();
            cat.Publish(all);
            var until = DateTime.Now.AddSeconds(5);
            while (DateTime.Now < until && panel.VisibleCount < 401) { Application.DoEvents(); Thread.Sleep(20); }
            Thread.Sleep(500); Application.DoEvents();
            var rdy = new ManualResetEvent(false);
            svc6.Ready += n => { if (n == "adder") rdy.Set(); };
            until = DateTime.Now.AddSeconds(40);
            while (DateTime.Now < until && !rdy.WaitOne(50)) Application.DoEvents();
            string[] names; lock (asked) names = asked.ToArray();
            Check("browser-asks-for-visible-rows", names.Contains("adder") && !names.Contains("fake399") && names.Distinct().Count() < 60, names.Distinct().Count() + " rows asked");
            Check("browser-got-the-picture", rdy.WaitOne(0) && svc6.TryGet("adder") != null);
            panel.Close();
            svc6.Dispose();
        }

        // 4) disposing with work in the queue throws nothing and returns
        var svc4 = new ThumbnailService(gfc, loop, dir, "key4");
        bool threw = false;
        var sw4 = Stopwatch.StartNew();
        try
        {
            foreach (var n in new[] { "zentorno", "elegy2", "comet2", "banshee", "buffalo", "futo" }) svc4.Request(n);
            Thread.Sleep(2500);
            svc4.Dispose();
            svc4.Request("adder");       //after dispose: ignored
            svc4.Dispose();              //twice is fine
        }
        catch (Exception ex) { threw = true; Console.WriteLine(ex); }
        Check("dispose-mid-queue", !threw && sw4.Elapsed.TotalSeconds < 30, sw4.Elapsed.TotalSeconds.ToString("0.0") + " s");

        // 5) disposing before anything was requested is fine as well
        var svc5 = new ThumbnailService(gfc, loop, dir, "key5");
        svc5.Dispose();
        Check("dispose-unused", true);

        try { Directory.Delete(dir, true); } catch { }
        pump = false; loop.Dispose();
        return fails;
    }
}
