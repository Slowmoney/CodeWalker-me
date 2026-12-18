using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using CodeWalker.Minimap;
using CodeWalker.Project;

// The pause map: sea underlay, the project's minimap_sea tiles, zoom steps from mapZoomData.meta (or a free zoom without it).
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    const string Res = @"C:\Users\Yaroslav\Desktop\work\apps\modules\streams\map\stalker-new\stalker-minimap";
    const string Majestic = @"D:\Games\MAJESTIC_GTA\cache\d24efb094b1358c6_result\mj_add_map\stream\common\data\ui\mapZoomData.meta";

    static bool Pump(Func<bool> cond, int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); if (cond()) return true; System.Threading.Thread.Sleep(20); }
        Application.DoEvents();
        return cond();
    }
    static Bitmap Settled(PauseCanvas c)
    {
        Bitmap b = c.Snapshot();
        for (int i = 0; i < 400; i++) { Pump(() => false, 50); b = c.Snapshot(); if (!c.Loading) { b = c.Snapshot(); break; } }
        return b;
    }
    static int Distinct(Bitmap b)
    {
        var set = new HashSet<int>();
        for (int y = 0; y < b.Height - 30; y += 7) for (int x = 0; x < b.Width; x += 7) set.Add(b.GetPixel(x, y).ToArgb());
        return set.Count;
    }
    static ProjectFile Project(string root, params string[] resources)
    {
        var pf = new ProjectFile { Name = "t", Filepath = Path.Combine(root, "t.cwproj") };
        foreach (var r in resources) pf.AddMapResource(r);
        return pf;
    }
    static MapEmuModel Build(ProjectFile pf)
    {
        var m = new MapEmuModel(() => pf, null);
        m.Rebuild();
        Pump(() => m.Resources != null && !m.Busy, 60000);
        return m;
    }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        CodeWalker.GameFiles.GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var dir = Environment.GetEnvironmentVariable("MINIMAP_OUT") ?? "C:/Temp/claude/minimap-out";
        Directory.CreateDirectory(dir);
        var root = Path.Combine(Path.GetTempPath(), "minimap-t11-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var form = new Form { ClientSize = new Size(800, 600) };
            var canvas = new PauseCanvas { Dock = DockStyle.Fill };
            form.Controls.Add(canvas);

            // no resources at all: the sea and a note
            var m0 = Build(Project(root));
            canvas.SetModel(m0);
            form.Show();
            canvas.CenterX = -1017; canvas.CenterY = -1030; canvas.MetersPerPixel = 4f;
            var none = Settled(canvas);
            Check("no tiles: only the sea underlay", Distinct(none) <= 2, "distinct " + Distinct(none));
            Check("no tiles: it says so", canvas.Notes.Any(n => n.Contains("no pause map tiles")), string.Join(" | ", canvas.Notes));
            var sea = none.GetPixel(10, 10);

            // the project's tiles
            var m1 = Build(Project(root, Path.Combine(Res, "stream")));
            canvas.SetModel(m1);
            var withTiles = Settled(canvas);
            withTiles.Save(Path.Combine(dir, "T11_pause.png"), ImageFormat.Png);
            Check("with minimap_sea tiles: a picture over the sea", Distinct(withTiles) > 8, "distinct " + Distinct(withTiles));
            string err;
            var src = MapTiles.LoadRaster(m1.Resources.Resolve(MapResourceKind.PauseTile, 2, 0), 1024, out err);
            var rect = MapTiles.RadarTileRect(m1.Tunables, 2, 0);
            int u = (int)((-1017 - rect.X) / rect.Width * src.Width), v = (int)((rect.Y + rect.Height + 1030) / rect.Height * src.Height);
            Color want = src.GetPixel(u, v), got = withTiles.GetPixel(canvas.Width / 2, canvas.Height / 2);
            Check("the centre pixel is the sea tile's pixel at Agroprom (+-40)", Math.Abs(want.R - got.R) + Math.Abs(want.G - got.G) + Math.Abs(want.B - got.B) < 120, want + " vs " + got);
            Check("no mapZoomData: free zoom, and it says so", (canvas.ZoomSteps == null) && canvas.Notes.Any(n => n.Contains("free zoom")), string.Join(" | ", canvas.Notes));

            // zoom steps from mapZoomData.meta
            var zdir = Path.Combine(root, "ui"); Directory.CreateDirectory(zdir);
            File.Copy(Majestic, Path.Combine(zdir, "mapZoomData.meta"));
            var m2 = Build(Project(root, Path.Combine(Res, "stream"), zdir));
            canvas.SetModel(m2);
            Settled(canvas);
            Check("mapZoomData: the five pause zoom steps", (canvas.ZoomSteps != null) && (canvas.ZoomSteps.Count == 5), canvas.ZoomSteps == null ? "null" : canvas.ZoomSteps.Count.ToString());
            if (canvas.ZoomSteps != null)
            {
                canvas.ZoomStep = 0;
                float m0pp = canvas.MetersPerPixel;
                canvas.StepZoom(+1); canvas.StepZoom(+1);
                Check("StepZoom(+1) twice reaches step 2 and zooms in", (canvas.ZoomStep == 2) && (canvas.MetersPerPixel < m0pp), canvas.ZoomStep + " " + canvas.MetersPerPixel + " from " + m0pp);
                for (int i = 0; i < 10; i++) canvas.StepZoom(+1);
                Check("the steps stop at the last one", canvas.ZoomStep == 4);
                for (int i = 0; i < 10; i++) canvas.StepZoom(-1);
                Check("and at the first one", canvas.ZoomStep == 0);
                Check("a step shows in the notes", canvas.Notes.Any(n => n.Contains("step 1/5")), string.Join(" | ", canvas.Notes));
            }

            // vector over the pause map only when the ymt asks for it (vanilla: no)
            Check("DrawVectorSeaPaused is off in the vanilla values", !m0.Tunables.DrawVectorSeaPaused);
            form.Close();
        }
        finally { try { Directory.Delete(root, true); } catch { } }
        Environment.Exit(fails == 0 ? 0 : 1);
        return 0;
    }
}
