using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using CodeWalker.GameFiles;
using CodeWalker.Minimap;

// Vector tiles: the game's own minimap_3_5.ydd (centre of Los Santos) drawn with the painter's algorithm.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }

    static byte[] Bytes(Bitmap b)
    {
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var bytes = new byte[d.Stride * d.Height];
            System.Runtime.InteropServices.Marshal.Copy(d.Scan0, bytes, 0, bytes.Length);
            return bytes;
        }
        finally { b.UnlockBits(d); }
    }
    static double Fill(Bitmap b)
    {
        var bytes = Bytes(b); int n = 0, total = b.Width * b.Height;
        var stride = bytes.Length / b.Height;
        for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) if (bytes[y * stride + x * 4 + 3] > 0) n++;
        return (double)n / total;
    }
    static bool Same(Bitmap a, Bitmap b)
    {
        if ((a.Width != b.Width) || (a.Height != b.Height)) return false;
        var x = Bytes(a); var y = Bytes(b);
        for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
        return true;
    }

    static int Main()
    {
        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var t = MinimapTunables.Vanilla;
        var game = GameFileCacheFactory.Create();
        try
        {
            game.SetGTAFolder("D:\\Games\\GTAV", false);
            game.Init(s => { }, s => { });
            var set = MapResourceResolver.Build(new List<string>(), game);
            var v35 = set.Resolve(MapResourceKind.VectorTile, 3, 5);
            Check("the game has minimap_3_5.ydd", v35.Source == MapSource.Game, v35.Source.ToString() + " " + v35.Note);
            //a corner tile of the grid, far from the city (whichever the game has)
            MapResource v05 = null; int fx = 0, fy = 0;
            foreach (var c in new[] { new[] { 0, 0 }, new[] { 7, 0 }, new[] { 0, 8 }, new[] { 7, 8 }, new[] { 0, 1 }, new[] { 7, 1 } })
            { var r = set.Resolve(MapResourceKind.VectorTile, c[0], c[1]); if (r.Source == MapSource.Game) { v05 = r; fx = c[0]; fy = c[1]; break; } }

            // the vector reader on a real ydd (the checks use it too)
            var info = MapChecks.ReadVectorInfo(v35);
            Check("ReadVectorInfo: minimap shader, colour, sane size", (info.Error == null) && info.HasColour && (info.MaxVertices > 0) && (info.MaxVertices <= 65535) && info.Shaders.Count > 0 && (info.Shaders[0] == "minimap"), info.Error + " shaders=" + string.Join(",", info.Shaders) + " colour=" + info.HasColour + " maxv=" + info.MaxVertices);

            var rect = MapTiles.VectorTileRect(t, 3, 5);
            string err;
            var a = MapTiles.RasterizeVector(v35, rect, 2f, out err);
            Check("RasterizeVector: a picture", a != null, err);
            if (a != null)
            {
                var dir = Environment.GetEnvironmentVariable("MINIMAP_OUT") ?? "C:/Temp/claude/minimap-out";
                Directory.CreateDirectory(dir);
                a.Save(Path.Combine(dir, "T09_minimap_3_5.png"), ImageFormat.Png);
                Check("size = world size / metres per pixel", (Math.Abs(a.Width - rect.Width / 2f) <= 1) && (Math.Abs(a.Height - rect.Height / 2f) <= 1), a.Width + "x" + a.Height);
                var f = Fill(a);
                Check("most of the central tile is drawn (> 5%)", f > 0.05, "fill " + f.ToString("0.000"));
                var a2 = MapTiles.RasterizeVector(v35, rect, 2f, out err);
                Check("two runs are byte-identical", (a2 != null) && Same(a, a2));
                var half = MapTiles.RasterizeVector(v35, new RectangleF(rect.X, rect.Y, rect.Width / 2f, rect.Height), 2f, out err);
                Check("half the width gives half the picture", (half != null) && (Math.Abs(half.Width - a.Width / 2) <= 1) && (half.Height == a.Height), half == null ? err : half.Width + "x" + half.Height);
                var coarse = MapTiles.RasterizeVector(v35, rect, 8f, out err);
                Check("more metres per pixel is a smaller picture", (coarse != null) && (coarse.Width < a.Width / 3), coarse == null ? err : coarse.Width + "x" + coarse.Height);
            }
            if (v05 != null)
            {
                var far = MapTiles.RasterizeVector(v05, MapTiles.VectorTileRect(t, fx, fy), 4f, out err);
                Check("a corner tile " + fx + "_" + fy + " far from the city is mostly empty (< 20%)", (far != null) && (Fill(far) < 0.2), far == null ? err : "fill " + Fill(far).ToString("0.000"));
            }
            else Console.WriteLine("SKIP no corner vector tile in the game");

            var tooBig = MapTiles.RasterizeVector(v35, new RectangleF(-5000, -5000, 100000, 100000), 0.01f, out err);
            Check("an absurd size is refused, not allocated", (tooBig == null) && !string.IsNullOrEmpty(err), err);

            var junk = new MapResource { Kind = MapResourceKind.VectorTile, Name = "j.ydd", Source = MapSource.Project, Read = () => new byte[100] };
            var jb = MapTiles.RasterizeVector(junk, rect, 2f, out err);
            Check("junk bytes -> null with a reason", (jb == null) && !string.IsNullOrEmpty(err), err);
        }
        finally { game.Clear(); }
        return fails == 0 ? 0 : 1;
    }
}
