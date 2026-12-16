using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace CodeWalker.Gfx
{
    //Draws GFX/SWF content with GDI+. All coordinates handed to the Graphics are in twips (1/20 px); the caller sets the base transform.
    public class GfxRenderer
    {
        public GfxFile File;
        public bool AnimateNested = true;   //nested clips follow the main timeline frame (looping) instead of staying on their first frame
        public bool ShowTextBoxes = true;
        public float PixelScale = 1f;       //screen pixels per twip, used to keep hairlines visible
        public string LastStats;
        public Color GlyphColor = Color.FromArgb(235, 235, 235);   //what a font is drawn in
        private const string SampleText = "The quick brown fox jumps over the lazy dog 0123456789  Съешь ещё этих мягких булок";

        private int drawn;
        private const int MaxDepth = 24;
        private const int MaxItems = 200000;

        public GfxRenderer(GfxFile file) { File = file; }

        public void DrawStage(Graphics g, int frame)
        {
            drawn = 0;
            DrawTimeline(g, File.Root, frame, null, 0);
            LastStats = drawn + " objects drawn";
        }

        //draws a running movie: every clip at its own frame, hidden clips left out, alpha applied
        public void DrawMovie(Graphics g, GfxMovie movie)
        {
            drawn = 0;
            DrawTimeline(g, movie.Root.Timeline, movie.Root.Frame, null, 0, movie.Root);
            LastStats = drawn + " objects drawn";
        }

        public void DrawCharacter(Graphics g, ushort id, int frame)
        {
            drawn = 0;
            GfxCharacter ch;
            if (File.Characters.TryGetValue(id, out ch)) DrawChar(g, ch, frame, null, 0);
            LastStats = drawn + " objects drawn";
        }

        private void DrawTimeline(Graphics g, GfxTimeline tl, int frame, GfxCxForm cx, int depth, GfxClip clip = null)
        {
            if (depth > MaxDepth) return;
            var list = tl.GetDisplayList(frame);
            Region savedClip = null;
            int clipUntil = -1;
            foreach (var item in list)
            {
                if (drawn > MaxItems) break;
                if ((clipUntil >= 0) && (item.Depth > clipUntil))
                {
                    g.Clip = savedClip; savedClip.Dispose(); savedClip = null; clipUntil = -1;
                }
                GfxCharacter ch;
                if (!File.Characters.TryGetValue(item.CharId, out ch)) continue;
                GfxClip inst = null;
                if (clip != null) clip.Children.TryGetValue(item.Depth, out inst);

                if (item.ClipDepth >= 0)
                {
                    //this object is a mask for everything up to ClipDepth
                    using (var path = new GraphicsPath())
                    {
                        CollectPaths(ch, (inst != null) ? inst.Frame : frame, item.Matrix, path, 0);
                        if (path.PointCount > 0)
                        {
                            if (savedClip == null) savedClip = g.Clip.Clone();
                            using (var rg = new Region(path)) g.IntersectClip(rg);
                            clipUntil = item.ClipDepth;
                        }
                    }
                    continue;
                }

                if ((inst != null) && !inst.Visible) continue;
                var state = g.Save();
                try
                {
                    using (var m = ToMatrix(item.Matrix)) g.MultiplyTransform(m);
                    var own = item.Cx;
                    if ((inst != null) && inst.AlphaSet) { own = own.Clone(); own.AM = inst.Alpha; }   //_alpha set by a script replaces the placed one
                    var icx = own.IsIdentity ? cx : own.Concat(cx);
                    int cf = frame;
                    DrawChar(g, ch, cf, icx, depth, inst);
                }
                finally { g.Restore(state); }
            }
            if (savedClip != null) { g.Clip = savedClip; savedClip.Dispose(); }
            if (clip != null)
            {
                //clips the script attached (attachMovie) are on top of what the timeline placed
                foreach (var kv in clip.Children)
                {
                    var dc = kv.Value;
                    GfxCharacter dch;
                    if (!dc.Dynamic || !dc.Visible || !File.Characters.TryGetValue(dc.CharId, out dch)) continue;
                    GfxCxForm dcx = cx;
                    if (dc.Alpha != 1f) { dcx = new GfxCxForm { AM = dc.Alpha }; if (cx != null) dcx = dcx.Concat(cx); }
                    DrawChar(g, dch, dc.Frame, dcx, depth, dc);
                }
            }
        }

        private static Matrix ToMatrix(GfxMatrix m)
        {
            return new Matrix(m.A, m.B, m.C, m.D, m.Tx, m.Ty);
        }

        private void DrawChar(Graphics g, GfxCharacter ch, int frame, GfxCxForm cx, int depth, GfxClip inst = null)
        {
            drawn++;
            var shape = ch as GfxShape;
            if (shape != null) { DrawShape(g, shape, cx); return; }
            var sprite = ch as GfxSprite;
            if (sprite != null)
            {
                if (inst != null) { DrawTimeline(g, sprite.Timeline, inst.Frame, cx, depth + 1, inst); return; }
                int f = AnimateNested ? (frame % sprite.Timeline.FrameCount) : 0;
                DrawTimeline(g, sprite.Timeline, f, cx, depth + 1);
                return;
            }
            var imp = ch as GfxImport;
            if (imp != null) { DrawImportPlaceholder(g, imp); return; }
            var font = ch as GfxFont;
            if (font != null) { DrawFontSheet(g, font); return; }
            var et = ch as GfxEditText;
            if ((et != null) && ShowTextBoxes) { DrawTextBox(g, et, cx); return; }
            var bmp = ch as GfxBitmap;
            if (bmp != null) { DrawBitmap(g, bmp); return; }
        }

        private void DrawGlyph(Graphics g, GfxGlyph gl, float ox, float oy, float scale, GfxCxForm cx)
        {
            var st = g.Save();
            try
            {
                g.TranslateTransform(ox, oy);
                g.ScaleTransform(scale, scale);
                DrawShape(g, gl.Shape, cx);
            }
            finally { g.Restore(st); }
        }

        //a font: a line of sample text, then every glyph in a grid with its character code
        private void DrawFontSheet(Graphics g, GfxFont font)
        {
            const int cols = 16;
            const float cell = 1400f;
            float s = 48f * 20f / font.EmSquare;   //48 px per em
            var cx = new GfxCxForm { RM = 0, GM = 0, BM = 0, RA = GlyphColor.R, GA = GlyphColor.G, BA = GlyphColor.B };
            float x = 200;
            foreach (var c in SampleText)
            {
                GfxGlyph gl;
                if (!font.ByCode.TryGetValue(c, out gl)) { x += 48f * 20f * 0.3f; continue; }
                drawn++;
                DrawGlyph(g, gl, x, 1000, s, cx);
                x += (gl.Advance > 0 ? gl.Advance : font.EmSquare * 0.5f) * s;
            }
            using (var br = new SolidBrush(Color.FromArgb(150, GlyphColor)))
            using (var lf = new Font("Segoe UI", 170f, FontStyle.Regular, GraphicsUnit.World))
            {
                for (int i = 0; i < font.Glyphs.Count; i++)
                {
                    float cx0 = (i % cols) * cell, cy0 = (i / cols + 2) * cell;
                    var gl = font.Glyphs[i];
                    drawn++;
                    DrawGlyph(g, gl, cx0 + 200, cy0 + 1000, s, cx);
                    g.DrawString(gl.Code.ToString("X4"), lf, br, cx0 + 100, cy0 + 1090);
                }
            }
        }

        private void DrawTextBox(Graphics g, GfxEditText et, GfxCxForm cx)
        {
            var r = new RectangleF(et.Bounds.XMin, et.Bounds.YMin, et.Bounds.Width, et.Bounds.Height);
            var col = Color.FromArgb(160, 100, 160, 255);
            using (var pen = new Pen(col, Math.Max(1f / PixelScale, 10f)) { DashStyle = DashStyle.Dash })
                g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
            var text = !string.IsNullOrEmpty(et.InitialText) ? et.InitialText : et.Variable;
            if (!string.IsNullOrEmpty(text))
            {
                var c = cx != null ? cx.Apply(et.Color) : et.Color;
                using (var br = new SolidBrush(Color.FromArgb(c.A, c.R, c.G, c.B)))
                using (var font = new Font("Segoe UI", Math.Max(20f, et.FontHeight), FontStyle.Regular, GraphicsUnit.World))
                {
                    var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                    g.DrawString(text, font, br, r, sf);
                }
            }
        }

        //the real picture is in another file: mark where it goes
        private void DrawImportPlaceholder(Graphics g, GfxImport imp)
        {
            var r = new RectangleF(0, 0, 800, 800);
            using (var pen = new Pen(Color.FromArgb(200, 180, 120, 255), Math.Max(1f / PixelScale, 10f)) { DashStyle = DashStyle.Dash })
            {
                g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                g.DrawLine(pen, r.Left, r.Top, r.Right, r.Bottom);
                g.DrawLine(pen, r.Right, r.Top, r.Left, r.Bottom);
            }
            if (!string.IsNullOrEmpty(imp.Name))
                using (var br = new SolidBrush(Color.FromArgb(220, 180, 120, 255)))
                using (var font = new Font("Segoe UI", 160f, FontStyle.Regular, GraphicsUnit.World))
                    g.DrawString(imp.Name, font, br, r.Left, r.Bottom + 20);
        }

        private void DrawBitmap(Graphics g, GfxBitmap bmp)
        {
            var img = GetImage(bmp);
            if (img == null)
            {
                var r = new RectangleF(0, 0, Math.Max(20, bmp.Width) * 20f, Math.Max(20, bmp.Height) * 20f);
                using (var pen = new Pen(Color.FromArgb(180, 255, 120, 0), Math.Max(1f / PixelScale, 10f)))
                {
                    g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                    g.DrawLine(pen, r.Left, r.Top, r.Right, r.Bottom);
                    g.DrawLine(pen, r.Right, r.Top, r.Left, r.Bottom);
                }
                return;
            }
            g.DrawImage(img, 0, 0, img.Width * 20f, img.Height * 20f);
        }

        public Bitmap GetImage(GfxBitmap bmp)
        {
            var cached = bmp.Cache as Bitmap;
            if (cached != null) return cached;
            try
            {
                Bitmap res = null;
                if (bmp.Kind == 1)
                {
                    var d = bmp.Data;
                    int off = 0;
                    if ((d.Length > 4) && (d[0] == 0xFF) && (d[1] == 0xD9) && (d[2] == 0xFF) && (d[3] == 0xD8)) off = 4;
                    using (var ms = new MemoryStream(d, off, d.Length - off))
                    using (var tmp = new Bitmap(ms))
                    {
                        res = new Bitmap(tmp.Width, tmp.Height, PixelFormat.Format32bppArgb);
                        using (var gg = Graphics.FromImage(res)) gg.DrawImage(tmp, 0, 0, tmp.Width, tmp.Height);
                    }
                    if (bmp.AlphaData != null)
                    {
                        for (int y = 0; y < res.Height; y++)
                            for (int x = 0; x < res.Width; x++)
                            {
                                int i = y * res.Width + x;
                                if (i >= bmp.AlphaData.Length) break;
                                var c = res.GetPixel(x, y);
                                res.SetPixel(x, y, Color.FromArgb(bmp.AlphaData[i], c.R, c.G, c.B));
                            }
                    }
                }
                else if (bmp.Kind == 2)
                {
                    res = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format32bppArgb);
                    var d = bmp.Data;
                    bool alpha = bmp.TagType == 36;
                    if (bmp.LosslessFormat == 5)
                    {
                        for (int y = 0; y < bmp.Height; y++)
                            for (int x = 0; x < bmp.Width; x++)
                            {
                                int i = (y * bmp.Width + x) * 4;
                                if (i + 3 >= d.Length) break;
                                int a = alpha ? d[i] : 255;
                                int r = d[i + 1], gg = d[i + 2], b = d[i + 3];
                                if (alpha && (a > 0) && (a < 255)) { r = Math.Min(255, r * 255 / a); gg = Math.Min(255, gg * 255 / a); b = Math.Min(255, b * 255 / a); } //premultiplied
                                res.SetPixel(x, y, Color.FromArgb(a, r, gg, b));
                            }
                    }
                    else if (bmp.LosslessFormat == 3)
                    {
                        int n = 0;
                        // colour table size is not kept; derive from the data length
                        int stride = (bmp.Width + 3) & ~3;
                        int pal = alpha ? 4 : 3;
                        n = d.Length - stride * bmp.Height;
                        n = n / pal;
                        for (int y = 0; y < bmp.Height; y++)
                            for (int x = 0; x < bmp.Width; x++)
                            {
                                int idx = d[n * pal + y * stride + x];
                                if (idx >= n) continue;
                                int o = idx * pal;
                                int a = alpha ? d[o + 3] : 255;
                                res.SetPixel(x, y, Color.FromArgb(a, d[o], d[o + 1], d[o + 2]));
                            }
                    }
                }
                bmp.Cache = res;
                return res;
            }
            catch { return null; }
        }

        //---------------------------------------------------------------- shapes

        private class ShapeCache
        {
            public List<KeyValuePair<int, GraphicsPath>> Fills = new List<KeyValuePair<int, GraphicsPath>>();
            public List<KeyValuePair<int, GraphicsPath>> Lines = new List<KeyValuePair<int, GraphicsPath>>();
            public GraphicsPath All = new GraphicsPath(FillMode.Alternate);
        }

        private ShapeCache GetCache(GfxShape shape)
        {
            var c = shape.Cache as ShapeCache;
            if (c != null) return c;
            c = new ShapeCache();
            foreach (var kv in shape.FillEdges)
            {
                var p = BuildFillPath(kv.Value);
                c.Fills.Add(new KeyValuePair<int, GraphicsPath>(kv.Key, p));
                if (p.PointCount > 0) c.All.AddPath(p, false);
            }
            c.Fills.Sort((a, b) => a.Key.CompareTo(b.Key));
            foreach (var kv in shape.LineEdges)
            {
                c.Lines.Add(new KeyValuePair<int, GraphicsPath>(kv.Key, BuildLinePath(kv.Value)));
            }
            c.Lines.Sort((a, b) => a.Key.CompareTo(b.Key));
            shape.Cache = c;
            return c;
        }

        private static long Key(int x, int y) { return ((long)x << 32) ^ (uint)y; }

        private static void AddSegment(GraphicsPath p, GfxEdge e, ref float cx, ref float cy)
        {
            if (e.Curve)
            {
                //quadratic -> cubic
                float x0 = e.X0, y0 = e.Y0, qx = e.Cx, qy = e.Cy, x1 = e.X1, y1 = e.Y1;
                p.AddBezier(x0, y0, x0 + 2f / 3f * (qx - x0), y0 + 2f / 3f * (qy - y0), x1 + 2f / 3f * (qx - x1), y1 + 2f / 3f * (qy - y1), x1, y1);
            }
            else
            {
                p.AddLine(e.X0, e.Y0, e.X1, e.Y1);
            }
            cx = e.X1; cy = e.Y1;
        }

        //joins the edges of one fill style into closed outlines
        private static GraphicsPath BuildFillPath(List<GfxEdge> edges)
        {
            var path = new GraphicsPath(FillMode.Alternate);
            var byStart = new Dictionary<long, List<int>>();
            for (int i = 0; i < edges.Count; i++)
            {
                List<int> l;
                var k = Key(edges[i].X0, edges[i].Y0);
                if (!byStart.TryGetValue(k, out l)) { l = new List<int>(); byStart[k] = l; }
                l.Add(i);
            }
            var used = new bool[edges.Count];
            for (int i = 0; i < edges.Count; i++)
            {
                if (used[i]) continue;
                path.StartFigure();
                int cur = i;
                int sx = edges[i].X0, sy = edges[i].Y0;
                float px = sx, py = sy;
                while (true)
                {
                    used[cur] = true;
                    AddSegment(path, edges[cur], ref px, ref py);
                    if ((edges[cur].X1 == sx) && (edges[cur].Y1 == sy)) break;
                    List<int> next;
                    int found = -1;
                    if (byStart.TryGetValue(Key(edges[cur].X1, edges[cur].Y1), out next))
                    {
                        foreach (var n in next) if (!used[n]) { found = n; break; }
                    }
                    if (found < 0) break;
                    cur = found;
                }
                path.CloseFigure();
            }
            return path;
        }

        private static GraphicsPath BuildLinePath(List<GfxEdge> edges)
        {
            var path = new GraphicsPath();
            int ex = int.MinValue, ey = int.MinValue;
            float px = 0, py = 0;
            foreach (var e in edges)
            {
                if ((e.X0 != ex) || (e.Y0 != ey)) path.StartFigure();
                AddSegment(path, e, ref px, ref py);
                ex = e.X1; ey = e.Y1;
            }
            return path;
        }

        private static Color ToColor(GfxColor c, GfxCxForm cx)
        {
            if (cx != null) c = cx.Apply(c);
            return Color.FromArgb(c.A, c.R, c.G, c.B);
        }

        private Brush MakeBrush(GfxFillStyle fs, GfxCxForm cx, RectangleF bounds)
        {
            switch (fs.Type)
            {
                case 0: return new SolidBrush(ToColor(fs.Color, cx));
                case 0x10:
                case 0x12:
                case 0x13:
                    {
                        if (fs.Stops.Count == 0) return new SolidBrush(Color.Gray);
                        var stops = fs.Stops;
                        var colors = new Color[stops.Count];
                        var pos = new float[stops.Count];
                        for (int i = 0; i < stops.Count; i++) { colors[i] = ToColor(stops[i].Color, cx); pos[i] = stops[i].Ratio / 255f; }
                        if (stops.Count == 1) return new SolidBrush(colors[0]);
                        //blend positions must start at 0 and end at 1
                        var cl = new List<Color>(colors); var pl = new List<float>(pos);
                        if (pl[0] > 0) { pl.Insert(0, 0); cl.Insert(0, cl[0]); }
                        if (pl[pl.Count - 1] < 1) { pl.Add(1); cl.Add(cl[cl.Count - 1]); }
                        var m = fs.Matrix ?? new GfxMatrix();
                        if (fs.Type == 0x10)
                        {
                            var lb = new LinearGradientBrush(new PointF(-16384, 0), new PointF(16384, 0), cl[0], cl[cl.Count - 1]);
                            lb.InterpolationColors = new ColorBlend { Colors = cl.ToArray(), Positions = pl.ToArray() };
                            lb.WrapMode = WrapMode.TileFlipXY;
                            using (var mm = ToMatrix(m)) lb.MultiplyTransform(mm);
                            return lb;
                        }
                        else
                        {
                            var gp = new GraphicsPath();
                            gp.AddEllipse(-16384, -16384, 32768, 32768);
                            var pb = new PathGradientBrush(gp);
                            pb.CenterPoint = new PointF(0, 0);
                            pb.SurroundColors = new[] { cl[cl.Count - 1] };
                            cl.Reverse(); pl.Reverse();
                            for (int i = 0; i < pl.Count; i++) pl[i] = 1f - pl[i];
                            pb.InterpolationColors = new ColorBlend { Colors = cl.ToArray(), Positions = pl.ToArray() };
                            using (var mm = ToMatrix(m)) pb.MultiplyTransform(mm);
                            return pb;
                        }
                    }
                default:
                    {
                        GfxCharacter ch;
                        if (File.Characters.TryGetValue(fs.BitmapId, out ch) && (ch is GfxBitmap))
                        {
                            var img = GetImage((GfxBitmap)ch);
                            if (img != null)
                            {
                                var tb = new TextureBrush(img, ((fs.Type & 1) != 0) ? WrapMode.Clamp : WrapMode.Tile);
                                if (fs.Matrix != null) using (var mm = ToMatrix(fs.Matrix)) tb.MultiplyTransform(mm);
                                return tb;
                            }
                        }
                        return new SolidBrush(Color.FromArgb(128, 255, 0, 255));
                    }
            }
        }

        private void DrawShape(Graphics g, GfxShape shape, GfxCxForm cx)
        {
            var c = GetCache(shape);
            foreach (var kv in c.Fills)
            {
                if ((kv.Key < 0) || (kv.Key >= shape.Fills.Count)) continue;
                if (kv.Value.PointCount == 0) continue;
                using (var br = MakeBrush(shape.Fills[kv.Key], cx, kv.Value.GetBounds()))
                    g.FillPath(br, kv.Value);
            }
            foreach (var kv in c.Lines)
            {
                if ((kv.Key < 0) || (kv.Key >= shape.Lines.Count)) continue;
                if (kv.Value.PointCount == 0) continue;
                var ls = shape.Lines[kv.Key];
                float w = Math.Max(ls.Width, 1f / PixelScale); //hairlines stay visible
                using (var pen = new Pen(ToColor(ls.Color, cx), w) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawPath(pen, kv.Value);
            }
        }

        //adds the filled outline of a character (for masks), transformed by m
        private void CollectPaths(GfxCharacter ch, int frame, GfxMatrix m, GraphicsPath dest, int depth)
        {
            if (depth > 8) return;
            var shape = ch as GfxShape;
            if (shape != null)
            {
                var c = GetCache(shape);
                if (c.All.PointCount == 0) return;
                using (var p = (GraphicsPath)c.All.Clone())
                using (var mm = ToMatrix(m))
                {
                    p.Transform(mm);
                    dest.AddPath(p, false);
                }
                return;
            }
            var sprite = ch as GfxSprite;
            if (sprite != null)
            {
                foreach (var item in sprite.Timeline.GetDisplayList(AnimateNested ? frame % sprite.Timeline.FrameCount : 0))
                {
                    GfxCharacter child;
                    if (item.ClipDepth >= 0) continue;
                    if (!File.Characters.TryGetValue(item.CharId, out child)) continue;
                    var cm = Concat(item.Matrix, m);
                    CollectPaths(child, frame, cm, dest, depth + 1);
                }
            }
        }

        //a applied first, then b
        private static GfxMatrix Concat(GfxMatrix a, GfxMatrix b)
        {
            return new GfxMatrix
            {
                A = a.A * b.A + a.B * b.C,
                B = a.A * b.B + a.B * b.D,
                C = a.C * b.A + a.D * b.C,
                D = a.C * b.B + a.D * b.D,
                Tx = a.Tx * b.A + a.Ty * b.C + b.Tx,
                Ty = a.Tx * b.B + a.Ty * b.D + b.Ty
            };
        }

        //approximate bounds of a character in its own coordinates (twips)
        public RectangleF GetBounds(GfxCharacter ch, int frame, int depth = 0)
        {
            if (ch.HasBounds) return new RectangleF(ch.Bounds.XMin, ch.Bounds.YMin, ch.Bounds.Width, ch.Bounds.Height);
            var sprite = ch as GfxSprite;
            if ((sprite == null) || (depth > 6)) return RectangleF.Empty;
            RectangleF res = RectangleF.Empty; bool first = true;
            foreach (var item in sprite.Timeline.GetDisplayList(frame))
            {
                GfxCharacter child;
                if (!File.Characters.TryGetValue(item.CharId, out child)) continue;
                var b = GetBounds(child, frame, depth + 1);
                if (b.IsEmpty) continue;
                var pts = new[] { new PointF(b.Left, b.Top), new PointF(b.Right, b.Top), new PointF(b.Left, b.Bottom), new PointF(b.Right, b.Bottom) };
                using (var mm = ToMatrix(item.Matrix)) mm.TransformPoints(pts);
                foreach (var p in pts)
                {
                    if (first) { res = new RectangleF(p.X, p.Y, 0, 0); first = false; }
                    else res = RectangleF.Union(res, new RectangleF(p.X, p.Y, 0, 0));
                }
            }
            return res;
        }
    }
}
