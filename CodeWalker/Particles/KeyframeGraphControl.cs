using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace CodeWalker.ParticleViewer
{
    /// <summary>Shows the keyframes of a particle property as curves (X, Y, Z, W) over 0..1 and lets the user drag, add and delete keys.</summary>
    public class KeyframeGraphControl : UserControl
    {
        public event Action Changed;

        private ComboBox combo = new ComboBox();
        private CheckBox[] chk = new CheckBox[4];
        private Canvas canvas = new Canvas();
        private Label info = new Label();
        private List<ParticleKeyframeProp> props = new List<ParticleKeyframeProp>();

        private static readonly Color[] ChanColors = { Color.FromArgb(240, 90, 90), Color.FromArgb(100, 220, 110), Color.FromArgb(90, 150, 255), Color.FromArgb(230, 200, 80) };
        private static readonly string[] ChanNames = { "X", "Y", "Z", "W" };

        public KeyframeGraphControl()
        {
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 30, WrapContents = false, Padding = new Padding(2, 3, 2, 0) };
            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            combo.Width = 210;
            combo.SelectedIndexChanged += (s, e) => { canvas.Prop = SelectedProp; canvas.Invalidate(); UpdateInfo(); };
            top.Controls.Add(combo);
            for (int i = 0; i < 4; i++)
            {
                int ci = i;
                chk[i] = new CheckBox { Text = ChanNames[i], Checked = true, AutoSize = true, ForeColor = ChanColors[i], Margin = new Padding(8, 3, 0, 0) };
                chk[i].CheckedChanged += (s, e) => { canvas.Visible4[ci] = chk[ci].Checked; canvas.Invalidate(); };
                top.Controls.Add(chk[i]);
            }
            info.Dock = DockStyle.Bottom; info.Height = 34; info.ForeColor = Color.Silver;
            canvas.Dock = DockStyle.Fill;
            canvas.Changed += () => { UpdateInfo(); Changed?.Invoke(); };
            canvas.Hover += (s) => { info.Text = s; };
            Controls.Add(canvas);
            Controls.Add(info);
            Controls.Add(top);
            Color bg = Color.FromArgb(30, 30, 34);
            BackColor = bg;
            top.BackColor = Color.FromArgb(45, 45, 50);
            ForeColor = Color.Gainsboro;
        }

        public ParticleKeyframeProp SelectedProp
        {
            get { return (combo.SelectedIndex >= 0) && (combo.SelectedIndex < props.Count) ? props[combo.SelectedIndex] : null; }
        }

        public void SetProps(IEnumerable<ParticleKeyframeProp> list)
        {
            var keep = SelectedProp?.Name.ToString();
            props = (list ?? new ParticleKeyframeProp[0]).Where(p => p != null).ToList();
            combo.Items.Clear();
            foreach (var p in props)
            {
                int n = p.Values?.data_items?.Length ?? 0;
                combo.Items.Add(p.Name.ToString().Replace("ptxEmitterRule:", "").Replace("ptxCreationDomain:", "creation:").Replace("ptxTargetDomain:", "target:") + "  (" + n + ")");
            }
            int idx = (keep != null) ? props.FindIndex(p => p.Name.ToString() == keep) : -1;
            if ((idx < 0) && (props.Count > 0)) idx = props.FindIndex(p => (p.Values?.data_items?.Length ?? 0) > 0);
            if ((idx < 0) && (props.Count > 0)) idx = 0;
            if (idx >= 0) combo.SelectedIndex = idx;
            canvas.Prop = SelectedProp;
            canvas.Invalidate();
            UpdateInfo();
        }

        private void UpdateInfo()
        {
            var p = SelectedProp;
            if (p == null) { info.Text = "The selected item has no keyframes."; return; }
            info.Text = "Left drag: move a key (time and value)   Right click: add / delete a key.   Time 0..1 = fraction of the particle life (or of the event for emitter properties).";
        }

        private class Canvas : Control
        {
            public ParticleKeyframeProp Prop;
            public bool[] Visible4 = { true, true, true, true };
            public event Action Changed;
            public event Action<string> Hover;

            private ParticleKeyframePropValue drag;
            private int dragChan;
            private float vmin, vmax;
            private const int L = 52, T = 10, R = 12, B = 20;

            public Canvas()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                BackColor = Color.FromArgb(24, 24, 28);
            }

            private Rectangle Plot { get { return new Rectangle(L, T, Math.Max(10, Width - L - R), Math.Max(10, Height - T - B)); } }
            private float X(float t) { var p = Plot; return p.Left + t * p.Width; }
            private float Y(float v) { var p = Plot; return p.Bottom - (v - vmin) / (vmax - vmin) * p.Height; }
            private float T2(float x) { var p = Plot; return Math.Max(0, Math.Min(1, (x - p.Left) / p.Width)); }
            private float V2(float y) { var p = Plot; return vmin + (p.Bottom - y) / p.Height * (vmax - vmin); }

            private void FitRange()
            {
                float lo = float.MaxValue, hi = float.MinValue;
                var vals = Prop?.Values?.data_items;
                if (vals != null)
                    foreach (var v in vals)
                        for (int c = 0; c < 4; c++)
                        {
                            if (!Visible4[c]) continue;
                            float f = Comp(v.KeyframeValue, c);
                            lo = Math.Min(lo, f); hi = Math.Max(hi, f);
                        }
                if (lo > hi) { lo = 0; hi = 1; }
                if (hi - lo < 1e-4f) { lo -= 0.5f; hi += 0.5f; }
                float pad = (hi - lo) * 0.1f;
                vmin = lo - pad; vmax = hi + pad;
            }

            private static float Comp(Vector4 v, int c) { return c == 0 ? v.X : c == 1 ? v.Y : c == 2 ? v.Z : v.W; }
            private static Vector4 SetComp(Vector4 v, int c, float f) { if (c == 0) v.X = f; else if (c == 1) v.Y = f; else if (c == 2) v.Z = f; else v.W = f; return v; }

            protected override void OnPaint(PaintEventArgs pe)
            {
                var g = pe.Graphics;
                g.Clear(BackColor);
                var vals = Prop?.Values?.data_items;
                if ((vals == null) || (vals.Length == 0))
                {
                    g.DrawString("No keys. Right click to add one.", Font, Brushes.Gray, 10, 10);
                    return;
                }
                if (drag == null) FitRange();
                var plot = Plot;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var gp = new Pen(Color.FromArgb(40, 255, 255, 255)))
                {
                    for (int i = 0; i <= 10; i++)
                    {
                        float x = X(i / 10.0f);
                        g.DrawLine(gp, x, plot.Top, x, plot.Bottom);
                        if ((i % 2) == 0) g.DrawString((i / 10.0f).ToString("0.0"), Font, Brushes.Gray, x - 8, plot.Bottom + 3);
                    }
                    for (int i = 0; i <= 4; i++)
                    {
                        float v = vmin + (vmax - vmin) * i / 4.0f;
                        float y = Y(v);
                        g.DrawLine(gp, plot.Left, y, plot.Right, y);
                        g.DrawString(v.ToString("0.###"), Font, Brushes.Gray, 2, y - 7);
                    }
                }
                var sorted = vals.OrderBy(v => v.KeyframeTime.X).ToArray();
                for (int c = 0; c < 4; c++)
                {
                    if (!Visible4[c]) continue;
                    var pts = new List<PointF>();
                    pts.Add(new PointF(X(0), Y(Comp(sorted[0].KeyframeValue, c))));
                    foreach (var v in sorted) pts.Add(new PointF(X(v.KeyframeTime.X), Y(Comp(v.KeyframeValue, c))));
                    pts.Add(new PointF(X(1), Y(Comp(sorted[sorted.Length - 1].KeyframeValue, c))));
                    using (var pen = new Pen(ChanColors[c], 1.6f))
                    {
                        if (pts.Count > 1) g.DrawLines(pen, pts.ToArray());
                    }
                    using (var br = new SolidBrush(ChanColors[c]))
                        foreach (var v in sorted)
                        {
                            float x = X(v.KeyframeTime.X), y = Y(Comp(v.KeyframeValue, c));
                            g.FillEllipse(br, x - 4, y - 4, 8, 8);
                            if (v == drag && dragChan == c) g.DrawEllipse(Pens.White, x - 6, y - 6, 12, 12);
                        }
                }
            }

            private bool HitTest(Point pt, out ParticleKeyframePropValue found, out int chan)
            {
                found = null; chan = 0;
                var vals = Prop?.Values?.data_items;
                if (vals == null) return false;
                float best = 10 * 10;
                foreach (var v in vals)
                    for (int c = 0; c < 4; c++)
                    {
                        if (!Visible4[c]) continue;
                        float dx = X(v.KeyframeTime.X) - pt.X, dy = Y(Comp(v.KeyframeValue, c)) - pt.Y;
                        float d = dx * dx + dy * dy;
                        if (d < best) { best = d; found = v; chan = c; }
                    }
                return found != null;
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (Prop == null) return;
                if (e.Button == MouseButtons.Left)
                {
                    if (HitTest(e.Location, out var f, out var c)) { drag = f; dragChan = c; Capture = true; Invalidate(); }
                }
                else if (e.Button == MouseButtons.Right)
                {
                    HitTest(e.Location, out var f, out var c);
                    var menu = new ContextMenuStrip();
                    float t = T2(e.X);
                    menu.Items.Add("Add key here", null, (s, a) => AddKey(t));
                    if (f != null) menu.Items.Add("Delete this key", null, (s, a) => DeleteKey(f));
                    menu.Show(this, e.Location);
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (drag != null)
                {
                    var tm = drag.KeyframeTime; tm.X = T2(e.X); drag.KeyframeTime = tm;
                    drag.KeyframeValue = SetComp(drag.KeyframeValue, dragChan, V2(e.Y));
                    Invalidate();
                    Hover?.Invoke(ChanNames[dragChan] + " = " + Comp(drag.KeyframeValue, dragChan).ToString("0.####") + "   t = " + drag.KeyframeTime.X.ToString("0.###"));
                    Changed?.Invoke();
                }
                else if (Prop != null)
                {
                    if (HitTest(e.Location, out var f, out var c))
                        Hover?.Invoke(ChanNames[c] + " = " + Comp(f.KeyframeValue, c).ToString("0.####") + "   t = " + f.KeyframeTime.X.ToString("0.###"));
                }
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (drag != null)
                {
                    //keep the keys sorted by time: the simulation (and the game) expect that
                    var arr = Prop.Values.data_items;
                    Array.Sort(arr, (a, b) => a.KeyframeTime.X.CompareTo(b.KeyframeTime.X));
                    drag = null; Capture = false;
                    Invalidate();
                    Changed?.Invoke();
                }
            }

            private void AddKey(float t)
            {
                var vals = Prop.Values;
                var list = (vals.data_items ?? new ParticleKeyframePropValue[0]).ToList();
                var kv = new ParticleKeyframePropValue();
                kv.KeyframeTime = new Vector4(t, 0, 0, 0);
                kv.KeyframeValue = Kf.Sample(Prop, t, Vector4.Zero);
                list.Add(kv);
                list.Sort((a, b) => a.KeyframeTime.X.CompareTo(b.KeyframeTime.X));
                vals.data_items = list.ToArray();
                Invalidate();
                Changed?.Invoke();
            }

            private void DeleteKey(ParticleKeyframePropValue k)
            {
                var list = Prop.Values.data_items.ToList();
                if (list.Count <= 1) return; //a property needs at least one key
                list.Remove(k);
                Prop.Values.data_items = list.ToArray();
                Invalidate();
                Changed?.Invoke();
            }
        }
    }
}
