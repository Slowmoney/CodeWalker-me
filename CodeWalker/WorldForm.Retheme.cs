using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CodeWalker
{
    //Changing the colour theme of the main window while it is open (Settings -> Theme).
    //
    //The window is built once with the colours of the palette that is current then (TopBarTheme). Rather than rebuilding it, the switch finds
    //every place that has one of the old palette's colours and gives it the matching colour of the new one: backgrounds, text, tool strip
    //items, tree nodes, and the line icons (they are drawn in one colour, which is replaced the same way). The parts that paint themselves
    //(dock tabs, section headers, the bars' renderer) read the current palette every time and only need to be repainted.
    public partial class WorldForm
    {
        /// <summary>Applies one of the palettes ("Blue", "Light", "Dark") to the whole window.</summary>
        public void ApplyMainTheme(string name)
        {
            var old = TopBarTheme.Current;
            var next = TopBarTheme.PaletteFor(name);
            if (old == next) return;

            var map = new Dictionary<int, Color>();
            var from = old.All; var to = next.All;
            for (int i = 0; i < from.Length; i++) map[from[i].ToArgb()] = to[i];

            SuspendLayout();
            try
            {
                TopBarTheme.Select(name);

                RethemeControl(this, map, true);  //the toolbar and what is drawn from names first,
                RethemeControl(this, map, false); //then the menus that copy the toolbar's icons, and everything else
                RethemeDockIcons();

                //the dock panels hold stock controls that take their colours from the skin, not from one palette colour each (lists, grids, inputs...)
                if (leftDock != null) DockUi.Skin(leftDock);
                if (rightDock != null) DockUi.Skin(rightDock);
                if (leftSplit != null) leftSplit.BackColor = DockUi.Line;
                if (rightSplit != null) rightSplit.BackColor = DockUi.Line;
            }
            finally
            {
                ResumeLayout(true);
            }
            Invalidate(true);
        }

        private static Color Mapped(Color c, Dictionary<int, Color> map)
        {
            Color n;
            return (!c.IsEmpty && map.TryGetValue(c.ToArgb(), out n)) ? n : c;
        }

        private void RethemeControl(Control c, Dictionary<int, Color> map, bool toolbarOnly)
        {
            if ((c.Tag as string) == "keepall") return; //a panel with a theme of its own (the File tab)
            if (toolbarOnly)
            {
                if (c is ToolStrip) foreach (ToolStripItem it0 in ((ToolStrip)c).Items) RedrawIcons(it0);
                foreach (Control k0 in c.Controls) RethemeControl(k0, map, true);
                return;
            }
            if ((c.Tag as string) != "keep")
            {
                var bc = Mapped(c.BackColor, map); if (bc != c.BackColor) c.BackColor = bc;
                var fc = Mapped(c.ForeColor, map); if (fc != c.ForeColor) c.ForeColor = fc;

                var bb = c as ButtonBase;
                if (bb != null && bb.Image != null) { var im = Recolored(bb.Image, map); if (im != null) bb.Image = im; }
                var lb = c as Label;
                if (lb != null && lb.Image != null) { var im = Recolored(lb.Image, map); if (im != null) lb.Image = im; }

                var ts = c as ToolStrip;
                if (ts != null) RethemeStrip(ts, map);

                var tv = c as TreeView;
                if (tv != null) { int budget = 4000; RethemeNodes(tv.Nodes, map, ref budget); }
            }
            foreach (Control k in c.Controls) RethemeControl(k, map, false);
        }

        //items that know their icon's name get it drawn again in the new text colour (the others are recoloured below)
        private static void RedrawIcons(ToolStripItem it)
        {
            string icon;
            if (iconNames.TryGetValue(it, out icon)) SetIcon(it, icon);
            var dd = it as ToolStripDropDownItem;
            if (dd != null) foreach (ToolStripItem sub in dd.DropDownItems) RedrawIcons(sub);
        }

        private void RethemeStrip(ToolStrip ts, Dictionary<int, Color> map)
        {
            foreach (ToolStripItem it in ts.Items) RethemeItem(it, map);
        }

        private void RethemeItem(ToolStripItem it, Dictionary<int, Color> map)
        {
            var fc = Mapped(it.ForeColor, map); if (fc != it.ForeColor) it.ForeColor = fc;
            var bc = Mapped(it.BackColor, map); if (bc != it.BackColor) it.BackColor = bc;
            string icon;
            ToolStripItem src;
            if (iconNames.TryGetValue(it, out icon)) SetIcon(it, icon); //drawn again from its name
            else if (mirrorSource.TryGetValue(it, out src) && (src.Image != null)) it.Image = src.Image; //a copy of a toolbar item's icon (the toolbar is done first)
            else if (it.Image != null) { var im = Recolored(it.Image, map); if (im != null) it.Image = im; }
            var dd = it as ToolStripDropDownItem;
            if ((dd != null) && (dd.DropDown != null))
            {
                var d = dd.DropDown;
                var dbc = Mapped(d.BackColor, map); if (dbc != d.BackColor) d.BackColor = dbc;
                var dfc = Mapped(d.ForeColor, map); if (dfc != d.ForeColor) d.ForeColor = dfc;
                foreach (ToolStripItem sub in dd.DropDownItems) RethemeItem(sub, map);
            }
        }

        private void RethemeNodes(TreeNodeCollection nodes, Dictionary<int, Color> map, ref int budget)
        {
            foreach (TreeNode n in nodes)
            {
                if (--budget < 0) return;
                var fc = Mapped(n.ForeColor, map); if (fc != n.ForeColor) n.ForeColor = fc;
                var bc = Mapped(n.BackColor, map); if (bc != n.BackColor) n.BackColor = bc;
                if (n.Nodes.Count > 0) RethemeNodes(n.Nodes, map, ref budget);
            }
        }

        //the tree icons are one ImageList for several trees: made again in the new text colour
        private void RethemeDockIcons()
        {
            if (dockIcons == null) return;
            var keys = new List<string>();
            foreach (string k0 in dockIcons.Images.Keys) keys.Add(k0);
            var fresh = new List<KeyValuePair<string, Image>>();
            foreach (var k in keys) fresh.Add(new KeyValuePair<string, Image>(k, LineIcons.Get(k, 16, DockUi.Text) ?? new Bitmap(16, 16)));
            dockIcons.Images.Clear();
            foreach (var kv in fresh) dockIcons.Images.Add(kv.Key, kv.Value);
        }

        /// <summary>
        /// A copy of a one-colour icon in the mapped colour, or null when the image isn't made of a colour that the old palette has
        /// (an image from somewhere else stays as it is).
        /// </summary>
        private static Image Recolored(Image img, Dictionary<int, Color> map)
        {
            var src = img as Bitmap;
            if (src == null || src.Width <= 0 || src.Height <= 0) return null;
            Bitmap copy = null;
            try
            {
                copy = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(copy)) g.DrawImage(src, 0, 0, src.Width, src.Height);
                var rect = new Rectangle(0, 0, copy.Width, copy.Height);
                var data = copy.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                int changed = 0;
                try
                {
                    int n = data.Stride * data.Height;
                    var buf = new byte[n];
                    Marshal.Copy(data.Scan0, buf, 0, n);
                    //an icon has one colour at all its visible pixels: take it from the most opaque pixel, and only go on if the palette knows it
                    int best = -1, bestA = 0;
                    for (int y = 0; y < data.Height; y++)
                        for (int x = 0; x < data.Width; x++)
                        {
                            int o = y * data.Stride + x * 4;
                            if (buf[o + 3] > bestA) { bestA = buf[o + 3]; best = o; }
                        }
                    if (best < 0) return null;
                    var oldRgb = Color.FromArgb(buf[best + 2], buf[best + 1], buf[best]);
                    Color nc;
                    if (!map.TryGetValue(oldRgb.ToArgb() | unchecked((int)0xFF000000), out nc)) return null;
                    for (int y = 0; y < data.Height; y++)
                        for (int x = 0; x < data.Width; x++)
                        {
                            int o = y * data.Stride + x * 4;
                            if (buf[o + 3] == 0) continue;
                            //every visible pixel, also the half-transparent edge ones (their colour is a little off after the copy)
                            buf[o] = nc.B; buf[o + 1] = nc.G; buf[o + 2] = nc.R; changed++;
                        }
                    Marshal.Copy(buf, 0, data.Scan0, n);
                }
                finally { copy.UnlockBits(data); }
                if (changed == 0) return null;
                var res = copy; copy = null;
                return res;
            }
            catch { return null; }
            finally { if (copy != null) copy.Dispose(); }
        }
    }
}
