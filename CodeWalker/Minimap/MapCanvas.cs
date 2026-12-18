using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace CodeWalker.Minimap
{
    /// <summary>
    /// A map view over the world: centre, scale (metres per pixel) and heading, drag to pan, wheel to zoom at the cursor, R to turn by 15 degrees.
    /// Drawing only uses what the background loaders have ready and asks for the rest, so the view never freezes.
    /// </summary>
    public abstract class MapCanvas : Control
    {
        protected MapEmuModel Model;
        private float mpp = 4f;
        private float heading;
        private Point dragFrom; private bool dragging;
        protected static readonly Color NoDataColour = Color.FromArgb(52, 52, 52);

        public double CenterX { get; set; }
        public double CenterY { get; set; }
        public float HeadingDegrees { get { return heading; } set { heading = Norm(value); Invalidate(); } }
        public bool ShowBitmap { get { return showBitmap; } set { showBitmap = value; Invalidate(); } }
        public bool ShowVector { get { return showVector; } set { showVector = value; Invalidate(); } }
        private bool showBitmap = true, showVector = true;
        /// <summary>True while a tile asked for is still being loaded (the picture will change).</summary>
        public abstract bool Loading { get; }
        public float MinMetersPerPixel = 0.1f, MaxMetersPerPixel = 64f;
        public event Action StatusChanged;

        public float MetersPerPixel
        {
            get { return mpp; }
            set
            {
                if (float.IsNaN(value) || float.IsInfinity(value) || (value <= 0)) return; //refused: the view keeps its scale
                mpp = Math.Min(MaxMetersPerPixel, Math.Max(MinMetersPerPixel, value));
                Invalidate();
            }
        }

        protected MapCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
        }

        private static float Norm(float d) { d = d % 360f; if (d < 0) d += 360f; return d; }

        public virtual void SetModel(MapEmuModel m)
        {
            if (Model != null) Model.Changed -= OnModelChanged;
            Model = m;
            if (Model != null) Model.Changed += OnModelChanged;
            OnModelSet();
            Invalidate();
        }
        protected virtual void OnModelSet() { }
        protected virtual void OnModelReplaced() { }
        private void OnModelChanged()
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(new Action(() => { OnModelReplaced(); Invalidate(); }));
            }
            catch (Exception) { }
        }

        protected void RaiseStatus() { var h = StatusChanged; if (h != null) h(); }
        protected void LoadedSomething()
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(Invalidate)); } catch (Exception) { }
        }

        public void Rotate(float degrees) { HeadingDegrees = heading + degrees; }

        public PointF WorldToScreen(PointF w)
        {
            double dx = (w.X - CenterX) / mpp, dy = -(w.Y - CenterY) / mpp;
            double th = heading * Math.PI / 180.0, c = Math.Cos(th), s = Math.Sin(th);
            return new PointF((float)(Width / 2.0 + dx * c - dy * s), (float)(Height / 2.0 + dx * s + dy * c));
        }

        public PointF ScreenToWorld(PointF p)
        {
            double sx = p.X - Width / 2.0, sy = p.Y - Height / 2.0;
            double th = heading * Math.PI / 180.0, c = Math.Cos(th), s = Math.Sin(th);
            double dx = sx * c + sy * s, dy = -sx * s + sy * c;
            return new PointF((float)(CenterX + dx * mpp), (float)(CenterY - dy * mpp));
        }

        /// <summary>Changes the scale by <paramref name="factor"/> (more than 1 zooms in) keeping the world point under <paramref name="screen"/> where it is.</summary>
        public void ZoomAt(PointF screen, float factor)
        {
            if ((factor <= 0) || float.IsNaN(factor)) return;
            var w = ScreenToWorld(screen);
            var old = mpp;
            MetersPerPixel = mpp / factor;
            if (mpp == old) return;
            var w2 = ScreenToWorld(screen); //where the point is now: move the centre so it is back under the cursor
            CenterX += w.X - w2.X; CenterY += w.Y - w2.Y;
            Invalidate();
            RaiseStatus();
        }

        protected override void OnMouseDown(MouseEventArgs e) { Focus(); if (e.Button == MouseButtons.Left) { dragging = true; dragFrom = e.Location; } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; base.OnMouseUp(e); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging)
            {
                //move the world by what the mouse moved: the point that was under the mouse stays under it
                var a = ScreenToWorld(dragFrom); var b = ScreenToWorld(e.Location);
                CenterX += a.X - b.X; CenterY += a.Y - b.Y;
                dragFrom = e.Location;
                Invalidate();
            }
            RaiseStatus();
            base.OnMouseMove(e);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ZoomAt(e.Location, e.Delta > 0 ? 1.25f : 1f / 1.25f);
            base.OnMouseWheel(e);
        }
        protected override bool IsInputKey(Keys keyData) { return (keyData == Keys.R) || base.IsInputKey(keyData); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.R) Rotate(e.Shift ? -15 : 15);
            base.OnKeyDown(e);
        }

        public virtual string StatusText
        {
            get
            {
                var p = PointToClient(Cursor.Position);
                var w = ScreenToWorld(p);
                return "x " + w.X.ToString("0") + "  y " + w.Y.ToString("0") + "   " + mpp.ToString("0.##") + " m/px   heading " + heading.ToString("0") + "°";
            }
        }

        /// <summary>The view as a picture (what OnPaint draws): handy for tests and for "save as picture".</summary>
        public Bitmap Snapshot()
        {
            var bmp = new Bitmap(Math.Max(1, Width), Math.Max(1, Height));
            using (var g = Graphics.FromImage(bmp)) Draw(g);
            return bmp;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            try { Draw(e.Graphics); }
            catch (Exception ex)
            {
                e.Graphics.Clear(NoDataColour);
                e.Graphics.DrawString("the view could not be drawn: " + ex.Message, Font, Brushes.OrangeRed, 8, 8);
            }
        }

        protected virtual Color BackgroundColour { get { return NoDataColour; } }

        /// <summary>Disposes the pictures the caches let go of. Runs at the start of a paint on the UI thread, when no earlier paint still uses them.</summary>
        protected abstract void ReleaseEvicted();

        private void Draw(Graphics g)
        {
            ReleaseEvicted();
            g.Clear(BackgroundColour);
            if (Model != null) DrawLayers(g);
        }

        protected abstract void DrawLayers(Graphics g);

        /// <summary>The world rectangle that contains what is on screen (turned views included).</summary>
        protected RectangleF VisibleWorld()
        {
            var pts = new[] { new PointF(0, 0), new PointF(Width, 0), new PointF(0, Height), new PointF(Width, Height) }.Select(ScreenToWorld).ToList();
            float x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X), y0 = pts.Min(p => p.Y), y1 = pts.Max(p => p.Y);
            return new RectangleF(x0, y0, x1 - x0, y1 - y0);
        }

        /// <summary>Draws a picture over the world rectangle: its top edge is the rectangle's top (largest Y).</summary>
        protected void DrawWorldImage(Graphics g, Image img, RectangleF world, float alpha = 1f)
        {
            var ul = WorldToScreen(new PointF(world.X, world.Y + world.Height));
            var ur = WorldToScreen(new PointF(world.X + world.Width, world.Y + world.Height));
            var ll = WorldToScreen(new PointF(world.X, world.Y));
            g.InterpolationMode = (mpp > 0.5f) ? InterpolationMode.HighQualityBilinear : InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            if (alpha >= 0.999f)
            {
                using (var ia = new System.Drawing.Imaging.ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY); //no seams at the picture's border
                    g.DrawImage(img, new[] { ul, ur, ll }, new RectangleF(0, 0, img.Width, img.Height), GraphicsUnit.Pixel, ia);
                }
            }
            else
            {
                var cm = new System.Drawing.Imaging.ColorMatrix { Matrix33 = alpha };
                using (var ia = new System.Drawing.Imaging.ImageAttributes())
                {
                    ia.SetColorMatrix(cm);
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(img, new[] { ul, ur, ll }, new RectangleF(0, 0, img.Width, img.Height), GraphicsUnit.Pixel, ia);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && (Model != null)) { Model.Changed -= OnModelChanged; }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// The radar (minimap): the project's raster tiles underneath, the vector tiles (the project's, or the game's when the project has none) on top.
    /// </summary>
    public sealed class RadarCanvas : MapCanvas
    {
        private const float VectorMetersPerPixel = 2f; //vector tiles are drawn once at this resolution and scaled
        private readonly TileCache<Bitmap> raster;
        private readonly TileCache<Bitmap> vector;

        /// <summary>The local bAlwaysDrawBitmap (never written to the file). When false, raster tiles that no vector tile covers are shown dimmed:
        /// that is a guess about what the game does there, not something established.</summary>
        public bool AlwaysDrawBitmap
        {
            get { return always; }
            set { if (always == value) return; always = value; Invalidate(); var h = AlwaysDrawBitmapChanged; if (h != null) h(); }
        }
        private bool always = true;
        private bool haveModelAlways, lastModelAlways;
        public event Action AlwaysDrawBitmapChanged;

        public RadarCanvas()
        {
            raster = new TileCache<Bitmap>(LoadRasterKey, 12);
            vector = new TileCache<Bitmap>(LoadVectorKey, 48);
            raster.Ready += LoadedSomething;
            vector.Ready += LoadedSomething;
        }

        public override bool Loading { get { return !raster.Idle || !vector.Idle; } }

        protected override void OnModelSet() { haveModelAlways = false; Reset(); }
        protected override void OnModelReplaced() { Reset(); }
        private void Reset()
        {
            raster.Clear(); vector.Clear();
            if (Model == null) return;
            //the local choice follows the values of the ymt only when they change (a new ymt), not on every rebuild
            var v = Model.Tunables.AlwaysDrawBitmap;
            if (!haveModelAlways || (v != lastModelAlways)) AlwaysDrawBitmap = v;
            lastModelAlways = v; haveModelAlways = true;
        }

        protected override void ReleaseEvicted()
        {
            foreach (var b in raster.TakeEvicted()) b.Dispose();
            foreach (var b in vector.TakeEvicted()) b.Dispose();
        }

        private Bitmap LoadRasterKey(string key)
        {
            //key: row|col|maxSide
            var p = key.Split('|');
            var set = Model?.Resources; if (set == null) return null;
            string err;
            return MapTiles.LoadRaster(set.Resolve(MapResourceKind.RadarTile, int.Parse(p[0]), int.Parse(p[1])), int.Parse(p[2]), out err);
        }

        private Bitmap LoadVectorKey(string key)
        {
            //key: x|y
            var p = key.Split('|');
            var set = Model?.Resources; var t = Model?.Tunables; if ((set == null) || (t == null)) return null;
            int x = int.Parse(p[0]), y = int.Parse(p[1]);
            string err;
            return MapTiles.RasterizeVector(set.Resolve(MapResourceKind.VectorTile, x, y), MapTiles.VectorTileRect(t, x, y), VectorMetersPerPixel, out err);
        }

        private static int SideFor(float pixelsOnScreen)
        {
            int s = 64;
            while ((s < pixelsOnScreen) && (s < 2048)) s *= 2;
            return s;
        }

        protected override void DrawLayers(Graphics g)
        {
            var set = Model.Resources; var t = Model.Tunables;
            if ((set == null) || (t == null)) return;
            var vis = VisibleWorld();
            GrowCaches(set, t, vis, MapResourceKind.RadarTile, raster);

            if (ShowBitmap)
            {
                float onScreen = t.BitmapTileSizeX / MetersPerPixel;
                int side = SideFor(onScreen);
                for (int row = 0; row < t.BitmapTilesY; row++)
                    for (int col = 0; col < t.BitmapTilesX; col++)
                    {
                        var rect = MapTiles.RadarTileRect(t, row, col);
                        if (!rect.IntersectsWith(vis)) continue;
                        if (set.Resolve(MapResourceKind.RadarTile, row, col).Source == MapSource.Missing) continue;
                        var key = row + "|" + col + "|" + side;
                        Bitmap bmp;
                        if (raster.TryGet(key, out bmp))
                        {
                            float alpha = 1f;
                            if (!AlwaysDrawBitmap && !CoveredByVector(set, t, rect)) alpha = 0.5f;
                            DrawWorldImage(g, bmp, rect, alpha);
                        }
                        else raster.Request(key);
                    }
            }

            if (ShowVector)
            {
                vector.EnsureCapacity(8 * 9 + 2); //the whole grid: fewer and a zoomed-out view would load and evict for ever
                for (int x = 0; x < 8; x++)
                    for (int y = 0; y < 9; y++)
                    {
                        var rect = MapTiles.VectorTileRect(t, x, y);
                        if (!rect.IntersectsWith(vis)) continue;
                        if (set.Resolve(MapResourceKind.VectorTile, x, y).Source == MapSource.Missing) continue;
                        var key = x + "|" + y;
                        Bitmap bmp;
                        if (vector.TryGet(key, out bmp)) DrawWorldImage(g, bmp, rect);
                        else vector.Request(key);
                    }
            }

            var notes = new List<string>();
            if (Model.Resources.All.Count(r => r.Source == MapSource.Project) == 0) notes.Add("no map resources in the project: only the game's tiles");
            notes.Add("RequiredZoom is not simulated");
            if (!AlwaysDrawBitmap) notes.Add("bAlwaysDrawBitmap off (local): raster without vector shown dimmed - a guess");
            using (var br = new SolidBrush(Color.FromArgb(200, 255, 255, 255)))
                g.DrawString(string.Join(" | ", notes), Font, br, 6, Height - Font.Height - 4);
        }

        /// <summary>Makes the cache big enough for the raster tiles on screen (+2), so that painting never asks for a tile it has just evicted.</summary>
        internal static void GrowCaches(MapResourceSet set, MinimapTunables t, RectangleF vis, MapResourceKind kind, TileCache<Bitmap> cache)
        {
            int n = 0;
            for (int row = 0; row < t.BitmapTilesY; row++)
                for (int col = 0; col < t.BitmapTilesX; col++)
                    if (MapTiles.RadarTileRect(t, row, col).IntersectsWith(vis) && (set.Resolve(kind, row, col).Source != MapSource.Missing)) n++;
            cache.EnsureCapacity(n + 2);
        }

        private static bool CoveredByVector(MapResourceSet set, MinimapTunables t, RectangleF raster)
        {
            for (int x = 0; x < 8; x++)
                for (int y = 0; y < 9; y++)
                    if (MapTiles.VectorTileRect(t, x, y).IntersectsWith(raster) && (set.Resolve(MapResourceKind.VectorTile, x, y).Source != MapSource.Missing)) return true;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                raster.Ready -= LoadedSomething; vector.Ready -= LoadedSomething;
                raster.Clear(); vector.Clear();
                foreach (var b in raster.TakeEvicted()) b.Dispose();
                foreach (var b in vector.TakeEvicted()) b.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// The pause-menu map: a sea underlay, the project's (or the game's) minimap_sea tiles over it, and the zoom steps of mapZoomData.meta.
    /// </summary>
    public sealed class PauseCanvas : MapCanvas
    {
        private static readonly Color SeaColour = Color.FromArgb(124, 156, 190); //the sea of the game's pause map (to be matched against minimap_sea_*)
        private readonly TileCache<Bitmap> raster;
        private readonly TileCache<Bitmap> vector;
        private int step;

        public PauseCanvas()
        {
            raster = new TileCache<Bitmap>(LoadRasterKey, 8);
            vector = new TileCache<Bitmap>(LoadVectorKey, 48);
            raster.Ready += LoadedSomething;
            vector.Ready += LoadedSomething;
            MinMetersPerPixel = 0.1f; MaxMetersPerPixel = 128f;
        }

        protected override Color BackgroundColour { get { return SeaColour; } }
        public override bool Loading { get { return !raster.Idle || !vector.Idle; } }
        protected override void OnModelSet() { raster.Clear(); vector.Clear(); }
        protected override void OnModelReplaced() { raster.Clear(); vector.Clear(); }
        protected override void ReleaseEvicted()
        {
            foreach (var b in raster.TakeEvicted()) b.Dispose();
            foreach (var b in vector.TakeEvicted()) b.Dispose();
        }

        /// <summary>Metres per pixel of each zoom step (the first five levels of mapZoomData.meta); null without the file.</summary>
        public IList<float> ZoomSteps
        {
            get
            {
                var z = Model?.Zoom;
                if ((z == null) || (Height <= 0)) return null;
                var scales = z.PauseZooms.ToList();
                if (scales.Count == 0) return null;
                var t = Model.Tunables;
                float fit = (t.BitmapTilesY * t.BitmapTileSizeY) / Math.Max(1, Height); //step 0 shows the whole bitmap area
                return scales.Select(s => fit / Math.Max(0.01f, s / scales[0])).ToList();
            }
        }

        public int ZoomStep
        {
            get { return step; }
            set
            {
                var steps = ZoomSteps; if (steps == null) return;
                step = Math.Max(0, Math.Min(steps.Count - 1, value));
                MetersPerPixel = steps[step];
                RaiseStatus();
            }
        }

        public void StepZoom(int delta) { ZoomStep = step + delta; }

        public IList<string> Notes
        {
            get
            {
                var notes = new List<string>();
                var set = Model?.Resources;
                if ((set == null) || !set.All.Any(r => r.Kind == MapResourceKind.PauseTile)) notes.Add("no pause map tiles (minimap_sea_*.ytd) in the project or the game");
                var steps = ZoomSteps;
                if (steps == null) notes.Add("free zoom: no mapZoomData.meta in the project");
                else
                {
                    bool exact = Math.Abs(MetersPerPixel - steps[Math.Min(step, steps.Count - 1)]) < 0.01f * MetersPerPixel;
                    notes.Add(exact ? "step " + (step + 1) + "/" + steps.Count : "between zoom steps (" + steps.Count + " in mapZoomData.meta)");
                }
                if ((Model?.Tunables != null) && Model.Tunables.DrawVectorSeaPaused) notes.Add("vector layer over the pause map (bDrawVectorSeaPaused)");
                return notes;
            }
        }

        public override string StatusText { get { return base.StatusText + "   " + string.Join(" | ", Notes); } }

        private Bitmap LoadRasterKey(string key)
        {
            var p = key.Split('|');
            var set = Model?.Resources; if (set == null) return null;
            string err;
            return MapTiles.LoadRaster(set.Resolve(MapResourceKind.PauseTile, int.Parse(p[0]), int.Parse(p[1])), int.Parse(p[2]), out err);
        }

        private Bitmap LoadVectorKey(string key)
        {
            var p = key.Split('|');
            var set = Model?.Resources; var t = Model?.Tunables; if ((set == null) || (t == null)) return null;
            int x = int.Parse(p[0]), y = int.Parse(p[1]);
            string err;
            return MapTiles.RasterizeVector(set.Resolve(MapResourceKind.VectorTile, x, y), MapTiles.VectorTileRect(t, x, y), 2f, out err);
        }

        protected override void DrawLayers(Graphics g)
        {
            var set = Model.Resources; var t = Model.Tunables;
            if ((set == null) || (t == null)) return;
            var vis = VisibleWorld();
            RadarCanvas.GrowCaches(set, t, vis, MapResourceKind.PauseTile, raster);
            if (ShowBitmap)
            {
                int side = 64; float onScreen = t.BitmapTileSizeX / MetersPerPixel;
                while ((side < onScreen) && (side < 1024)) side *= 2;
                for (int row = 0; row < t.BitmapTilesY; row++)
                    for (int col = 0; col < t.BitmapTilesX; col++)
                    {
                        var rect = MapTiles.RadarTileRect(t, row, col);
                        if (!rect.IntersectsWith(vis)) continue;
                        if (set.Resolve(MapResourceKind.PauseTile, row, col).Source == MapSource.Missing) continue;
                        var key = row + "|" + col + "|" + side;
                        Bitmap bmp;
                        if (raster.TryGet(key, out bmp)) DrawWorldImage(g, bmp, rect); else raster.Request(key);
                    }
            }
            if (ShowVector && t.DrawVectorSeaPaused)
            {
                vector.EnsureCapacity(8 * 9 + 2);
                for (int x = 0; x < 8; x++)
                    for (int y = 0; y < 9; y++)
                    {
                        var rect = MapTiles.VectorTileRect(t, x, y);
                        if (!rect.IntersectsWith(vis)) continue;
                        if (set.Resolve(MapResourceKind.VectorTile, x, y).Source == MapSource.Missing) continue;
                        var key = x + "|" + y;
                        Bitmap bmp;
                        if (vector.TryGet(key, out bmp)) DrawWorldImage(g, bmp, rect); else vector.Request(key);
                    }
            }
            using (var br = new SolidBrush(Color.FromArgb(220, 20, 20, 20)))
                g.DrawString(string.Join(" | ", Notes), Font, br, 6, Height - Font.Height - 4);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                raster.Ready -= LoadedSomething; vector.Ready -= LoadedSomething;
                raster.Clear(); vector.Clear();
                foreach (var b in raster.TakeEvicted()) b.Dispose();
                foreach (var b in vector.TakeEvicted()) b.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
