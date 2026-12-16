using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodeWalker;
using CodeWalker.GameFiles;
using CodeWalker.Studio;

static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }

    static Bitmap Shot(StudioForm f)
    {
        Thread.Sleep(500);
        var t = f.Renderer.DXMan.CaptureNextFrame();
        return t.Wait(15000) ? t.Result : null;
    }
    static int DiffPixels(Bitmap a, Bitmap b)
    {
        int n = 0;
        for (int y = 0; y < a.Height; y += 2)
            for (int x = 0; x < a.Width; x += 2)
            {
                var p = a.GetPixel(x, y); var q = b.GetPixel(x, y);
                if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 45) n++;
            }
        return n;
    }
    static bool WaitFor(Func<bool> cond, int ms) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { if (cond()) return true; Thread.Sleep(50); } return cond(); }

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
        var loop = new DataLoop("t07", 4);

        var f = new StudioForm(gfc, loop);
        var failed = new List<string>();
        f.VehicleLoadFailed += (n, why) => { lock (failed) failed.Add(n + ": " + why); };
        f.Shown += (s, e) => Task.Run(() =>
        {
            try
            {
                Thread.Sleep(3500);                        // sky/timecycle init, first frames
                var empty = Shot(f);
                Check("empty-shot", empty != null);

                f.SelectVehicle("adder");
                Check("adder-loaded", WaitFor(() => f.CurrentVehicle != null && f.CurrentVehicle.Name == "adder", 30000));
                Check("state-vehicle", f.State.VehicleName == "adder");
                Thread.Sleep(3000);                        // textures stream in
                var withCar = Shot(f);
                int d = DiffPixels(empty, withCar);
                Check("vehicle-drawn", d > 1500, d + " px differ from the empty scene");

                f.SelectVehicle("sultan"); f.SelectVehicle("elegy2");
                Check("rapid-switch-final", WaitFor(() => f.CurrentVehicle != null && f.CurrentVehicle.Name == "elegy2", 30000));
                Thread.Sleep(4000);
                Check("rapid-switch-stays", f.CurrentVehicle.Name == "elegy2" && f.State.VehicleName == "elegy2", f.CurrentVehicle.Name);

                f.SelectVehicle("nosuchcar");
                Check("unknown-reported", WaitFor(() => { lock (failed) return failed.Count > 0; }, 10000), string.Join(";", failed));
                Check("unknown-keeps-previous", f.CurrentVehicle.Name == "elegy2");

                var ent = gfc.GetYftEntry(JenkHash.GenHash("adder_hi"));
                var tmp = Path.Combine(Path.GetTempPath(), "adder_hi.yft");
                File.WriteAllBytes(tmp, ResourceBuilder.AddResourceHeader((RpfResourceFileEntry)ent, ResourceBuilder.Compress(ent.File.ExtractFile(ent))));
                f.OpenYft(tmp);
                Check("yft-opened", WaitFor(() => f.CurrentVehicle != null && f.CurrentVehicle.Name == "adder_hi", 30000), f.StatusText + " | " + string.Join(";", failed));
                Check("yft-has-no-meta", f.CurrentVehicle.InitData == null);
                Thread.Sleep(3000);
                int d2 = DiffPixels(empty, Shot(f));
                Check("yft-drawn", d2 > 1500, d2 + " px");

                var layout = Path.Combine(Path.GetTempPath(), "studio-layout-test.xml");
                bool saved = false; bool restored = false; bool garbage = true;
                f.Invoke((Action)(() =>
                {
                    saved = f.SaveLayout(layout);
                    var f2 = new StudioForm(gfc, loop);          // LoadLayout is a start-up operation: it needs a fresh dock panel
                    restored = f2.LoadLayout(layout);
                    f2.Dispose();
                }));
                Check("layout-saved", saved && File.Exists(layout));
                Check("layout-restored", restored, f.StatusText);
                File.WriteAllText(layout, "<this is not a layout");
                f.Invoke((Action)(() => { garbage = f.LoadLayout(layout); }));
                Check("corrupt-layout-ignored", garbage == false);
                Check("view-still-there", f.DockHost.Contents.Count >= 1);
            }
            catch (Exception ex) { Check("exception", false, ex.ToString()); }
            finally { f.BeginInvoke((Action)(() => f.Close())); }
        });
        Application.Run(f);
        pump = false;
        loop.Dispose();
        gfc.Clear();
        return fails;
    }
}
