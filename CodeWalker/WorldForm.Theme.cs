using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace CodeWalker
{
    /// <summary>The dark look of the top bars (menu bar, toolbar, their drop-downs). Same colours as the interface mock-up.</summary>
    internal static class TopBarTheme
    {
        /// <summary>One complete set of colours of the main window.</summary>
        public sealed class Palette
        {
            public string Name;
            public Color MenuBar, ToolBar, DropDown, Line, Text, Muted, Disabled, Hover, Pressed, Accent, AccentDim, Danger, Input, Button, ReadOnlyText;

            /// <summary>Every colour of the set, to tell which of them a control uses.</summary>
            public Color[] All { get { return new[] { MenuBar, ToolBar, DropDown, Line, Text, Muted, Disabled, Hover, Pressed, Accent, AccentDim, Danger, Input, Button, ReadOnlyText }; } }
        }

        private static Color C(int r, int g, int b) { return Color.FromArgb(r, g, b); }

        //Blue is the look the window always had (dark slate with a blue accent). Colours inside one palette are all different from each other:
        //switching themes finds what to change by the colour a control has now.
        public static readonly Palette BluePalette = new Palette
        {
            Name = "Blue",
            MenuBar = C(28, 29, 33), ToolBar = C(35, 37, 42), DropDown = C(37, 39, 45), Line = C(50, 53, 61),
            Text = C(217, 220, 226), Muted = C(142, 148, 161), Disabled = C(98, 103, 115), Hover = C(52, 56, 66), Pressed = C(64, 69, 82),
            Accent = C(77, 134, 230), AccentDim = C(48, 74, 120), Danger = C(226, 86, 79),
            Input = C(25, 26, 30), Button = C(46, 49, 57), ReadOnlyText = C(150, 156, 170),
        };
        public static readonly Palette DarkPalette = new Palette
        {
            Name = "Dark",
            MenuBar = C(22, 22, 22), ToolBar = C(31, 31, 31), DropDown = C(34, 34, 34), Line = C(56, 56, 56),
            Text = C(228, 228, 228), Muted = C(154, 154, 154), Disabled = C(104, 104, 104), Hover = C(52, 52, 52), Pressed = C(68, 68, 68),
            Accent = C(86, 156, 214), AccentDim = C(38, 79, 120), Danger = C(226, 86, 79),
            Input = C(18, 18, 18), Button = C(45, 45, 45), ReadOnlyText = C(166, 166, 166),
        };
        public static readonly Palette LightPalette = new Palette
        {
            Name = "Light",
            MenuBar = C(236, 237, 240), ToolBar = C(246, 247, 249), DropDown = C(250, 250, 252), Line = C(208, 211, 218),
            Text = C(32, 34, 40), Muted = C(96, 102, 116), Disabled = C(158, 163, 173), Hover = C(224, 228, 238), Pressed = C(206, 213, 228),
            Accent = C(37, 99, 210), AccentDim = C(190, 212, 245), Danger = C(200, 50, 45),
            Input = C(255, 255, 255), Button = C(232, 234, 239), ReadOnlyText = C(84, 90, 104),
        };

        private static Palette cur = BluePalette;

        static TopBarTheme()
        {
            try { cur = PaletteFor(CodeWalker.Properties.Settings.Default.ProjectWindowTheme); } catch { cur = BluePalette; }
        }

        public static Palette Current { get { return cur; } }
        public static Palette PaletteFor(string name)
        {
            if (string.Equals(name, "Light", StringComparison.OrdinalIgnoreCase)) return LightPalette;
            if (string.Equals(name, "Dark", StringComparison.OrdinalIgnoreCase)) return DarkPalette;
            return BluePalette;
        }
        public static void Select(string name) { cur = PaletteFor(name); }

        public static Color MenuBar { get { return cur.MenuBar; } }
        public static Color ToolBar { get { return cur.ToolBar; } }
        public static Color DropDown { get { return cur.DropDown; } }
        public static Color Line { get { return cur.Line; } }
        public static Color Text { get { return cur.Text; } }
        public static Color Muted { get { return cur.Muted; } }
        public static Color Disabled { get { return cur.Disabled; } }
        public static Color Hover { get { return cur.Hover; } }
        public static Color Pressed { get { return cur.Pressed; } }
        public static Color Accent { get { return cur.Accent; } }
        public static Color AccentDim { get { return cur.AccentDim; } }
        public static Color Danger { get { return cur.Danger; } }
        public static Color Input { get { return cur.Input; } }
        public static Color Button { get { return cur.Button; } }
        public static Color ReadOnlyText { get { return cur.ReadOnlyText; } }

        public static void Apply(ToolStrip strip)
        {
            strip.Renderer = new TopBarRenderer();
            strip.ForeColor = Text;
        }
    }

    internal class TopBarColors : ProfessionalColorTable
    {
        public TopBarColors() { UseSystemColors = false; }
        public override Color MenuStripGradientBegin { get { return TopBarTheme.MenuBar; } }
        public override Color MenuStripGradientEnd { get { return TopBarTheme.MenuBar; } }
        public override Color ToolStripGradientBegin { get { return TopBarTheme.ToolBar; } }
        public override Color ToolStripGradientMiddle { get { return TopBarTheme.ToolBar; } }
        public override Color ToolStripGradientEnd { get { return TopBarTheme.ToolBar; } }
        public override Color ToolStripBorder { get { return TopBarTheme.Line; } }
        public override Color ToolStripDropDownBackground { get { return TopBarTheme.DropDown; } }
        public override Color ToolStripContentPanelGradientBegin { get { return TopBarTheme.ToolBar; } }
        public override Color ToolStripContentPanelGradientEnd { get { return TopBarTheme.ToolBar; } }
        public override Color ImageMarginGradientBegin { get { return TopBarTheme.DropDown; } }
        public override Color ImageMarginGradientMiddle { get { return TopBarTheme.DropDown; } }
        public override Color ImageMarginGradientEnd { get { return TopBarTheme.DropDown; } }
        public override Color MenuBorder { get { return TopBarTheme.Line; } }
        public override Color MenuItemBorder { get { return TopBarTheme.Hover; } }
        public override Color MenuItemSelected { get { return TopBarTheme.Hover; } }
        public override Color MenuItemSelectedGradientBegin { get { return TopBarTheme.Hover; } }
        public override Color MenuItemSelectedGradientEnd { get { return TopBarTheme.Hover; } }
        public override Color MenuItemPressedGradientBegin { get { return TopBarTheme.Pressed; } }
        public override Color MenuItemPressedGradientMiddle { get { return TopBarTheme.Pressed; } }
        public override Color MenuItemPressedGradientEnd { get { return TopBarTheme.Pressed; } }
        public override Color ButtonSelectedBorder { get { return TopBarTheme.Hover; } }
        public override Color ButtonSelectedHighlight { get { return TopBarTheme.Hover; } }
        public override Color ButtonSelectedHighlightBorder { get { return TopBarTheme.Hover; } }
        public override Color ButtonSelectedGradientBegin { get { return TopBarTheme.Hover; } }
        public override Color ButtonSelectedGradientMiddle { get { return TopBarTheme.Hover; } }
        public override Color ButtonSelectedGradientEnd { get { return TopBarTheme.Hover; } }
        public override Color ButtonPressedBorder { get { return TopBarTheme.Pressed; } }
        public override Color ButtonPressedHighlight { get { return TopBarTheme.Pressed; } }
        public override Color ButtonPressedHighlightBorder { get { return TopBarTheme.Pressed; } }
        public override Color ButtonPressedGradientBegin { get { return TopBarTheme.Pressed; } }
        public override Color ButtonPressedGradientMiddle { get { return TopBarTheme.Pressed; } }
        public override Color ButtonPressedGradientEnd { get { return TopBarTheme.Pressed; } }
        public override Color ButtonCheckedHighlight { get { return TopBarTheme.AccentDim; } }
        public override Color ButtonCheckedHighlightBorder { get { return TopBarTheme.Accent; } }
        public override Color ButtonCheckedGradientBegin { get { return TopBarTheme.AccentDim; } }
        public override Color ButtonCheckedGradientMiddle { get { return TopBarTheme.AccentDim; } }
        public override Color ButtonCheckedGradientEnd { get { return TopBarTheme.AccentDim; } }
        public override Color CheckBackground { get { return TopBarTheme.AccentDim; } }
        public override Color CheckSelectedBackground { get { return TopBarTheme.AccentDim; } }
        public override Color CheckPressedBackground { get { return TopBarTheme.AccentDim; } }
        public override Color SeparatorDark { get { return TopBarTheme.Line; } }
        public override Color SeparatorLight { get { return TopBarTheme.Line; } }
        public override Color GripDark { get { return TopBarTheme.Line; } }
        public override Color GripLight { get { return TopBarTheme.Line; } }
        public override Color OverflowButtonGradientBegin { get { return TopBarTheme.ToolBar; } }
        public override Color OverflowButtonGradientMiddle { get { return TopBarTheme.ToolBar; } }
        public override Color OverflowButtonGradientEnd { get { return TopBarTheme.ToolBar; } }
    }

    internal class TopBarRenderer : ToolStripProfessionalRenderer
    {
        public TopBarRenderer() : base(new TopBarColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var c = e.Item.Enabled ? e.Item.ForeColor : TopBarTheme.Disabled;
            //an item keeps the system text colour until somebody picks one: show that as the bar's own
            if (e.Item.Enabled && (c == SystemColors.ControlText || c == SystemColors.MenuText || c == Control.DefaultForeColor)) c = TopBarTheme.Text;
            e.TextColor = c;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item.Enabled ? TopBarTheme.Muted : TopBarTheme.Disabled;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var p = new Pen(TopBarTheme.Line))
            {
                if (e.ToolStrip is ToolStripDropDown)
                    e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
                else
                    e.Graphics.DrawLine(p, 0, e.ToolStrip.Height - 1, e.ToolStrip.Width, e.ToolStrip.Height - 1);
            }
        }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            //the window's close button goes red, as the system one does
            if ((e.Item.Tag as string) == "close" && (e.Item.Selected || e.Item.Pressed))
            {
                using (var b = new SolidBrush(TopBarTheme.Danger)) e.Graphics.FillRectangle(b, new Rectangle(Point.Empty, e.Item.Size));
                return;
            }
            base.OnRenderButtonBackground(e);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item.Selected || e.Item.Pressed)
            {
                var r = new Rectangle(Point.Empty, e.Item.Size);
                if (e.Item.IsOnDropDown) r.Inflate(-3, 0);
                using (var b = new SolidBrush(e.Item.Pressed && !e.Item.IsOnDropDown ? TopBarTheme.Pressed : TopBarTheme.Hover))
                    e.Graphics.FillRectangle(b, r);
            }
        }
    }

    /// <summary>
    /// The menu bar that is also the window's title bar: where it has no menu item the mouse "falls through" to the window,
    /// which answers "caption" (drag to move, double-click to maximize) or "edge" (resize).
    /// </summary>
    internal class TitleMenuStrip : MenuStrip
    {
        private const int WM_NCHITTEST = 0x84;
        private const int HTCLIENT = 1;
        private static readonly IntPtr HTTRANSPARENT = new IntPtr(-1);

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if (m.Result.ToInt32() == HTCLIENT)
                {
                    long lp = m.LParam.ToInt64();
                    var screen = new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
                    var pt = PointToClient(screen);
                    var item = GetItemAt(pt);
                    //where there is no menu or button (and over the plain labels, and the top edge where the window is resized) the window decides
                    if (item == null || item is ToolStripLabel || item is ToolStripSeparator || pt.Y < 5) m.Result = HTTRANSPARENT;
                }
                return;
            }
            base.WndProc(ref m);
        }
    }

    /// <summary>
    /// Line icons drawn from the same path data as the interface mock-up (24x24 grid, round line ends), so that they follow the bar's colours.
    /// Supports what the icons use: M L H V C S A Z (absolute and relative), circle and rect.
    /// </summary>
    internal static class LineIcons
    {
        private static readonly Dictionary<string, string> Defs = new Dictionary<string, string>
        {
            { "newf", "<path d='M6 3h8l4 4v14H6z'/><path d='M14 3v4h4M12 11v6M9 14h6'/>" },
            { "open", "<path d='M3 19V6h6l2 2h9v3'/><path d='M3 19l3-8h16l-3 8z'/>" },
            { "save", "<path d='M5 4h11l3 3v13H5z'/><path d='M8 4v5h7V4M8 20v-6h8v6'/>" },
            { "saveall", "<path d='M7 7V4h9l3 3v9h-3'/><path d='M4 8h10l2 2v10H4zM7 8v4h6V8M7 20v-4h6v4'/>" },
            { "cursor", "<path d='M6 3l12 8.5-5.4 1.3L15 19l-2.6 1-2.4-6.3L6 17z'/>" },
            { "move", "<path d='M12 3v18M3 12h18M12 3l-3 3M12 3l3 3M12 21l-3-3M12 21l3-3M3 12l3-3M3 12l3 3M21 12l-3-3M21 12l-3 3'/>" },
            { "rotate", "<path d='M20 12a8 8 0 1 1-2.6-5.9'/><path d='M20 4v5h-5'/>" },
            { "scale", "<rect x='4' y='10' width='10' height='10' rx='1'/><path d='M14 10l6-6M14 4h6v6'/>" },
            { "world", "<circle cx='12' cy='12' r='8.5'/><path d='M3.5 12h17M12 3.5c3 3.2 3 13.8 0 17M12 3.5c-3 3.2-3 13.8 0 17'/>" },
            { "local", "<path d='M12 3l8 4.5v9L12 21l-8-4.5v-9z'/><path d='M12 12l8-4.5M12 12L4 7.5M12 12v9'/>" },
            { "snap", "<path d='M5 4v7a7 7 0 0 0 14 0V4h-4v7a3 3 0 0 1-6 0V4z'/><path d='M5 8h4M15 8h4'/>" },
            { "undo", "<path d='M9 8H4V3'/><path d='M4.5 8A8 8 0 1 1 6 16.5'/>" },
            { "redo", "<path d='M15 8h5V3'/><path d='M19.5 8A8 8 0 1 0 18 16.5'/>" },
            { "plus", "<path d='M12 5v14M5 12h14'/>" },
            { "trash", "<path d='M5 7h14M9 7V4h6v3M7 7l1 13h8l1-13'/>" },
            { "copy", "<rect x='8' y='8' width='11' height='12' rx='1.5'/><path d='M5 16V5h10'/>" },
            { "paste", "<rect x='6' y='5' width='12' height='15' rx='1.5'/><path d='M9.5 5V3.5h5V5M9 11h6M9 15h4'/>" },
            { "layout", "<rect x='3.5' y='4' width='17' height='16' rx='2'/><path d='M9.5 4v16M9.5 12h11'/>" },
            { "warn", "<path d='M12 4l9.5 16h-19z'/><path d='M12 10v4.5M12 17.5v.5'/>" },
            { "eye", "<path d='M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12z'/><circle cx='12' cy='12' r='3'/>" },
            { "camera", "<path d='M3 8h4l1.5-2.5h7L17 8h4v11H3z'/><circle cx='12' cy='13' r='3.5'/>" },
            { "project", "<rect x='3.5' y='7' width='17' height='12' rx='2'/><path d='M9 7V5h6v2M3.5 12.5h17'/>" },
            { "folder", "<path d='M3 6.5h6l2 2.2h10V19H3z'/>" },
            { "file", "<path d='M6 3h8l4 4v14H6z'/><path d='M14 3v4h4'/>" },
            { "ymap", "<path d='M3.5 6l5.5-2 6 2 5.5-2v14l-5.5 2-6-2-5.5 2z'/><path d='M9 4v14M15 6v14'/>" },
            { "ytyp", "<path d='M5 5h14M5 10h14M5 15h9M5 20h6'/>" },
            { "ybn", "<path d='M12 3l8 3v6c0 4.5-3.5 7.5-8 9-4.5-1.5-8-4.5-8-9V6z'/>" },
            { "cube", "<path d='M12 3l8 4.5v9L12 21l-8-4.5v-9z'/><path d='M4 7.5l8 4.5 8-4.5M12 12v9'/>" },
            { "bulb", "<path d='M9 18h6M10 21h4'/><path d='M12 3a6 6 0 0 0-3.5 10.9c.6.5 1 1.2 1 2.1h5c0-.9.4-1.6 1-2.1A6 6 0 0 0 12 3z'/>" },
            { "marker", "<path d='M12 21s6-5.6 6-10.5a6 6 0 0 0-12 0C6 15.4 12 21 12 21z'/><circle cx='12' cy='10.5' r='2'/>" },
            { "gear", "<circle cx='12' cy='12' r='3'/><path d='M12 3v3M12 18v3M3 12h3M18 12h3M5.6 5.6l2.1 2.1M16.3 16.3l2.1 2.1M18.4 5.6l-2.1 2.1M7.7 16.3l-2.1 2.1'/>" },
            { "layers", "<path d='M12 4l9 5-9 5-9-5z'/><path d='M3 14l9 5 9-5'/>" },
            { "sun", "<circle cx='12' cy='12' r='4'/><path d='M12 2.5v2.5M12 19v2.5M2.5 12H5M19 12h2.5M5.3 5.3l1.8 1.8M16.9 16.9l1.8 1.8M18.7 5.3l-1.8 1.8M7.1 16.9l-1.8 1.8'/>" },
        };

        private static readonly Dictionary<string, Bitmap> Cache = new Dictionary<string, Bitmap>();

        public static Image Get(string name, int size, Color color)
        {
            var key = name + "|" + size + "|" + color.ToArgb();
            Bitmap bmp;
            if (Cache.TryGetValue(key, out bmp)) return bmp;
            string def;
            if (!Defs.TryGetValue(name, out def)) return null;
            bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(size / 24f, size / 24f);
                using (var pen = new Pen(color, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    Draw(g, pen, def);
            }
            Cache[key] = bmp;
            return bmp;
        }

        private static float F(string s) { return float.Parse(s, CultureInfo.InvariantCulture); }

        private static void Draw(Graphics g, Pen pen, string def)
        {
            foreach (Match m in Regex.Matches(def, @"<(path|circle|rect)\s([^>]*?)/>"))
            {
                var attrs = new Dictionary<string, string>();
                foreach (Match a in Regex.Matches(m.Groups[2].Value, @"([\w-]+)='([^']*)'")) attrs[a.Groups[1].Value] = a.Groups[2].Value;
                switch (m.Groups[1].Value)
                {
                    case "circle":
                        {
                            float cx = F(attrs["cx"]), cy = F(attrs["cy"]), r = F(attrs["r"]);
                            g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
                            break;
                        }
                    case "rect":
                        {
                            float x = F(attrs["x"]), y = F(attrs["y"]), w = F(attrs["width"]), h = F(attrs["height"]);
                            float rx = attrs.ContainsKey("rx") ? F(attrs["rx"]) : 0;
                            using (var gp = new GraphicsPath())
                            {
                                if (rx <= 0) gp.AddRectangle(new RectangleF(x, y, w, h));
                                else
                                {
                                    float d = rx * 2;
                                    gp.AddArc(x, y, d, d, 180, 90); gp.AddArc(x + w - d, y, d, d, 270, 90);
                                    gp.AddArc(x + w - d, y + h - d, d, d, 0, 90); gp.AddArc(x, y + h - d, d, d, 90, 90);
                                    gp.CloseFigure();
                                }
                                g.DrawPath(pen, gp);
                            }
                            break;
                        }
                    default:
                        foreach (var gp in Path(attrs["d"])) { using (gp) g.DrawPath(pen, gp); }
                        break;
                }
            }
        }

        //an SVG path as one GraphicsPath per sub-path (so that a "z" closes only its own figure)
        private static List<GraphicsPath> Path(string d)
        {
            var result = new List<GraphicsPath>();
            var toks = Regex.Matches(d, @"[a-zA-Z]|-?\d*\.?\d+(?:e-?\d+)?");
            int i = 0;
            Func<float> num = () => F(toks[i++].Value);
            GraphicsPath gp = null;
            PointF cur = PointF.Empty, start = PointF.Empty, lastCtrl = PointF.Empty;
            char cmd = ' ', prev = ' ';
            while (i < toks.Count)
            {
                if (char.IsLetter(toks[i].Value[0])) cmd = toks[i++].Value[0];
                bool rel = char.IsLower(cmd);
                char C = char.ToUpper(cmd);
                if (C == 'M')
                {
                    float x = num(), y = num();
                    if (rel) { x += cur.X; y += cur.Y; }
                    gp = new GraphicsPath(); result.Add(gp);
                    cur = start = new PointF(x, y);
                    cmd = rel ? 'l' : 'L'; //following pairs are line-tos
                }
                else if (C == 'Z') { if (gp != null) gp.CloseFigure(); cur = start; if (gp != null) { gp.StartFigure(); } }
                else
                {
                    if (gp == null) { gp = new GraphicsPath(); result.Add(gp); }
                    switch (C)
                    {
                        case 'L': { float x = num(), y = num(); if (rel) { x += cur.X; y += cur.Y; } gp.AddLine(cur, new PointF(x, y)); cur = new PointF(x, y); break; }
                        case 'H': { float x = num(); if (rel) x += cur.X; gp.AddLine(cur, new PointF(x, cur.Y)); cur = new PointF(x, cur.Y); break; }
                        case 'V': { float y = num(); if (rel) y += cur.Y; gp.AddLine(cur, new PointF(cur.X, y)); cur = new PointF(cur.X, y); break; }
                        case 'C':
                        case 'S':
                            {
                                PointF c1;
                                if (C == 'C') { float a = num(), b = num(); c1 = rel ? new PointF(cur.X + a, cur.Y + b) : new PointF(a, b); }
                                else c1 = (prev == 'C' || prev == 'S') ? new PointF(2 * cur.X - lastCtrl.X, 2 * cur.Y - lastCtrl.Y) : cur;
                                float c2x = num(), c2y = num(), ex = num(), ey = num();
                                var c2 = rel ? new PointF(cur.X + c2x, cur.Y + c2y) : new PointF(c2x, c2y);
                                var e = rel ? new PointF(cur.X + ex, cur.Y + ey) : new PointF(ex, ey);
                                gp.AddBezier(cur, c1, c2, e); lastCtrl = c2; cur = e; break;
                            }
                        case 'A':
                            {
                                float rx = num(), ry = num(), rot = num(), large = num(), sweep = num(), ex = num(), ey = num();
                                var e = rel ? new PointF(cur.X + ex, cur.Y + ey) : new PointF(ex, ey);
                                Arc(gp, cur, rx, ry, large != 0, sweep != 0, e);
                                cur = e; break;
                            }
                        default: i++; break;
                    }
                }
                prev = C;
            }
            return result;
        }

        //SVG endpoint arc -> bezier pieces (circle arcs only; the icons use no rotation)
        private static void Arc(GraphicsPath gp, PointF p0, float rx, float ry, bool large, bool sweep, PointF p1)
        {
            if (rx == 0 || ry == 0) { gp.AddLine(p0, p1); return; }
            double dx2 = (p0.X - p1.X) / 2.0, dy2 = (p0.Y - p1.Y) / 2.0;
            double rx2 = rx, ry2 = ry;
            double lam = (dx2 * dx2) / (rx2 * rx2) + (dy2 * dy2) / (ry2 * ry2);
            if (lam > 1) { double s = Math.Sqrt(lam); rx2 *= s; ry2 *= s; }
            double num = rx2 * rx2 * ry2 * ry2 - rx2 * rx2 * dy2 * dy2 - ry2 * ry2 * dx2 * dx2;
            double den = rx2 * rx2 * dy2 * dy2 + ry2 * ry2 * dx2 * dx2;
            double co = Math.Sqrt(Math.Max(0, num / den)) * (large == sweep ? -1 : 1);
            double cxp = co * rx2 * dy2 / ry2, cyp = -co * ry2 * dx2 / rx2;
            double cx = cxp + (p0.X + p1.X) / 2.0, cy = cyp + (p0.Y + p1.Y) / 2.0;
            double th1 = Math.Atan2((dy2 - cyp) / ry2, (dx2 - cxp) / rx2);
            double th2 = Math.Atan2((-dy2 - cyp) / ry2, (-dx2 - cxp) / rx2);
            double dth = th2 - th1;
            if (sweep && dth < 0) dth += 2 * Math.PI;
            if (!sweep && dth > 0) dth -= 2 * Math.PI;
            int segs = (int)Math.Ceiling(Math.Abs(dth) / (Math.PI / 2));
            double step = dth / segs;
            double t = th1;
            var cur = p0;
            for (int s = 0; s < segs; s++)
            {
                double t2 = t + step;
                double k = 4.0 / 3.0 * Math.Tan((t2 - t) / 4);
                var c1 = new PointF((float)(cx + rx2 * (Math.Cos(t) - k * Math.Sin(t))), (float)(cy + ry2 * (Math.Sin(t) + k * Math.Cos(t))));
                var c2 = new PointF((float)(cx + rx2 * (Math.Cos(t2) + k * Math.Sin(t2))), (float)(cy + ry2 * (Math.Sin(t2) - k * Math.Cos(t2))));
                var e = (s == segs - 1) ? p1 : new PointF((float)(cx + rx2 * Math.Cos(t2)), (float)(cy + ry2 * Math.Sin(t2)));
                gp.AddBezier(cur, c1, c2, e);
                cur = e; t = t2;
            }
        }
    }
}
