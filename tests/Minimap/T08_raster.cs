using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using CodeWalker.Minimap;

// Raster: tile rectangles in the world, a ytd turned into a picture, and the background cache.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    const string Res = @"C:\Users\Yaroslav\Desktop\work\apps\modules\streams\map\stalker-new\stalker-minimap";

    static int Opaque(Bitmap b)
    {
        int n = 0;
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var bytes = new byte[d.Stride * d.Height];
            System.Runtime.InteropServices.Marshal.Copy(d.Scan0, bytes, 0, bytes.Length);
            for (int y = 0; y < d.Height; y++) for (int x = 0; x < d.Width; x++) if (bytes[y * d.Stride + x * 4 + 3] > 0) n++;
        }
        finally { b.UnlockBits(d); }
        return n;
    }

    static int Main()
    {
        var t = MinimapTunables.Vanilla;
        var r = MapTiles.RadarTileRect(t, 2, 0);
        Check("radar tile (2,0) = x -4140, y -5100, 4500 x 4500", (r.X == -4140) && (r.Y == -5100) && (r.Width == 4500) && (r.Height == 4500), r.ToString());
        Check("radar tile (2,0) holds Agroprom (-1017,-1030)", r.Contains(-1017f, -1030f));
        var r2 = MapTiles.RadarTileRect(t, 0, 1);
        Check("radar tile (0,1) is one tile to the east, two to the north", (r2.X == 360) && (r2.Y == 3900) && (r2.Height == 4500) && (r2.Width == 4500), r2.ToString());
        var v = MapTiles.VectorTileRect(t, 3, 5);
        Check("vector tile (3,5) is 1175 x 1388", (Math.Abs(v.Width - 1175f) < 0.01f) && (Math.Abs(v.Height - 12492f / 9) < 0.01f), v.ToString());
        Check("vector tile (3,5) x range", Math.Abs(v.X - (-4500f + 1175f * 3)) < 0.01f, v.ToString());
        Check("vector tile (3,5) y range", Math.Abs(v.Y - (8000f - 1388f * 6)) < 0.01f, v.ToString());

        // a real tile
        var real = new MapResource { Kind = MapResourceKind.RadarTile, Name = "minimap_2_0.ytd", A = 2, B = 0, Source = MapSource.Project, Path = Path.Combine(Res, "stream", "minimap_2_0.ytd") };
        real.Read = () => File.ReadAllBytes(real.Path);
        string err;
        var bmp = MapTiles.LoadRaster(real, 512, out err);
        Check("LoadRaster: a picture", bmp != null, err);
        if (bmp != null)
        {
            Check("LoadRaster: not larger than maxSide", (bmp.Width <= 512) && (bmp.Height <= 512), bmp.Width + "x" + bmp.Height);
            Check("LoadRaster: it is not empty", Opaque(bmp) > 0, "opaque " + Opaque(bmp));
            var big = MapTiles.LoadRaster(real, 4096, out err);
            Check("LoadRaster: a bigger maxSide takes the biggest level (2048)", (big != null) && (big.Width == 2048), big == null ? err : big.Width + "x" + big.Height);
            var tiny = MapTiles.LoadRaster(real, 64, out err);
            Check("LoadRaster: tiny maxSide still gives something (a level of at most 64, or the smallest there is)", (tiny != null) && (tiny.Width <= 64 || tiny.Width <= 4), tiny == null ? err : tiny.Width + "x" + tiny.Height);
            var dir = Environment.GetEnvironmentVariable("MINIMAP_OUT") ?? "C:/Temp/claude/minimap-out";
            Directory.CreateDirectory(dir);
            bmp.Save(Path.Combine(dir, "T08_minimap_2_0.png"), ImageFormat.Png);
        }
        var junk = new MapResource { Kind = MapResourceKind.RadarTile, Name = "j.ytd", Source = MapSource.Project, Read = () => new byte[100] };
        var jb = MapTiles.LoadRaster(junk, 512, out err);
        Check("LoadRaster: junk -> null with a reason", (jb == null) && !string.IsNullOrEmpty(err), err);
        var none = MapTiles.LoadRaster(new MapResource { Kind = MapResourceKind.RadarTile, Name = "n.ytd", Source = MapSource.Missing }, 512, out err);
        Check("LoadRaster: a missing resource -> null with a reason", (none == null) && !string.IsNullOrEmpty(err), err);

        // the cache: Request never blocks TryGet, the value shows up after Ready
        var gate = new ManualResetEvent(false);
        var cache = new TileCache<string>(key => { gate.WaitOne(5000); return "v:" + key; }, 8);
        var ready = new ManualResetEvent(false);
        int readyCount = 0;
        cache.Ready += () => { Interlocked.Increment(ref readyCount); ready.Set(); };
        var threads = new List<Thread>();
        for (int i = 0; i < 4; i++) { var th = new Thread(() => { for (int k = 0; k < 20; k++) cache.Request("a"); }); threads.Add(th); th.Start(); }
        foreach (var th in threads) th.Join(2000);
        string val;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool got = cache.TryGet("a", out val);
        Check("cache: TryGet does not wait for a slow loader", (sw.ElapsedMilliseconds < 200) && !got, sw.ElapsedMilliseconds + " ms");
        gate.Set();
        Check("cache: Ready is raised", ready.WaitOne(3000));
        Thread.Sleep(100);
        Check("cache: the value is there afterwards", cache.TryGet("a", out val) && (val == "v:a"), val);
        Check("cache: a key asked many times is loaded once (one Ready)", readyCount == 1, "ready " + readyCount);

        // capacity: oldest are dropped
        var small = new TileCache<string>(k => k, 2);
        var ev = new AutoResetEvent(false);
        small.Ready += () => ev.Set();
        foreach (var k in new[] { "k1", "k2", "k3" }) { small.Request(k); ev.WaitOne(2000); }
        string tmp;
        Check("cache: capacity 2 keeps the last two", !small.TryGet("k1", out tmp) && small.TryGet("k2", out tmp) && small.TryGet("k3", out tmp));

        // a loader that throws: no value, the cache lives
        var bad = new TileCache<string>(k => { throw new InvalidOperationException("x"); }, 2);
        var ev2 = new AutoResetEvent(false);
        bad.Ready += () => ev2.Set();
        bad.Request("q");
        Thread.Sleep(300);
        Check("cache: a failing loader gives no value and no crash", !bad.TryGet("q", out tmp));
        return fails == 0 ? 0 : 1;
    }
}
