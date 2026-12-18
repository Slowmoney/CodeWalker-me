using CodeWalker.GameFiles;
using CodeWalker.Utils;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace CodeWalker.Minimap
{
    /// <summary>Where the tiles lie in the world, and tile files turned into pictures.</summary>
    public static class MapTiles
    {
        /// <summary>The world rectangle of the raster tile at (row, col). World Y points up, so the rectangle's Y is its bottom edge.</summary>
        public static RectangleF RadarTileRect(MinimapTunables t, int row, int col)
        {
            float x = t.BitmapStartX + t.BitmapTileSizeX * col;
            float y = t.BitmapStartY - t.BitmapTileSizeY * (row + 1);
            return new RectangleF(x, y, t.BitmapTileSizeX, t.BitmapTileSizeY);
        }

        /// <summary>The world rectangle of the vector tile at grid cell (x, y): the world is cut into 8 columns and 9 rows.</summary>
        public static RectangleF VectorTileRect(MinimapTunables t, int x, int y)
        {
            float w = t.WorldSizeX / 8f, h = t.WorldSizeY / 9f;
            return new RectangleF(t.WorldStartX + w * x, t.WorldStartY - h * (y + 1), w, h);
        }

        /// <summary>The vertex component that holds the colour (Colour0 = flags bit 4, else Colour1 = bit 5); -1 when the vertices have none.
        /// The game's vector tiles are laid out as position + colour only (flags 0b10001).</summary>
        public static int ColourComponent(VertexDeclaration info)
        {
            if (info == null) return -1;
            for (int k = 4; k <= 5; k++) if (((info.Flags >> k) & 1) != 0) return k;
            return -1;
        }

        /// <summary>The biggest picture RasterizeVector will make (pixels on a side).</summary>
        public const int MaxVectorSide = 8192;

        private struct Tri { public float Z; public PointF A, B, C; public int Argb; }

        /// <summary>
        /// Draws a vector tile (ydd) the way the radar does: triangles back to front by their mean height (Z is the layer order), each in the mean
        /// of its vertex colours, on a transparent picture. <paramref name="world"/> is the area shown (world Y up, picture Y down).
        /// Null with the reason in <paramref name="error"/> when the file can't be read or the picture would be absurdly big.
        /// </summary>
        public static Bitmap RasterizeVector(MapResource ydd, RectangleF world, float metersPerPixel, out string error)
        {
            error = null;
            if ((metersPerPixel <= 0) || float.IsNaN(metersPerPixel) || (world.Width <= 0) || (world.Height <= 0)) { error = "nothing to draw: the area or the scale is empty"; return null; }
            double fw = Math.Ceiling(world.Width / metersPerPixel), fh = Math.Ceiling(world.Height / metersPerPixel);
            if ((fw > MaxVectorSide) || (fh > MaxVectorSide)) { error = "the picture would be " + fw + " x " + fh + " pixels; the limit is " + MaxVectorSide + " on a side"; return null; }
            int w = (int)fw, h = (int)fh;

            var file = MapFiles.Load<YddFile>(ydd, out error);
            if (file == null) return null;
            try
            {
                var tris = new List<Tri>();
                //the picture is rounded up to whole pixels: scale so that the area fills it exactly (no gap at the edge of a tile)
                float x0 = world.X, y1 = world.Y + world.Height, inv = w / world.Width, invY = h / world.Height;
                foreach (var d in file.Drawables ?? new Drawable[0])
                    foreach (var m in d.AllModels ?? new DrawableModel[0])
                        foreach (var g in m.Geometries ?? new DrawableGeometry[0])
                        {
                            var vd = g.VertexData; var idx = g.IndexBuffer?.Indices;
                            if ((vd == null) || (vd.Info == null) || (idx == null)) continue;
                            int vc = (int)vd.VertexCount;
                            int colourComp = ColourComponent(vd.Info);
                            bool colour = colourComp >= 0;
                            for (int i = 0; i + 2 < idx.Length; i += 3)
                            {
                                int i0 = idx[i], i1 = idx[i + 1], i2 = idx[i + 2];
                                if ((i0 >= vc) || (i1 >= vc) || (i2 >= vc)) continue;
                                var p0 = vd.GetVector3(i0, 0); var p1 = vd.GetVector3(i1, 0); var p2 = vd.GetVector3(i2, 0);
                                //the triangle's box in the world: skip what lies outside the area
                                float minx = Math.Min(p0.X, Math.Min(p1.X, p2.X)), maxx = Math.Max(p0.X, Math.Max(p1.X, p2.X));
                                float miny = Math.Min(p0.Y, Math.Min(p1.Y, p2.Y)), maxy = Math.Max(p0.Y, Math.Max(p1.Y, p2.Y));
                                if ((maxx < world.X) || (minx > world.X + world.Width) || (maxy < world.Y) || (miny > y1)) continue;
                                int r = 255, gr = 255, b = 255, al = 255;
                                if (colour)
                                {
                                    var c0 = vd.GetColour(i0, colourComp); var c1 = vd.GetColour(i1, colourComp); var c2 = vd.GetColour(i2, colourComp);
                                    r = (c0.R + c1.R + c2.R) / 3; gr = (c0.G + c1.G + c2.G) / 3; b = (c0.B + c1.B + c2.B) / 3; al = (c0.A + c1.A + c2.A) / 3;
                                }
                                tris.Add(new Tri
                                {
                                    Z = (p0.Z + p1.Z + p2.Z) / 3f,
                                    A = new PointF((p0.X - x0) * inv, (y1 - p0.Y) * invY),
                                    B = new PointF((p1.X - x0) * inv, (y1 - p1.Y) * invY),
                                    C = new PointF((p2.X - x0) * inv, (y1 - p2.Y) * invY),
                                    Argb = (al << 24) | (r << 16) | (gr << 8) | b,
                                });
                            }
                        }
                //back to front; a stable order for equal heights (list order) so that two runs give the same picture
                var order = Enumerable.Range(0, tris.Count).OrderBy(i => tris[i].Z).ThenBy(i => i).ToList();
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (var gfx = Graphics.FromImage(bmp))
                {
                    gfx.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                    gfx.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                    gfx.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
                    var pts = new PointF[3];
                    foreach (var i in order)
                    {
                        var tr = tris[i];
                        pts[0] = tr.A; pts[1] = tr.B; pts[2] = tr.C;
                        using (var br = new SolidBrush(Color.FromArgb(tr.Argb)))
                            gfx.FillPolygon(br, pts);
                    }
                }
                return bmp;
            }
            catch (Exception ex)
            {
                error = ydd.Name + " cannot be drawn: " + ex.Message;
                return null;
            }
        }

        /// <summary>
        /// Opens a raster tile (ytd) as a picture: the biggest mip level that is no larger than maxSide (the smallest level when even that is too big).
        /// Null with the reason in <paramref name="error"/> when it can't be read; never throws.
        /// </summary>
        public static Bitmap LoadRaster(MapResource tile, int maxSide, out string error)
        {
            var ytd = MapFiles.Load<YtdFile>(tile, out error);
            if (ytd == null) return null;
            try
            {
                var tex = ytd.TextureDict?.Textures?.data_items?.FirstOrDefault();
                if (tex == null) { error = tile.Name + " holds no texture"; return null; }
                int levels = Math.Max(1, (int)tex.Levels);
                int mip = 0;
                while ((mip < levels - 1) && (Math.Max(tex.Width >> mip, tex.Height >> mip) > maxSide)) mip++;
                var px = DDSIO.GetPixels(tex, mip);
                int w = Math.Max(1, tex.Width >> mip), h = Math.Max(1, tex.Height >> mip);
                if ((px == null) || (px.Length < w * h * 4)) { error = tile.Name + ": the pixels of level " + mip + " are not there"; return null; }
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    for (int y = 0; y < h; y++)
                        Marshal.Copy(px, y * w * 4, d.Scan0 + y * d.Stride, w * 4);
                }
                finally { bmp.UnlockBits(d); }
                error = null;
                return bmp;
            }
            catch (Exception ex)
            {
                error = tile.Name + " cannot be drawn: " + ex.Message;
                return null;
            }
        }
    }

    /// <summary>
    /// Loads things on a worker thread so that drawing never waits: <see cref="Request"/> queues a key, <see cref="TryGet"/> returns at once with what is
    /// there, <see cref="Ready"/> (raised on the worker thread) says something new arrived. The oldest values are dropped beyond the capacity;
    /// a loader that throws leaves the key without a value.
    /// </summary>
    public sealed class TileCache<T> where T : class
    {
        private readonly Func<string, T> load;
        private int capacity;
        private readonly List<T> evicted = new List<T>();   //let go of by the cache, to be disposed by whoever draws (never while a paint may hold them)
        private readonly object sync = new object();
        private readonly Dictionary<string, T> values = new Dictionary<string, T>();
        private readonly LinkedList<string> order = new LinkedList<string>();
        private readonly HashSet<string> pending = new HashSet<string>();
        private readonly Queue<string> queue = new Queue<string>();
        private readonly HashSet<string> failed = new HashSet<string>();
        private Thread worker;
        private int generation; //raised by Clear: what was being loaded meanwhile is stale and dropped

        public event Action Ready;

        /// <summary>True when nothing is waiting to be loaded or being loaded.</summary>
        public bool Idle { get { lock (sync) return pending.Count == 0; } }

        public TileCache(Func<string, T> load, int capacity)
        {
            this.load = load;
            this.capacity = Math.Max(1, capacity);
        }

        public bool TryGet(string key, out T value)
        {
            lock (sync)
            {
                return values.TryGetValue(key, out value);
            }
        }

        /// <summary>Makes room for at least <paramref name="n"/> values (it never shrinks): a view that shows more tiles than the cache holds would reload them for ever.</summary>
        public void EnsureCapacity(int n) { lock (sync) { if (n > capacity) capacity = n; } }

        /// <summary>The values the cache has let go of since the last call: eviction, Clear, and results that arrived too late. They are the caller's to dispose.</summary>
        public List<T> TakeEvicted()
        {
            lock (sync) { var res = new List<T>(evicted); evicted.Clear(); return res; }
        }

        /// <summary>True when the key was tried and gave nothing (so drawing needn't keep asking).</summary>
        public bool Failed(string key) { lock (sync) return failed.Contains(key); }

        public void Request(string key)
        {
            lock (sync)
            {
                if (values.ContainsKey(key) || pending.Contains(key) || failed.Contains(key)) return;
                pending.Add(key);
                queue.Enqueue(key);
                if (worker == null)
                {
                    worker = new Thread(Work) { IsBackground = true, Name = "Map tiles", Priority = ThreadPriority.BelowNormal };
                    worker.Start();
                }
                else Monitor.Pulse(sync);
            }
        }

        /// <summary>Forgets everything (the set of resources changed).</summary>
        public void Clear()
        {
            lock (sync) { evicted.AddRange(values.Values); values.Clear(); order.Clear(); failed.Clear(); generation++; }
        }

        private void Work()
        {
            while (true)
            {
                string key; int gen;
                lock (sync)
                {
                    while (queue.Count == 0)
                    {
                        if (!Monitor.Wait(sync, 5000) && (queue.Count == 0)) { worker = null; return; } //idle: the thread ends, the next Request starts a new one
                    }
                    key = queue.Dequeue();
                    gen = generation;
                }
                T v = null;
                try { v = load(key); } catch (Exception) { v = null; }
                lock (sync)
                {
                    pending.Remove(key);
                    if (gen != generation) { if (v != null) evicted.Add(v); }
                    else if (v != null)
                    {
                        values[key] = v; order.AddLast(key);
                        while (order.Count > capacity) { evicted.Add(values[order.First.Value]); values.Remove(order.First.Value); order.RemoveFirst(); }
                    }
                    else failed.Add(key);
                }
                var h = Ready;
                try { if (h != null) h(); } catch (Exception) { }
            }
        }
    }
}
