using CodeWalker.GameFiles;
using CodeWalker.Utils;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace CodeWalker.ParticleViewer
{
    /// <summary>
    /// Draws a particle simulation with the CPU: camera facing sprites with the texture of their rule, blended normally or additively.
    /// No GPU needed, so it can be rendered anywhere (also in tests). Refraction (distortion) sprites are only approximated.
    /// </summary>
    public class ParticleSoftRenderer
    {
        public float Yaw = 35.0f;       //degrees
        public float Pitch = 18.0f;     //degrees
        public float Distance = 8.0f;
        public Vector3 Target = new Vector3(0, 0, 1);
        public float FovDegrees = 50.0f;
        public bool ShowGrid = true;
        public bool ShowRefraction = true;
        /// <summary>Sprites smaller than this many pixels (half size) are drawn at this size, so tiny particles stay findable. 0 = off.</summary>
        public float MinSpritePx = 0.0f;
        /// <summary>Multiplier for the alpha of every sprite (the real values are often very faint).</summary>
        public float AlphaBoost = 1.0f;
        public Color Background = Color.FromArgb(34, 36, 44);

        /// <summary>Texture atlas layout (columns, rows) per particle rule when the guess isn't right.</summary>
        public Dictionary<ParticleRule, Point> AtlasOverride = new Dictionary<ParticleRule, Point>();

        public int LastSpriteCount;

        private YptFile ypt;
        private Dictionary<uint, Texture> textures = new Dictionary<uint, Texture>();
        private Dictionary<Texture, TexData> texCache = new Dictionary<Texture, TexData>();
        private static readonly uint DiffuseHash = JenkHash.GenHash("diffusetex2");

        private class TexData
        {
            public int[][] Mips;
            public int[] W;
            public int[] H;
        }

        private struct Sprite
        {
            public float Depth;
            public float Cx, Cy;       //screen centre
            public float Ux, Uy, Hw;   //unit axis u and half width
            public float Vx, Vy, Hh;   //unit axis v and half height
            public int X0, X1, Y0, Y1; //bounding box
            public int[] Texels; public int TexW, TexH; //the mip being sampled
            public int CellX, CellY, CellW, CellH;      //frame cell inside the mip
            public float R, G, B, A;
            public bool Additive;
        }

        public ParticleSoftRenderer(YptFile ypt)
        {
            SetYpt(ypt);
        }

        public void SetYpt(YptFile y)
        {
            ypt = y;
            textures.Clear();
            texCache.Clear();
            var tx = y?.PtfxList?.TextureDictionary?.Textures?.data_items;
            if (tx != null) foreach (var t in tx) if (t != null) textures[t.NameHash] = t;
        }

        public Texture GetRuleTexture(ParticleRule rule)
        {
            var svs = rule?.ShaderVars?.data_items;
            if (svs == null) return null;
            ParticleShaderVarTexture first = null;
            foreach (var sv in svs)
            {
                var tv = sv as ParticleShaderVarTexture;
                if (tv == null) continue;
                if (first == null) first = tv;
                if (tv.Name == DiffuseHash) { first = tv; break; }
            }
            if (first == null) return null;
            if (first.Texture != null) return first.Texture;
            textures.TryGetValue(first.TextureNameHash, out var t);
            if (t == null) textures.TryGetValue(JenkHash.GenHash(first.TextureName?.ToString() ?? ""), out t);
            return t;
        }

        /// <summary>Columns and rows of the frames in the texture of a rule: a guess from the number of frames the rule uses (unless overridden).</summary>
        public Point GetAtlas(SimEvent e)
        {
            if ((e.Rule != null) && AtlasOverride.TryGetValue(e.Rule, out var o)) return o;
            int frames = e.FrameCount;
            if (frames <= 1) return new Point(1, 1);
            int n = (int)Math.Ceiling(Math.Sqrt(frames));
            return new Point(n, n);
        }

        private TexData GetTexData(Texture t)
        {
            if (texCache.TryGetValue(t, out var td)) return td;
            td = new TexData();
            int levels = Math.Max(1, (int)t.Levels);
            var mips = new List<int[]>();
            var ws = new List<int>();
            var hs = new List<int>();
            try
            {
                for (int m = 0; m < levels; m++)
                {
                    var px = DDSIO.GetPixels(t, m);
                    int w = Math.Max(1, t.Width >> m), h = Math.Max(1, t.Height >> m);
                    if ((px == null) || (px.Length < w * h * 4)) break;
                    var ints = new int[w * h];
                    Buffer.BlockCopy(px, 0, ints, 0, w * h * 4);
                    mips.Add(ints); ws.Add(w); hs.Add(h);
                }
            }
            catch { }
            td.Mips = mips.ToArray(); td.W = ws.ToArray(); td.H = hs.ToArray();
            texCache[t] = td;
            return td;
        }

        /// <summary>A texture of the ypt as a bitmap (for previews).</summary>
        public static Bitmap TextureToBitmap(Texture t, int mip = 0)
        {
            try
            {
                var px = DDSIO.GetPixels(t, mip);
                int w = Math.Max(1, t.Width >> mip), h = Math.Max(1, t.Height >> mip);
                if ((px == null) || (px.Length < w * h * 4)) return null;
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                Marshal.Copy(px, 0, bd.Scan0, w * h * 4);
                bmp.UnlockBits(bd);
                return bmp;
            }
            catch { return null; }
        }

        //camera
        public void Orbit(float dx, float dy)
        {
            Yaw += dx * 0.4f;
            Pitch = Math.Max(-89, Math.Min(89, Pitch + dy * 0.4f));
        }
        public void Zoom(float factor)
        {
            Distance = Math.Max(0.2f, Math.Min(500.0f, Distance * factor));
        }
        public void Pan(float dx, float dy, int viewHeight)
        {
            GetBasis(out var eye, out var r, out var u, out var f);
            float k = Distance * 2.0f * (float)Math.Tan(FovDegrees * 0.5 * Math.PI / 180.0) / Math.Max(1, viewHeight);
            Target += (-r * dx + u * dy) * k;
        }
        public void ResetCamera()
        {
            Yaw = 35; Pitch = 18; Distance = 8; Target = new Vector3(0, 0, 1);
        }
        /// <summary>Puts the camera at a distance from where most of the particles fit (stray fast ones are ignored).</summary>
        public void Frame(ParticleSimulation sim)
        {
            int n = sim.Particles.Count;
            if (n == 0) { ResetCamera(); return; }
            var c = Vector3.Zero;
            foreach (var p in sim.Particles) c += p.Pos;
            c /= n;
            var dist = new List<float>(n);
            foreach (var p in sim.Particles) dist.Add((p.Pos - c).Length());
            dist.Sort();
            float r = dist[(int)(dist.Count * 0.85f)];
            Target = c;
            Distance = Math.Max(3.0f, Math.Min(60.0f, Math.Max(1.0f, r) * 2.8f));
        }

        private void GetBasis(out Vector3 eye, out Vector3 right, out Vector3 up, out Vector3 fwd)
        {
            float y = Yaw * (float)Math.PI / 180.0f, p = Pitch * (float)Math.PI / 180.0f;
            var dir = new Vector3((float)(Math.Cos(p) * Math.Sin(y)), (float)(-Math.Cos(p) * Math.Cos(y)), (float)Math.Sin(p));
            eye = Target + dir * Distance;
            fwd = MathCompat.Normalize(Target - eye);
            right = MathCompat.Normalize(Vector3.Cross(fwd, Vector3.UnitZ));
            up = Vector3.Cross(right, fwd);
        }

        private bool Project(Vector3 p, Vector3 eye, Vector3 r, Vector3 u, Vector3 f, float k, float cx, float cy, out float sx, out float sy, out float depth)
        {
            var d = p - eye;
            depth = MathCompat.Dot(d, f);
            sx = sy = 0;
            if (depth < 0.05f) return false;
            sx = cx + MathCompat.Dot(d, r) / depth * k;
            sy = cy - MathCompat.Dot(d, u) / depth * k;
            return true;
        }

        public Bitmap Render(ParticleSimulation sim, int width, int height)
        {
            width = Math.Max(16, width); height = Math.Max(16, height);
            var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            GetBasis(out var eye, out var right, out var up, out var fwd);
            float k = (height * 0.5f) / (float)Math.Tan(FovDegrees * 0.5 * Math.PI / 180.0);
            float cx = width * 0.5f, cy = height * 0.5f;

            using (var g = Graphics.FromImage(bmp))
            {
                using (var br = new LinearGradientBrush(new Rectangle(0, 0, width, height), Color.FromArgb(Math.Min(255, Background.R + 18), Math.Min(255, Background.G + 18), Math.Min(255, Background.B + 22)), Background, 90.0f))
                    g.FillRectangle(br, 0, 0, width, height);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (ShowGrid) DrawGrid(g, eye, right, up, fwd, k, cx, cy);
            }

            //sprites
            var sprites = new List<Sprite>(sim.Particles.Count);
            foreach (var p in sim.Particles)
            {
                var e = p.Event;
                if ((e.Rule == null) || ((e.Sprite != null) && (e.Sprite.DisableDraw != 0))) continue;
                if ((p.Colour.W <= 0.002f) || (p.Width <= 0) || (p.Height <= 0)) continue;
                bool refract = (e.Rule.IsRefract != 0);
                if (refract && !ShowRefraction) continue;
                if (!Project(p.Pos, eye, right, up, fwd, k, cx, cy, out float sx, out float sy, out float depth)) continue;

                float hw = p.Width * 0.5f * k / depth, hh = p.Height * 0.5f * k / depth;
                if (MinSpritePx > 0) { hw = Math.Max(hw, MinSpritePx); hh = Math.Max(hh, MinSpritePx); }
                if ((hw < 0.3f) && (hh < 0.3f)) continue;
                float a = p.Angle * (float)Math.PI / 180.0f;
                float ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
                var s = new Sprite();
                s.Depth = depth; s.Cx = sx; s.Cy = sy;
                s.Ux = ca; s.Uy = -sa; s.Hw = Math.Max(hw, 0.5f);
                s.Vx = sa; s.Vy = ca; s.Hh = Math.Max(hh, 0.5f);
                float ex = Math.Abs(s.Ux) * s.Hw + Math.Abs(s.Vx) * s.Hh, ey = Math.Abs(s.Uy) * s.Hw + Math.Abs(s.Vy) * s.Hh;
                s.X0 = (int)Math.Floor(sx - ex); s.X1 = (int)Math.Ceiling(sx + ex);
                s.Y0 = (int)Math.Floor(sy - ey); s.Y1 = (int)Math.Ceiling(sy + ey);
                if ((s.X1 < 0) || (s.Y1 < 0) || (s.X0 >= width) || (s.Y0 >= height)) continue;
                if (((s.X1 - s.X0) > width * 4) || ((s.Y1 - s.Y0) > height * 4)) continue;

                var tex = GetRuleTexture(e.Rule);
                var td = (tex != null) ? GetTexData(tex) : null;
                var atlas = GetAtlas(e);
                if ((td != null) && (td.Mips.Length > 0))
                {
                    float cellPx = (float)td.W[0] / atlas.X;
                    float want = Math.Max(s.Hw, s.Hh) * 2.0f;
                    int level = (want > 0.5f) ? (int)Math.Floor(Math.Log(Math.Max(1.0f, cellPx / want), 2)) : td.Mips.Length - 1;
                    level = Math.Max(0, Math.Min(td.Mips.Length - 1, level));
                    int cols = Math.Max(1, atlas.X), rows = Math.Max(1, atlas.Y);
                    //a small mip can be smaller than the atlas grid: its cells would be 1 px wide but start beyond the end of the row
                    while ((level > 0) && ((td.W[level] < cols) || (td.H[level] < rows))) level--;
                    s.Texels = td.Mips[level]; s.TexW = td.W[level]; s.TexH = td.H[level];
                    if ((s.TexW < cols) || (s.TexH < rows) || (s.Texels == null) || (s.Texels.Length < s.TexW * s.TexH)) s.Texels = null; //unusable: drawn untextured
                    float frf = p.Frame;
                    int fr = (float.IsNaN(frf) || float.IsInfinity(frf)) ? 0 : (int)frf;
                    int cell = fr % (cols * rows);
                    if (cell < 0) cell += cols * rows; //negative frames wrap around instead of indexing before the texture
                    s.CellW = Math.Max(1, s.TexW / cols); s.CellH = Math.Max(1, s.TexH / rows);
                    s.CellX = (cell % cols) * s.CellW; s.CellY = (cell / cols) * s.CellH;
                }
                s.R = p.Colour.X; s.G = p.Colour.Y; s.B = p.Colour.Z; s.A = Math.Min(1.0f, p.Colour.W * AlphaBoost);
                s.Additive = e.IsAdditive;
                if (refract) { s.A *= 0.3f; }
                sprites.Add(s);
            }
            sprites.Sort((a, b) => b.Depth.CompareTo(a.Depth)); //far to near
            LastSpriteCount = sprites.Count;

            if (sprites.Count > 0)
            {
                var bd = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
                try
                {
                    var buf = new int[width * height];
                    Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                    int band = 24;
                    int bands = (height + band - 1) / band;
                    var arr = sprites.ToArray();
                    Parallel.For(0, bands, bi =>
                    {
                        int y0 = bi * band, y1 = Math.Min(height, y0 + band);
                        for (int i = 0; i < arr.Length; i++)
                        {
                            if ((arr[i].Y1 < y0) || (arr[i].Y0 >= y1)) continue;
                            DrawSprite(ref arr[i], buf, width, height, y0, y1);
                        }
                    });
                    Marshal.Copy(buf, 0, bd.Scan0, buf.Length);
                }
                finally { bmp.UnlockBits(bd); }
            }
            return bmp;
        }

        private static void DrawSprite(ref Sprite s, int[] buf, int width, int height, int bandY0, int bandY1)
        {
            int ys = Math.Max(s.Y0, bandY0), ye = Math.Min(s.Y1, bandY1 - 1);
            int xs = Math.Max(s.X0, 0), xe = Math.Min(s.X1, width - 1);
            float invHw = 1.0f / s.Hw, invHh = 1.0f / s.Hh;
            for (int y = ys; y <= ye; y++)
            {
                float dy = y + 0.5f - s.Cy;
                int row = y * width;
                for (int x = xs; x <= xe; x++)
                {
                    float dx = x + 0.5f - s.Cx;
                    float u = (dx * s.Ux + dy * s.Uy) * invHw;
                    float v = (dx * s.Vx + dy * s.Vy) * invHh;
                    if ((u < -1) || (u > 1) || (v < -1) || (v > 1)) continue;
                    float tr = 1, tg = 1, tb = 1, ta = 1;
                    if (s.Texels != null)
                    {
                        float fu = (u + 1) * 0.5f * s.CellW - 0.5f, fv = (v + 1) * 0.5f * s.CellH - 0.5f;
                        int x0 = (int)Math.Floor(fu), y0 = (int)Math.Floor(fv);
                        float tx = fu - x0, ty = fv - y0;
                        int x1 = Math.Min(x0 + 1, s.CellW - 1), y1 = Math.Min(y0 + 1, s.CellH - 1);
                        x0 = Math.Max(Math.Min(x0, s.CellW - 1), 0); y0 = Math.Max(Math.Min(y0, s.CellH - 1), 0);
                        x1 = Math.Max(x1, 0); y1 = Math.Max(y1, 0);
                        int c00 = s.Texels[(s.CellY + y0) * s.TexW + s.CellX + x0];
                        int c10 = s.Texels[(s.CellY + y0) * s.TexW + s.CellX + x1];
                        int c01 = s.Texels[(s.CellY + y1) * s.TexW + s.CellX + x0];
                        int c11 = s.Texels[(s.CellY + y1) * s.TexW + s.CellX + x1];
                        float w00 = (1 - tx) * (1 - ty), w10 = tx * (1 - ty), w01 = (1 - tx) * ty, w11 = tx * ty;
                        tb = (((c00 & 255) * w00 + (c10 & 255) * w10 + (c01 & 255) * w01 + (c11 & 255) * w11)) / 255.0f;
                        tg = ((((c00 >> 8) & 255) * w00 + ((c10 >> 8) & 255) * w10 + ((c01 >> 8) & 255) * w01 + ((c11 >> 8) & 255) * w11)) / 255.0f;
                        tr = ((((c00 >> 16) & 255) * w00 + ((c10 >> 16) & 255) * w10 + ((c01 >> 16) & 255) * w01 + ((c11 >> 16) & 255) * w11)) / 255.0f;
                        ta = ((((c00 >> 24) & 255) * w00 + ((c10 >> 24) & 255) * w10 + ((c01 >> 24) & 255) * w01 + ((c11 >> 24) & 255) * w11)) / 255.0f;
                    }
                    float a = ta * s.A;
                    if (a <= 0.003f) continue;
                    if (a > 1) a = 1;
                    float sr = tr * s.R, sg = tg * s.G, sb = tb * s.B;
                    int dst = buf[row + x];
                    float dr = (dst >> 16) & 255, dg = (dst >> 8) & 255, db = dst & 255;
                    float nr, ng, nb;
                    if (s.Additive)
                    {
                        nr = dr + sr * a * 255.0f; ng = dg + sg * a * 255.0f; nb = db + sb * a * 255.0f;
                    }
                    else
                    {
                        float ia = 1 - a;
                        nr = sr * a * 255.0f + dr * ia; ng = sg * a * 255.0f + dg * ia; nb = sb * a * 255.0f + db * ia;
                    }
                    int ir = nr > 255 ? 255 : (int)nr, ig = ng > 255 ? 255 : (int)ng, ib = nb > 255 ? 255 : (int)nb;
                    buf[row + x] = unchecked((int)0xFF000000) | (ir << 16) | (ig << 8) | ib;
                }
            }
        }

        private void DrawGrid(Graphics g, Vector3 eye, Vector3 r, Vector3 u, Vector3 f, float k, float cx, float cy)
        {
            using (var pen = new Pen(Color.FromArgb(46, 255, 255, 255), 1.0f))
            using (var penMajor = new Pen(Color.FromArgb(90, 255, 255, 255), 1.0f))
            {
                int half = 10;
                for (int i = -half; i <= half; i++)
                {
                    var pn = (i == 0) ? penMajor : pen;
                    DrawLine(g, pn, new Vector3(i, -half, 0), new Vector3(i, half, 0), eye, r, u, f, k, cx, cy);
                    DrawLine(g, pn, new Vector3(-half, i, 0), new Vector3(half, i, 0), eye, r, u, f, k, cx, cy);
                }
            }
            using (var px = new Pen(Color.FromArgb(200, 230, 70, 70), 2.0f))
            using (var py = new Pen(Color.FromArgb(200, 80, 200, 80), 2.0f))
            using (var pz = new Pen(Color.FromArgb(200, 80, 130, 240), 2.0f))
            {
                DrawLine(g, px, Vector3.Zero, new Vector3(1.5f, 0, 0), eye, r, u, f, k, cx, cy);
                DrawLine(g, py, Vector3.Zero, new Vector3(0, 1.5f, 0), eye, r, u, f, k, cx, cy);
                DrawLine(g, pz, Vector3.Zero, new Vector3(0, 0, 1.5f), eye, r, u, f, k, cx, cy);
            }
        }

        private void DrawLine(Graphics g, Pen pen, Vector3 a, Vector3 b, Vector3 eye, Vector3 r, Vector3 u, Vector3 f, float k, float cx, float cy)
        {
            //clip against the near plane
            float da = MathCompat.Dot(a - eye, f), db = MathCompat.Dot(b - eye, f);
            const float near = 0.1f;
            if ((da < near) && (db < near)) return;
            if (da < near) a = a + (b - a) * ((near - da) / (db - da));
            else if (db < near) b = a + (b - a) * ((near - da) / (db - da));
            if (!Project(a, eye, r, u, f, k, cx, cy, out float x0, out float y0, out _)) return;
            if (!Project(b, eye, r, u, f, k, cx, cy, out float x1, out float y1, out _)) return;
            if ((Math.Abs(x0) > 20000) || (Math.Abs(y0) > 20000) || (Math.Abs(x1) > 20000) || (Math.Abs(y1) > 20000)) return;
            g.DrawLine(pen, x0, y0, x1, y1);
        }
    }
}
