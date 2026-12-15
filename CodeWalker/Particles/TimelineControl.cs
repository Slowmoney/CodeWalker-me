using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CodeWalker.ParticleViewer
{
    /// <summary>A video editor style timeline: a ruler, one track per event of the effect (with mute / solo) and a draggable playhead.</summary>
    public class TimelineControl : Control
    {
        public ParticleSimulation Sim { get; set; }
        public float Time { get { return time; } set { time = value; Invalidate(); } }
        public SimEvent SelectedEvent { get { return selected; } set { selected = value; Invalidate(); } }

        public event Action<float> TimeChanged;       //the user scrubbed
        public event Action<SimEvent> TrackSelected;
        public event Action MuteChanged;

        private const int HeaderW = 260;
        private const int RulerH = 24;
        private const int RowH = 22;
        private float time;
        private SimEvent selected;
        private bool scrubbing;
        private int scroll;

        private static readonly Color[] Palette = new[]
        {
            Color.FromArgb(86, 156, 214), Color.FromArgb(206, 145, 120), Color.FromArgb(106, 190, 120), Color.FromArgb(220, 190, 90),
            Color.FromArgb(180, 130, 210), Color.FromArgb(90, 190, 190), Color.FromArgb(220, 120, 150), Color.FromArgb(160, 160, 160),
        };

        public TimelineControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(30, 30, 34);
            ForeColor = Color.Gainsboro;
            MinimumSize = new Size(100, 80);
        }

        private float Length { get { return (Sim != null) ? Math.Max(0.1f, Sim.TimelineLength) : 1.0f; } }
        private float TimeToX(float t) { return HeaderW + t / Length * Math.Max(1, Width - HeaderW - 8); }
        private float XToTime(float x) { return Math.Max(0, Math.Min(Length, (x - HeaderW) / Math.Max(1, Width - HeaderW - 8) * Length)); }

        private static float Nice(float raw)
        {
            float p = (float)Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1e-4f, raw))));
            float f = raw / p;
            return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 5 ? 5 : 10) * p;
        }

        protected override void OnPaint(PaintEventArgs pe)
        {
            var g = pe.Graphics;
            g.Clear(BackColor);
            if (Sim == null) return;
            g.SmoothingMode = SmoothingMode.None;
            float len = Length;

            using (var rulerBr = new SolidBrush(Color.FromArgb(40, 40, 46)))
                g.FillRectangle(rulerBr, 0, 0, Width, RulerH);

            //grid + ruler
            float step = Nice(len / Math.Max(2, (Width - HeaderW) / 90.0f));
            using (var gridPen = new Pen(Color.FromArgb(48, 255, 255, 255)))
            using (var tickPen = new Pen(Color.FromArgb(150, 255, 255, 255)))
            {
                for (float t = 0; t <= len + 1e-4f; t += step)
                {
                    float x = TimeToX(t);
                    g.DrawLine(gridPen, x, RulerH, x, Height);
                    g.DrawLine(tickPen, x, RulerH - 6, x, RulerH);
                    g.DrawString(t.ToString("0.##") + "s", Font, Brushes.Gainsboro, x + 2, 3);
                }
            }
            if (!(Sim.Loop || Sim.Infinite) && (Sim.LoopCount >= 1))
            {
                //where the emitting part of the effect ends and the tail begins
                float xe = TimeToX(Sim.Duration * Math.Max(1, Sim.LoopCount));
                using (var br = new SolidBrush(Color.FromArgb(28, 255, 255, 255)))
                    g.FillRectangle(br, xe, RulerH, Width - xe, Height - RulerH);
            }
            if (Sim.LoopCount > 1 && !(Sim.Loop || Sim.Infinite))
            {
                using (var pen = new Pen(Color.FromArgb(120, 255, 200, 0)) { DashStyle = DashStyle.Dash })
                    for (int i = 1; i < Sim.LoopCount; i++) g.DrawLine(pen, TimeToX(i * Sim.Duration), RulerH, TimeToX(i * Sim.Duration), Height);
            }

            //tracks
            var clip = g.Clip;
            int y = RulerH - scroll;
            for (int i = 0; i < Sim.Events.Count; i++, y += RowH)
            {
                var ev = Sim.Events[i];
                if ((y + RowH < RulerH) || (y > Height)) continue;
                var col = Palette[i % Palette.Length];
                bool sel = (ev == selected);
                using (var br = new SolidBrush(sel ? Color.FromArgb(60, 255, 255, 255) : Color.FromArgb((i & 1) == 0 ? 14 : 0, 255, 255, 255)))
                    g.FillRectangle(br, 0, y, Width, RowH);

                float xs = TimeToX(ev.Start), xe = Math.Max(xs + 3, TimeToX(ev.End));
                float life = 0;
                var lp = ParticleSimulation.EmitterProp(ev.Emitter, "particleLife")?.Values?.data_items;
                if (lp != null) foreach (var v in lp) life = Math.Max(life, Math.Max(v.KeyframeValue.X, v.KeyframeValue.Y));
                bool dim = ev.Muted || (AnySolo() && !ev.Solo);
                var c = dim ? Color.FromArgb(70, 120, 120, 120) : col;
                if (life > 0 && !Sim.Loop && !Sim.Infinite)
                {
                    float xl = TimeToX(Math.Min(Length, ev.End + life));
                    using (var br = new SolidBrush(Color.FromArgb(dim ? 20 : 45, c)))
                        g.FillRectangle(br, xe, y + 7, Math.Max(0, xl - xe), RowH - 14);
                }
                using (var br = new SolidBrush(Color.FromArgb(dim ? 90 : 220, c)))
                    g.FillRectangle(br, xs, y + 3, xe - xs, RowH - 6);
                using (var pen = new Pen(sel ? Color.White : Color.FromArgb(120, 0, 0, 0)))
                    g.DrawRectangle(pen, xs, y + 3, xe - xs, RowH - 7);

                //header
                using (var br = new SolidBrush(Color.FromArgb(36, 36, 42)))
                    g.FillRectangle(br, 0, y, HeaderW, RowH);
                var mr = MuteRect(y); var sr = SoloRect(y);
                using (var br = new SolidBrush(ev.Muted ? Color.FromArgb(210, 80, 80) : Color.FromArgb(70, 70, 78)))
                    g.FillRectangle(br, mr);
                using (var br = new SolidBrush(ev.Solo ? Color.FromArgb(220, 190, 60) : Color.FromArgb(70, 70, 78)))
                    g.FillRectangle(br, sr);
                g.DrawString("M", Font, Brushes.White, mr.X + 3, mr.Y + 1);
                g.DrawString("S", Font, ev.Solo ? Brushes.Black : Brushes.White, sr.X + 3, sr.Y + 1);
                using (var br = new SolidBrush(col)) g.FillRectangle(br, 44, y + 6, 4, RowH - 12);
                var name = ev.Name;
                var rc = new RectangleF(52, y + 3, HeaderW - 56, RowH - 4);
                using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    g.DrawString(name, Font, dim ? Brushes.Gray : Brushes.Gainsboro, rc, sf);
            }

            using (var pen = new Pen(Color.FromArgb(70, 70, 78)))
                g.DrawLine(pen, HeaderW, 0, HeaderW, Height);
            g.DrawString(Sim.Particles.Count + " particles", Font, Brushes.Silver, 6, 4);

            //playhead
            float px = TimeToX(Math.Min(time, Length));
            using (var pen = new Pen(Color.FromArgb(235, 70, 70), 2))
                g.DrawLine(pen, px, 0, px, Height);
            using (var br = new SolidBrush(Color.FromArgb(235, 70, 70)))
                g.FillPolygon(br, new[] { new PointF(px - 6, 0), new PointF(px + 6, 0), new PointF(px, 10) });
            var label = time.ToString("0.00") + "s";
            var sz = g.MeasureString(label, Font);
            float lx = Math.Min(Width - sz.Width - 2, px + 8);
            g.FillRectangle(Brushes.Black, lx, RulerH + 1, sz.Width, sz.Height);
            g.DrawString(label, Font, Brushes.White, lx, RulerH + 1);
        }

        private bool AnySolo()
        {
            foreach (var e in Sim.Events) if (e.Solo) return true;
            return false;
        }

        private Rectangle MuteRect(int y) { return new Rectangle(4, y + 4, 16, RowH - 8); }
        private Rectangle SoloRect(int y) { return new Rectangle(23, y + 4, 16, RowH - 8); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (Sim == null) return;
            if (e.X >= HeaderW || e.Y < RulerH)
            {
                if (e.Y >= RulerH && e.X >= HeaderW)
                {
                    int row = (e.Y - RulerH + scroll) / RowH;
                    if ((row >= 0) && (row < Sim.Events.Count)) { selected = Sim.Events[row]; TrackSelected?.Invoke(selected); }
                }
                scrubbing = true;
                SetTimeFromMouse(e.X);
                return;
            }
            int r = (e.Y - RulerH + scroll) / RowH;
            if ((r < 0) || (r >= Sim.Events.Count)) return;
            var ev = Sim.Events[r];
            int y = RulerH - scroll + r * RowH;
            if (MuteRect(y).Contains(e.Location)) { ev.Muted = !ev.Muted; MuteChanged?.Invoke(); }
            else if (SoloRect(y).Contains(e.Location)) { ev.Solo = !ev.Solo; MuteChanged?.Invoke(); }
            else { selected = ev; TrackSelected?.Invoke(ev); }
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (scrubbing) SetTimeFromMouse(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            scrubbing = false;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (Sim == null) return;
            int max = Math.Max(0, Sim.Events.Count * RowH - (Height - RulerH));
            scroll = Math.Max(0, Math.Min(max, scroll - e.Delta / 4));
            Invalidate();
        }

        private void SetTimeFromMouse(int x)
        {
            time = XToTime(x);
            TimeChanged?.Invoke(time);
            Invalidate();
        }
    }
}
