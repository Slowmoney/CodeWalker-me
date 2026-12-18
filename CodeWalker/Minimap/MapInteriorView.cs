using CodeWalker.Gfx;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace CodeWalker.Minimap
{
    /// <summary>Plays one floor plan movie, scaled to fit the control (the movie runs on a timer; the game's calls only go to the log).</summary>
    public sealed class MapInteriorView : Control
    {
        private GfxFile file;
        private GfxMovie movie;
        private GfxRenderer renderer;
        private RectangleF fit = RectangleF.Empty;   //what the plan covers, in the movie's own twips: the picture is fitted to it, not to the stage (the plans lie outside 0..stage)
        private readonly Timer timer = new Timer { Interval = 40 };

        public MapInteriorView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(40, 40, 40);
            timer.Tick += (s, e) =>
            {
                try { if (movie != null) { movie.Step(); Invalidate(); } }
                catch (Exception) { timer.Stop(); }
            };
        }

        public GfxMovie Movie { get { return movie; } }

        /// <summary>Starts a movie at the frame of the label (when it has it). Returns the player's output (what the movie asked of the game).</summary>
        public void Play(GfxFile f, string label)
        {
            timer.Stop();
            file = f;
            renderer = (f != null) ? new GfxRenderer(f) : null;
            movie = (f != null) ? new GfxMovie(f, null) : null;
            int frame;
            if ((movie != null) && f.Root.Labels.TryGetValue(label, out frame)) movie.GotoRootFrame(frame);
            fit = (movie != null) ? ContentBounds() : RectangleF.Empty;
            if (movie != null) timer.Start();
            Invalidate();
        }

        /// <summary>Union of everything the main timeline places (every floor, so the picture doesn't jump from floor to floor), in twips.</summary>
        private RectangleF ContentBounds()
        {
            var res = RectangleF.Empty; bool first = true;
            try
            {
                foreach (var item in file.Root.GetDisplayList(movie.Root.Frame))
                {
                    GfxCharacter ch;
                    if (!file.Characters.TryGetValue(item.CharId, out ch)) continue;
                    var b = renderer.GetBounds(ch, 0);
                    if (b.IsEmpty) continue;
                    var pts = new[] { new PointF(b.Left, b.Top), new PointF(b.Right, b.Top), new PointF(b.Left, b.Bottom), new PointF(b.Right, b.Bottom) };
                    using (var m = new Matrix(item.Matrix.A, item.Matrix.B, item.Matrix.C, item.Matrix.D, item.Matrix.Tx, item.Matrix.Ty)) m.TransformPoints(pts);
                    foreach (var q in pts)
                    {
                        if (first) { res = new RectangleF(q.X, q.Y, 0, 0); first = false; }
                        else res = RectangleF.Union(res, new RectangleF(q.X, q.Y, 0, 0));
                    }
                }
            }
            catch (Exception) { }
            return res;
        }

        /// <summary>
        /// Switches one floor on, the way the game does: it sets _alpha of the level_N clip inside "interior" (the movie places them all at alpha 0).
        /// null = every floor. False when the movie has no such level clip (then every floor is off).
        /// </summary>
        public bool ShowFloor(string level)
        {
            if (movie == null) return false;
            var interior = movie.Root.Children.Values.FirstOrDefault(c => string.Equals(c.Name, "interior", StringComparison.OrdinalIgnoreCase));
            if (interior == null) return false;
            bool found = false;
            foreach (var lv in interior.Children.Values)
            {
                if ((lv.Name == null) || !lv.Name.StartsWith("level_", StringComparison.OrdinalIgnoreCase)) continue;
                bool on = (level == null) || string.Equals(lv.Name, level, StringComparison.OrdinalIgnoreCase);
                lv.Alpha = on ? 1f : 0f;
                lv.AlphaSet = true;
                found |= on;
            }
            Invalidate();
            return found;
        }

        public void Stop() { timer.Stop(); movie = null; renderer = null; file = null; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if ((movie == null) || (renderer == null) || (file == null))
            {
                g.DrawString("pick an interior of the list", Font, Brushes.Gray, 8, 8);
                return;
            }
            try
            {
                var r = fit;
                if (r.IsEmpty || (r.Width < 1f) || (r.Height < 1f)) { var st = file.Stage; r = new RectangleF(st.XMin, st.YMin, Math.Max(20, st.Width), Math.Max(20, st.Height)); }
                float scale = Math.Min(Width * 0.94f / r.Width, Height * 0.94f / r.Height);   //pixels per twip
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(Width / 2f, Height / 2f);
                g.ScaleTransform(scale, scale);
                g.TranslateTransform(-(r.Left + r.Width / 2f), -(r.Top + r.Height / 2f));
                renderer.PixelScale = scale;
                renderer.DrawMovie(g, movie);
            }
            catch (Exception ex)
            {
                g.ResetTransform();
                g.DrawString("cannot draw: " + ex.Message, Font, Brushes.OrangeRed, 8, 8);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
