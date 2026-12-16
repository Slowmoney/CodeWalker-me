using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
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
    static Bitmap Shot(StudioForm f) { Thread.Sleep(500); var t = f.Renderer.DXMan.CaptureNextFrame(); return t.Wait(15000) ? t.Result : null; }
    static int DiffPixels(Bitmap a, Bitmap b)
    {
        int n = 0;
        for (int y = 0; y < a.Height; y += 2) for (int x = 0; x < a.Width; x += 2)
            { var p = a.GetPixel(x, y); var q = b.GetPixel(x, y); if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 45) n++; }
        return n;
    }
    static bool WaitFor(Func<bool> c, int ms) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { if (c()) return true; Thread.Sleep(50); } return c(); }
    static T OnUi<T>(Control c, Func<T> f) { T r = default(T); c.Invoke((Action)(() => { r = f(); })); return r; }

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
        var loop = new DataLoop("t09", 4);
        var f = new StudioForm(gfc, loop);
        f.Shown += (s, e) => Task.Run(() =>
        {
            try
            {
                Thread.Sleep(3500);
                f.SelectVehicle("adder");
                WaitFor(() => f.CurrentVehicle != null && f.CurrentVehicle.Name == "adder", 30000);
                Thread.Sleep(3000);
                var stock = Shot(f);

                // ---- paint
                var pal = f.Palette;
                Check("palette-available", pal != null && pal.Colors.Count > 100, pal == null ? "null" : pal.Colors.Count.ToString());
                var red = pal.Colors.FirstOrDefault(c => c.Rgb.R > 150 && c.Rgb.G < 40 && c.Rgb.B < 40) ?? pal.Colors[27];
                OnUi(f, () => { f.PaintPanel.SelectColor(PaintTarget.Primary, red.Id); return 0; });
                Check("state-primary", f.State.PrimaryColorId == red.Id);
                Thread.Sleep(600);
                var exp = PaintPalette.Apply(f.State.PrimaryFinish, red.Rgb);
                var got = f.Renderer.Paint.Primary;
                bool same = f.Renderer.Paint.Enabled && Math.Abs(got.Red * 255 - exp.R) < 1.5 && Math.Abs(got.Green * 255 - exp.G) < 1.5 && Math.Abs(got.Blue * 255 - exp.B) < 1.5;
                Check("renderer-paint-follows-state", same, got.Red.ToString("0.00") + "," + got.Green.ToString("0.00") + "," + got.Blue.ToString("0.00") + " vs " + exp);
                int d = DiffPixels(stock, Shot(f));
                Check("picture-changed", d > 1500, d + " px");

                OnUi(f, () => { f.PaintPanel.SetFinish(PaintFinish.Chrome); return 0; });
                Thread.Sleep(600);
                var chrome = PaintPalette.Apply(PaintFinish.Chrome, red.Rgb);
                Check("finish-applied", Math.Abs(f.Renderer.Paint.Primary.Red * 255 - chrome.R) < 1.5);
                Check("finish-labelled-approximate", f.PaintPanel.FinishLabel.Contains("приближённо"), f.PaintPanel.FinishLabel);
                OnUi(f, () => { f.PaintPanel.SetFinish(PaintFinish.Classic); return 0; });

                // ---- colour combinations from carvariations
                Check("combos-listed", WaitFor(() => f.LiveryPanel.Combos.Count > 0, 5000), f.LiveryPanel.Combos.Count.ToString());
                if (f.LiveryPanel.Combos.Count > 0)
                {
                    var c0 = f.LiveryPanel.Combos[0];
                    OnUi(f, () => { f.LiveryPanel.ApplyCombo(0); return 0; });
                    Check("combo-sets-colours", f.State.PrimaryColorId == c0.Indices[0] && f.State.SecondaryColorId == (c0.Indices.Length > 1 ? (int?)c0.Indices[1] : null));
                }

                // ---- a vehicle without meta: bare .yft
                var ent = gfc.GetYftEntry(JenkHash.GenHash("adder_hi"));
                var tmp = Path.Combine(Path.GetTempPath(), "adder_hi.yft");
                File.WriteAllBytes(tmp, ResourceBuilder.AddResourceHeader((RpfResourceFileEntry)ent, ResourceBuilder.Compress(ent.File.ExtractFile(ent))));
                f.OpenYft(tmp);
                WaitFor(() => f.CurrentVehicle != null && f.CurrentVehicle.Name == "adder_hi", 30000);
                Check("no-meta-message", WaitFor(() => OnUi(f, () => f.LiveryPanel.StatusMessage).Contains("нет меты для этой модели"), 5000), OnUi(f, () => f.LiveryPanel.StatusMessage));
                Check("no-meta-disabled", !OnUi(f, () => f.LiveryPanel.ContentEnabled));
                Check("paint-still-works-without-meta", OnUi(f, () => f.PaintPanel.ContentEnabled));
            }
            catch (Exception ex) { Check("exception", false, ex.ToString()); }
            finally { f.BeginInvoke((Action)(() => f.Close())); }
        });
        Application.Run(f);
        pump = false; loop.Dispose(); gfc.Clear();
        return fails;
    }
}
