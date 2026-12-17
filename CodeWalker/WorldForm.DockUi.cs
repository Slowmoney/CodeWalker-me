using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace CodeWalker
{
    //The parts the side docks are built from (same look as the interface mock-up): tab strip, collapsible sections with label + value rows,
    //a tab control that shows only its page (the page border and tab row clipped away), and the skin that turns the old controls dark.

    internal static class DockUi
    {
        public static Color Strip { get { return TopBarTheme.MenuBar; } }      //tab row, behind the tabs
        public static Color Body { get { return TopBarTheme.ToolBar; } }       //panel body, active tab
        public static Color Input { get { return TopBarTheme.Input; } }        //text boxes, lists
        public static Color Button { get { return TopBarTheme.Button; } }
        public static Color Text { get { return TopBarTheme.Text; } }
        public static Color Muted { get { return TopBarTheme.Muted; } }
        public static Color Line { get { return TopBarTheme.Line; } }
        public static Color Accent { get { return TopBarTheme.Accent; } }
        public static Color ReadOnlyText { get { return TopBarTheme.ReadOnlyText; } } //read-only property names/values in a PropertyGrid: dimmer than Text, still readable

        public static Font UiFont { get { return new Font("Segoe UI", 9f); } }

        /// <summary>Turns a control and everything inside it dark. Custom-drawn dock parts and controls tagged "keep" are left alone.</summary>
        public static void Skin(Control root)
        {
            foreach (Control c in root.Controls)
            {
                SkinOne(c);
                if (c is DockTabs || c is SectionHeader) continue;
                Skin(c);
            }
        }

        private static void SkinOne(Control c)
        {
            if ((c.Tag as string) == "keep") return;
            var pg = c as PropertyGrid;
            if (pg != null)
            {
                pg.BackColor = Body; pg.ViewBackColor = Input; pg.ViewForeColor = Text; pg.ViewBorderColor = Line;
                pg.LineColor = Line; pg.CategoryForeColor = Muted; pg.CategorySplitterColor = Line;
                pg.HelpBackColor = Body; pg.HelpForeColor = Muted; pg.HelpBorderColor = Line;
                pg.CommandsBackColor = Body; pg.CommandsForeColor = Text; pg.CommandsBorderColor = Line;
                pg.DisabledItemForeColor = ReadOnlyText; pg.SelectedItemWithFocusBackColor = TopBarTheme.AccentDim;
                pg.SelectedItemWithFocusForeColor = Text;
                return;
            }
            var tv = c as TreeView;
            if (tv != null) { tv.BackColor = Input; tv.ForeColor = Text; tv.LineColor = Line; tv.BorderStyle = BorderStyle.None; return; }
            var lv = c as ListView;
            if (lv != null) { lv.BackColor = Input; lv.ForeColor = Text; lv.BorderStyle = BorderStyle.None; return; }
            var lb = c as ListBox;
            if (lb != null) { lb.BackColor = Input; lb.ForeColor = Text; lb.BorderStyle = BorderStyle.None; return; }
            var tb = c as TextBoxBase;
            if (tb != null) { tb.BackColor = Input; tb.ForeColor = Text; tb.BorderStyle = BorderStyle.FixedSingle; return; }
            var cb = c as ComboBox;
            if (cb != null) { cb.FlatStyle = FlatStyle.Flat; cb.BackColor = Input; cb.ForeColor = Text; return; }
            var nud = c as NumericUpDown;
            if (nud != null) { nud.BackColor = Input; nud.ForeColor = Text; nud.BorderStyle = BorderStyle.FixedSingle; return; }
            var chk = c as CheckBox;
            if (chk != null)
            {
                chk.AutoSize = true; chk.FlatStyle = FlatStyle.Flat; chk.BackColor = Body; chk.ForeColor = Text;
                chk.FlatAppearance.BorderColor = Muted; chk.FlatAppearance.CheckedBackColor = TopBarTheme.AccentDim;
                chk.FlatAppearance.MouseOverBackColor = TopBarTheme.Hover; chk.FlatAppearance.MouseDownBackColor = TopBarTheme.Pressed;
                return;
            }
            var btn = c as Button;
            if (btn != null)
            {
                btn.FlatStyle = FlatStyle.Flat; btn.UseVisualStyleBackColor = false; btn.BackColor = Button; btn.ForeColor = Text;
                btn.FlatAppearance.BorderColor = Line; btn.FlatAppearance.MouseOverBackColor = TopBarTheme.Hover; btn.FlatAppearance.MouseDownBackColor = TopBarTheme.Pressed;
                return;
            }
            var lbl = c as Label;
            if (lbl != null) { lbl.BackColor = Color.Transparent; if ((lbl.Tag as string) != "caption") lbl.ForeColor = Text; return; }
            if (c is TrackBar) { c.BackColor = Body; return; }
            var page = c as TabPage;
            if (page != null) { page.UseVisualStyleBackColor = false; page.BackColor = Body; page.ForeColor = Text; return; }
            if (c is SplitContainer) { c.BackColor = Line; return; }
            if (c is Panel || c is GroupBox || c is TabControl || c is TableLayoutPanel || c is FlowLayoutPanel) { c.BackColor = Body; c.ForeColor = Text; }
        }

        public static Label Caption(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Muted, BackColor = Color.Transparent, Tag = "caption", Anchor = AnchorStyles.Left, Margin = new Padding(8, 6, 4, 6) };
        }
    }

    /// <summary>The tab row of a dock: icon + title, the active tab lit with an accent line on top.</summary>
    internal class DockTabs : Control
    {
        private readonly List<string> titles = new List<string>();
        private readonly List<string> icons = new List<string>();
        private int selected = -1, hot = -1;
        public event EventHandler SelectedChanged;
        private readonly ToolTip tip = new ToolTip();

        public DockTabs()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 30;
            Dock = DockStyle.Top;
            Font = DockUi.UiFont;
            BackColor = DockUi.Strip;
        }

        public int Selected
        {
            get { return selected; }
            set
            {
                if (value == selected) return;
                selected = value;
                Invalidate();
                var h = SelectedChanged; if (h != null) h(this, EventArgs.Empty);
            }
        }

        public int Count { get { return titles.Count; } }

        public void SetItems(IList<string> t, IList<string> ic)
        {
            titles.Clear(); icons.Clear();
            titles.AddRange(t);
            for (int i = 0; i < t.Count; i++) icons.Add(ic != null && i < ic.Count ? ic[i] : null);
            if (selected >= titles.Count) selected = titles.Count - 1;
            Invalidate();
        }

        private int FullWidth(int k)
        {
            return 22 + TextRenderer.MeasureText(titles[k], Font, new Size(int.MaxValue, 100), TextFormatFlags.NoPrefix).Width + (icons[k] != null ? 20 : 0);
        }

        private bool IconOnly(int k)
        {
            if (icons[k] == null || k == selected) return false;
            int total = 0;
            for (int j = 0; j < titles.Count; j++) total += FullWidth(j);
            return total > Width; //no room for every title: the tabs that aren't open shrink to their icon
        }

        private Rectangle TabRect(int i)
        {
            int x = 0;
            for (int k = 0; k <= i; k++)
            {
                int w = IconOnly(k) ? 38 : FullWidth(k);
                if (k == i) return new Rectangle(x, 0, w, Height);
                x += w;
            }
            return Rectangle.Empty;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(DockUi.Strip);
            for (int i = 0; i < titles.Count; i++)
            {
                var r = TabRect(i);
                bool act = i == selected;
                if (act || i == hot)
                    using (var b = new SolidBrush(act ? DockUi.Body : TopBarTheme.Hover)) g.FillRectangle(b, r);
                if (act) using (var b = new SolidBrush(DockUi.Accent)) g.FillRectangle(b, r.X, 0, r.Width, 2);
                var col = act ? DockUi.Text : DockUi.Muted;
                int tx = r.X + 11;
                bool iconOnly = IconOnly(i);
                if (icons[i] != null)
                {
                    var img = LineIcons.Get(icons[i], 16, col);
                    if (img != null) g.DrawImage(img, r.X + 10, (Height - 16) / 2 + 1);
                    tx += 20;
                }
                if (!iconOnly)
                TextRenderer.DrawText(g, titles[i], Font, new Rectangle(tx, 0, r.Width, Height), col, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                using (var p = new Pen(DockUi.Line)) g.DrawLine(p, r.Right - 1, 0, r.Right - 1, Height);
            }
            using (var p = new Pen(DockUi.Line)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
        }

        private int HitTest(Point pt)
        {
            for (int i = 0; i < titles.Count; i++) if (TabRect(i).Contains(pt)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var h = HitTest(e.Location);
            if (h != hot) { hot = h; Invalidate(); tip.SetToolTip(this, h >= 0 && IconOnly(h) ? titles[h] : ""); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { var h = HitTest(e.Location); if (h >= 0) Selected = h; base.OnMouseDown(e); }
    }

    /// <summary>Title row of a collapsible section: chevron, icon, title. Click folds the body.</summary>
    internal class SectionHeader : Control
    {
        private readonly string title, icon;
        public bool Open;
        private bool hot;
        public event EventHandler Toggled;

        public SectionHeader(string title, string icon, bool open)
        {
            this.title = title; this.icon = icon; Open = open;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 28; Font = DockUi.UiFont; Cursor = Cursors.Hand; Margin = new Padding(0);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(hot ? TopBarTheme.Hover : DockUi.Strip);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(DockUi.Muted, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (Open) g.DrawLines(p, new[] { new PointF(9, 11), new PointF(13, 15), new PointF(17, 11) });
                else g.DrawLines(p, new[] { new PointF(11, 9), new PointF(15, 13), new PointF(11, 17) });
            }
            int tx = 26;
            if (icon != null)
            {
                var img = LineIcons.Get(icon, 16, DockUi.Muted);
                if (img != null) g.DrawImage(img, 24, 6);
                tx = 46;
            }
            TextRenderer.DrawText(g, title, new Font(Font, FontStyle.Bold), new Rectangle(tx, 0, Width - tx, Height), DockUi.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            using (var p = new Pen(DockUi.Line)) { g.DrawLine(p, 0, 0, Width, 0); g.DrawLine(p, 0, Height - 1, Width, Height - 1); }
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Open = !Open; Invalidate(); var h = Toggled; if (h != null) h(this, EventArgs.Empty); base.OnMouseDown(e); }
        public void SetOpen(bool open) { if (Open == open) return; Open = open; Invalidate(); var h = Toggled; if (h != null) h(this, EventArgs.Empty); }
    }

    /// <summary>One section: a header and a two column table of rows (caption | control). The old controls are moved into the rows as they are, so their handlers keep working.</summary>
    internal class Section
    {
        public readonly SectionHeader Header;
        public readonly TableLayoutPanel Body;
        private int row;

        public Section(string title, string icon, bool open)
        {
            if (title != null)
            {
                Header = new SectionHeader(title, icon, open);
                Header.Toggled += (s, e) => Body.Visible = Header.Open;
            }
            Body = new TableLayoutPanel
            {
                ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = DockUi.Body,
                Margin = new Padding(0, 0, 0, 4), Padding = new Padding(0, 4, 8, 4), Visible = title == null || open,
            };
            Body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            Body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        }

        public bool Open { get { return Body.Visible; } set { if (Header != null) Header.SetOpen(value); else Body.Visible = value; } }

        private void Add(Control c, int col, int span)
        {
            Body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            c.Visible = true;
            Body.Controls.Add(c, col, row);
            if (span > 1) Body.SetColumnSpan(c, span);
        }

        private static void Fit(Control c, bool stretch)
        {
            c.Dock = DockStyle.None;
            c.Anchor = stretch ? AnchorStyles.Left | AnchorStyles.Right : AnchorStyles.Left;
            c.Margin = new Padding(8, 3, 4, 3);
        }

        public void Check(CheckBox c) { c.AutoSize = true; Fit(c, false); Add(c, 0, 2); row++; }

        public void Row(string label, Control c)
        {
            var l = DockUi.Caption(label);
            Add(l, 0, 1);
            Fit(c, true);
            Body.Controls.Add(c, 1, row);
            row++;
        }

        public void Slider(string label, TrackBar tb, Label value)
        {
            var p = new Panel { Height = 32, BackColor = DockUi.Body, Margin = new Padding(0, 0, 0, 0), Anchor = AnchorStyles.Left | AnchorStyles.Right };
            tb.AutoSize = false; tb.Dock = DockStyle.Fill; tb.Margin = new Padding(0); tb.BackColor = DockUi.Body;
            if (value != null)
            {
                value.AutoSize = false; value.Dock = DockStyle.Right; value.Width = 74; value.TextAlign = ContentAlignment.MiddleRight; value.ForeColor = DockUi.Text;
                p.Controls.Add(tb); p.Controls.Add(value);
            }
            else p.Controls.Add(tb);
            Row(label, p);
        }

        public void Full(Control c, int height)
        {
            if (height > 0) c.Height = height;
            c.Dock = DockStyle.None; c.Anchor = AnchorStyles.Left | AnchorStyles.Right; c.Margin = new Padding(8, 3, 4, 3);
            Add(c, 0, 2); row++;
        }

        public void Buttons(params Button[] bs)
        {
            var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, BackColor = DockUi.Body, Margin = new Padding(4, 2, 0, 2), Anchor = AnchorStyles.Left | AnchorStyles.Right };
            foreach (var b in bs) { b.AutoSize = true; b.AutoSizeMode = AutoSizeMode.GrowAndShrink; b.Margin = new Padding(4, 2, 0, 2); b.Padding = new Padding(6, 1, 6, 1); b.Visible = true; f.Controls.Add(b); }
            Add(f, 0, 2); row++;
        }

        public void Note(string text)
        {
            var l = new Label { Text = text, AutoSize = true, MaximumSize = new Size(230, 0), ForeColor = DockUi.Muted, Tag = "caption", BackColor = Color.Transparent, Margin = new Padding(8, 4, 4, 4), Anchor = AnchorStyles.Left };
            Add(l, 0, 2); row++;
        }

        public void Inline(string label, params Control[] cs)
        {
            var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, BackColor = DockUi.Body, Margin = new Padding(0), Anchor = AnchorStyles.Left | AnchorStyles.Right };
            foreach (var c in cs) { c.Margin = new Padding(0, 3, 10, 3); c.Visible = true; f.Controls.Add(c); }
            Row(label, f);
        }
    }

    /// <summary>The scrolling stack of sections of a dock tab. Children are as wide as the list.</summary>
    internal class SectionList : FlowLayoutPanel
    {
        private readonly Dictionary<string, Section> byKey = new Dictionary<string, Section>();

        public SectionList()
        {
            FlowDirection = FlowDirection.TopDown;
            WrapContents = false;
            AutoScroll = true;
            BackColor = DockUi.Body;
            Dock = DockStyle.Fill;
            Padding = new Padding(0);
            AutoScroll = false;
            HorizontalScroll.Enabled = false; HorizontalScroll.Visible = false; HorizontalScroll.Maximum = 0;
            AutoScroll = true;
        }

        public Section Add(string key, string title, string icon, bool open)
        {
            var s = new Section(title, icon, open);
            if (key != null) byKey[key] = s;
            if (s.Header != null) { s.Header.Margin = new Padding(0); Controls.Add(s.Header); }
            Controls.Add(s.Body);
            Relayout();
            return s;
        }

        public Section Get(string key) { Section s; return byKey.TryGetValue(key, out s) ? s : null; }

        public void Reveal(Section s, bool open)
        {
            if (open) s.Open = true;
            Control target = s.Header != null ? (Control)s.Header : s.Body;
            ScrollControlIntoView(target);
        }

        protected override void OnLayout(LayoutEventArgs levent) { Relayout(); base.OnLayout(levent); }
        protected override void OnResize(EventArgs eventargs) { base.OnResize(eventargs); Relayout(); }

        private void Relayout()
        {
            int w = ClientSize.Width; //(the client area is already narrower by the scroll bar when there is one)
            if (w < 40) return;
            SuspendLayout();
            foreach (Control c in Controls)
            {
                int want = w - c.Margin.Horizontal;
                if (c is TableLayoutPanel)
                {
                    //an auto-size table takes the width of its contents unless it is pinned
                    c.MinimumSize = new Size(want, 0);
                    c.MaximumSize = new Size(want, 0);
                }
                else if (c.Width != want) c.Width = want;
            }
            ResumeLayout(false);
        }
    }

    /// <summary>Shows only the page of a tab control: its tab row and the page border are pushed out of sight, so the page fills the panel.</summary>
    internal class ClippedTabs : Panel
    {
        public readonly TabControl Tabs;

        public ClippedTabs(TabControl tc)
        {
            Tabs = tc;
            BackColor = DockUi.Body;
            Dock = DockStyle.Fill;
            tc.Appearance = TabAppearance.FlatButtons;
            tc.SizeMode = TabSizeMode.Fixed;
            tc.ItemSize = new Size(0, 1);
            tc.Padding = new Point(0, 0);
            tc.Dock = DockStyle.None;
            tc.Anchor = AnchorStyles.None;
            Controls.Add(tc);
            Fit();
        }

        protected override void OnResize(EventArgs eventargs) { base.OnResize(eventargs); Fit(); }

        private void Fit()
        {
            var dr = Tabs.DisplayRectangle;
            int extraW = Tabs.Width - dr.Width, extraH = Tabs.Height - dr.Height;
            Tabs.SetBounds(-dr.Left, -dr.Top, ClientSize.Width + extraW, ClientSize.Height + extraH);
        }

        /// <summary>Keeps a DockTabs row in step with the tab control (pages added and removed, selection, page titles).</summary>
        public static void Mirror(DockTabs strip, TabControl tc, params TabPage[] watchTitles)
        {
            Action rebuild = () =>
            {
                var t = new List<string>();
                foreach (TabPage p in tc.TabPages) t.Add(p.Text);
                strip.SetItems(t, null);
                strip.Selected = tc.SelectedIndex;
            };
            Action later = () => { if (tc.IsHandleCreated) tc.BeginInvoke(rebuild); else rebuild(); };
            tc.ControlAdded += (s, e) => later();
            tc.ControlRemoved += (s, e) => later();
            tc.SelectedIndexChanged += (s, e) => { if (strip.Selected != tc.SelectedIndex) strip.Selected = tc.SelectedIndex; };
            strip.SelectedChanged += (s, e) => { if (strip.Selected >= 0 && strip.Selected < tc.TabPages.Count && tc.SelectedIndex != strip.Selected) tc.SelectedIndex = strip.Selected; };
            foreach (TabPage p in tc.TabPages) p.TextChanged += (s, e) => later();
            foreach (var p in watchTitles) p.TextChanged += (s, e) => later();
            rebuild();
        }
    }

    /// <summary>A dock: a tab row on top and the body of the active tab below it.</summary>
    internal class TabbedDock : Panel
    {
        public readonly DockTabs Tabs = new DockTabs();
        private readonly Panel stack = new Panel { Dock = DockStyle.Fill, BackColor = DockUi.Body };
        private readonly List<Control> bodies = new List<Control>();
        private readonly List<string> titles = new List<string>(), icons = new List<string>();

        public TabbedDock()
        {
            BackColor = DockUi.Body;
            Controls.Add(stack);
            Controls.Add(Tabs);
            Tabs.SelectedChanged += (s, e) => ShowSelected();
        }

        public int Add(string title, string icon, Control body)
        {
            body.Dock = DockStyle.Fill;
            body.Visible = false;
            stack.Controls.Add(body);
            bodies.Add(body); titles.Add(title); icons.Add(icon);
            Tabs.SetItems(titles, icons);
            if (bodies.Count == 1) Tabs.Selected = 0;
            return bodies.Count - 1;
        }

        public void SelectTab(int i) { Tabs.Selected = i; }

        private void ShowSelected()
        {
            for (int i = 0; i < bodies.Count; i++) bodies[i].Visible = i == Tabs.Selected;
        }
    }
}
