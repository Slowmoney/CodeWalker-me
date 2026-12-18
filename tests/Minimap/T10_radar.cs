using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using CodeWalker.GameFiles;
using CodeWalker.Minimap;
using CodeWalker.Project;

// The radar view: raster tiles of the project under the game's vector tiles, pan / zoom / rotate.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    const string Res = @"C:\Users\Yaroslav\Desktop\work\apps\modules\streams\map\stalker-new\stalker-minimap";

    static bool Pump(Func<bool> cond, int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); if (cond()) return true; System.Threading.Thread.Sleep(20); }
        Application.DoEvents();
        return cond();
    }
    // draws until the background loading has nothing more to bring
    static Bitmap Settled(RadarCanvas c)
    {
        Bitmap b = c.Snapshot();
        for (int i = 0; i < 400; i++)
        {
            Pump(() => false, 50);
            if (c.Loading) { b = c.Snapshot(); continue; }
            b = c.Snapshot();
            if (!c.Loading) break;
        }
        return b;
    }
    static Color Px(Bitmap b, int x, int y) { return b.GetPixel(x, y); }
    static int Distinct(Bitmap b)
    {
        var set = new HashSet<int>();
        for (int y = 0; y < b.Height - 30; y += 7) for (int x = 0; x < b.Width; x += 7) set.Add  /* the bottom strip holds the notes text */(b.GetPixel(x, y).ToArgb());
        return set.Count;
    }
    static bool SameBitmap(Bitmap a, Bitmap b)
    {
        if ((a.Width != b.Width) || (a.Height != b.Height)) return false;
        for (int y = 0; y < a.Height - 30; y += 3) for (int x = 0; x < a.Width; x += 3) if (a.GetPixel(x, y) != b.GetPixel(x, y)) return false;
        return true;
    }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var game = GameFileCacheFactory.Create();
        game.SetGTAFolder("D:\\Games\\GTAV", false);
        game.Init(s => { }, s => { });
        var dir = Environment.GetEnvironmentVariable("MINIMAP_OUT") ?? "C:/Temp/claude/minimap-out";
        Directory.CreateDirectory(dir);
        try
        {
            // the project lists only the loose tiles: the vector layer is the game's
            var root = Path.Combine(Path.GetTempPath(), "minimap-t10-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var pf = new ProjectFile { Name = "t", Filepath = Path.Combine(root, "t.cwproj") };
            pf.AddMapResource(Path.Combine(Res, "stream"));
            var model = new MapEmuModel(() => pf, game);
            model.Rebuild();
            Check("the model is built", Pump(() => model.Resources != null && !model.Busy, 60000));
            Check("the game's vector tile is what the model sees", model.Resources.Resolve(MapResourceKind.VectorTile, 2, 6).Source == MapSource.Game);

            var form = new Form { ClientSize = new Size(800, 600) };
            var canvas = new RadarCanvas { Dock = DockStyle.Fill };
            form.Controls.Add(canvas);
            canvas.SetModel(model);
            form.Show();
            canvas.CenterX = -1017; canvas.CenterY = -1030; canvas.MetersPerPixel = 4f;
            Application.DoEvents();

            // nothing on: the background alone
            canvas.ShowBitmap = false; canvas.ShowVector = false;
            var empty = Settled(canvas);
            Check("both layers off: a plain background", Distinct(empty) <= 2, "distinct " + Distinct(empty));

            // raster only
            canvas.ShowBitmap = true; canvas.ShowVector = false; canvas.AlwaysDrawBitmap = true;
            var raster = Settled(canvas);
            raster.Save(Path.Combine(dir, "T10_radar_raster.png"), ImageFormat.Png);
            Check("raster only: it differs from the background", !SameBitmap(raster, empty) && Distinct(raster) > 8, "distinct " + Distinct(raster));

            // the pixel under the centre is the tile's pixel at Agroprom
            string err;
            var src = MapTiles.LoadRaster(model.Resources.Resolve(MapResourceKind.RadarTile, 2, 0), 2048, out err);
            var rect = MapTiles.RadarTileRect(model.Tunables, 2, 0);
            int u = (int)((-1017 - rect.X) / rect.Width * src.Width), v = (int)((rect.Y + rect.Height - (-1030)) / rect.Height * src.Height);
            Color want = src.GetPixel(u, v), got = Px(raster, canvas.Width / 2, canvas.Height / 2);
            Check("the pixel at the world point is the tile's pixel there (+-40)", Math.Abs(want.R - got.R) + Math.Abs(want.G - got.G) + Math.Abs(want.B - got.B) < 120, want + " vs " + got);

            // vector only
            canvas.ShowBitmap = false; canvas.ShowVector = true;
            var vec = Settled(canvas);
            vec.Save(Path.Combine(dir, "T10_radar_vector.png"), ImageFormat.Png);
            Check("vector only: it differs from the background", !SameBitmap(vec, empty), "distinct " + Distinct(vec));

            // both
            canvas.ShowBitmap = true; canvas.ShowVector = true;
            var both = Settled(canvas);
            both.Save(Path.Combine(dir, "T10_radar_both.png"), ImageFormat.Png);
            Check("both layers: not the raster alone", !SameBitmap(both, raster) || SameBitmap(vec, empty));

            // projection
            canvas.HeadingDegrees = 90;
            var p0 = new PointF(123, 456);
            var back = canvas.WorldToScreen(canvas.ScreenToWorld(p0));
            Check("WorldToScreen(ScreenToWorld(p)) = p with the view turned 90 degrees", (Math.Abs(back.X - p0.X) < 0.01f) && (Math.Abs(back.Y - p0.Y) < 0.01f), back.ToString());
            var c = canvas.WorldToScreen(new PointF((float)canvas.CenterX, (float)canvas.CenterY));
            Check("the centre of the view is the centre of the control", (Math.Abs(c.X - canvas.Width / 2f) < 0.01f) && (Math.Abs(c.Y - canvas.Height / 2f) < 0.01f), c.ToString());
            canvas.HeadingDegrees = 0;
            var north = canvas.WorldToScreen(new PointF((float)canvas.CenterX, (float)canvas.CenterY + 100));
            Check("heading 0: north is up on the screen", north.Y < canvas.Height / 2f && Math.Abs(north.X - canvas.Width / 2f) < 0.01f, north.ToString());

            // zoom at the cursor keeps the world point under it
            var cur = new PointF(200, 150);
            var wp = canvas.ScreenToWorld(cur);
            canvas.ZoomAt(cur, 1.25f);
            var wp2 = canvas.ScreenToWorld(cur);
            var after = canvas.WorldToScreen(wp);
            Check("zoom keeps the point under the cursor (1 px)", (Math.Abs(after.X - cur.X) <= 1f) && (Math.Abs(after.Y - cur.Y) <= 1f), after.ToString());
            Check("zoom changed the scale", Math.Abs(canvas.MetersPerPixel - 4f / 1.25f) < 0.001f, canvas.MetersPerPixel.ToString());
            canvas.MetersPerPixel = 4f;

            // rotating
            canvas.HeadingDegrees = 0; canvas.Rotate(15);
            Check("Rotate(15) turns by 15 degrees", Math.Abs(canvas.HeadingDegrees - 15) < 0.001, canvas.HeadingDegrees.ToString());
            canvas.Rotate(350);
            Check("the heading stays in 0..360", (canvas.HeadingDegrees >= 0) && (canvas.HeadingDegrees < 360), canvas.HeadingDegrees.ToString());

            // limits: absurd values are held
            canvas.MetersPerPixel = 0;
            Check("a zero scale is refused", canvas.MetersPerPixel > 0);
            canvas.MetersPerPixel = float.NaN;
            Check("NaN scale is refused", canvas.MetersPerPixel > 0);

            // the model changes while the window is open: it redraws without a crash
            pf.RemoveMapResource(Path.Combine(Res, "stream"));
            model.Rebuild();
            Pump(() => !model.Busy, 30000); Pump(() => false, 300);
            canvas.HeadingDegrees = 0; canvas.MetersPerPixel = 4f; canvas.ShowBitmap = true; canvas.ShowVector = false;
            var gone = Settled(canvas);
            gone.Save(Path.Combine(dir, "T10_radar_game_raster.png"), ImageFormat.Png);
            Check("with the list emptied the raster is the game's own: a picture, and not the project's", !SameBitmap(gone, raster) && !SameBitmap(gone, empty), "distinct " + Distinct(gone));

            form.Close();
            try { Directory.Delete(root, true); } catch { }
        }
        finally { game.Clear(); }
        Environment.Exit(fails == 0 ? 0 : 1);
        return 0;
    }
}
