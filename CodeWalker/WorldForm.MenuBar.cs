using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace CodeWalker
{
    //The menu bar at the very top of the window:  [logo] File  Edit  View  World  Window  Project  Tools  Help      <project> - CodeWalker
    //
    //Nothing here has logic of its own. Every entry calls what the toolbar, the Tools panel or the Tools menu already do, so a menu
    //item and its button/check box always agree:
    //  - drop-downs of the toolbar (New, Open, Select, Space, Snap, Camera, Display) and the Tools menu are mirrored item by item
    //  - check boxes of the Tools panel (status bar, console, the display options...) are shown as checked items
    //  - "go to" entries open the Tools panel on the right page
    //The state of every entry (checked, enabled, text) is read again each time a menu opens.
    public partial class WorldForm
    {
        private MenuStrip mainMenu;
        private ToolStripLabel menuTitleLabel;
        private Timer menuTitleTimer;
        private readonly List<Action> menuRefreshers = new List<Action>();

        private ToolStripButton winMinButton, winMaxButton, winCloseButton;

        private void InitMenuBar()
        {
            mainMenu = new TitleMenuStrip();
            mainMenu.Name = "MainMenu";
            mainMenu.Dock = DockStyle.Top;
            mainMenu.GripStyle = ToolStripGripStyle.Hidden;
            mainMenu.AutoSize = false;
            mainMenu.Height = 32;
            mainMenu.Padding = new Padding(8, 0, 0, 0);
            mainMenu.Font = new Font("Segoe UI", 9f);
            TopBarTheme.Apply(mainMenu);
            mainMenu.BackColor = TopBarTheme.MenuBar;

            //logo + name
            var logo = new ToolStripLabel("CodeWalker");
            logo.Name = "MenuLogo";
            logo.Font = new Font(mainMenu.Font, FontStyle.Bold);
            logo.Margin = new Padding(0, 0, 12, 0);
            try { if (Icon != null) logo.Image = new Icon(Icon, 16, 16).ToBitmap(); } catch { }
            logo.ImageAlign = ContentAlignment.MiddleLeft;
            logo.TextImageRelation = TextImageRelation.ImageBeforeText;
            mainMenu.Items.Add(logo);

            mainMenu.Items.Add(BuildFileMenu());
            mainMenu.Items.Add(BuildEditMenu());
            mainMenu.Items.Add(BuildViewMenu());
            mainMenu.Items.Add(BuildWorldMenu());
            mainMenu.Items.Add(BuildWindowMenu());
            mainMenu.Items.Add(BuildProjectMenu());
            mainMenu.Items.Add(BuildToolsMenu());
            mainMenu.Items.Add(BuildHelpMenu());
            foreach (ToolStripItem top in mainMenu.Items)
            {
                if (top is ToolStripMenuItem) top.Padding = new Padding(8, 0, 8, 0);
            }

            //the window's own buttons: this bar is the title bar (the system one is gone, see WndProc). Right-aligned items stack from
            //the right edge in the order they are added, so close goes first
            winCloseButton = WindowButton("\uE8BB", "Close", () => Close());
            winCloseButton.Tag = "close";
            winMaxButton = WindowButton("\uE922", "Maximize", () => { WindowState = (WindowState == FormWindowState.Maximized) ? FormWindowState.Normal : FormWindowState.Maximized; });
            winMinButton = WindowButton("\uE921", "Minimize", () => { WindowState = FormWindowState.Minimized; });
            mainMenu.Items.Add(winCloseButton);
            mainMenu.Items.Add(winMaxButton);
            mainMenu.Items.Add(winMinButton);
            SizeChanged += (s, e) => UpdateWindowButtons();
            UpdateWindowButtons();

            //"<project> - CodeWalker", right before the window buttons
            menuTitleLabel = new ToolStripLabel();
            menuTitleLabel.Name = "MenuTitle";
            menuTitleLabel.Alignment = ToolStripItemAlignment.Right;
            menuTitleLabel.ForeColor = TopBarTheme.Muted;
            menuTitleLabel.Margin = new Padding(0, 0, 14, 0);
            mainMenu.Items.Add(menuTitleLabel);
            UpdateMenuTitle();
            TextChanged += (s, e) => UpdateMenuTitle();
            menuTitleTimer = new Timer { Interval = 1000 }; //the project can change in the project window, which doesn't tell this form
            menuTitleTimer.Tick += (s, e) => UpdateMenuTitle();
            menuTitleTimer.Start();
            FormClosed += (s, e) => menuTitleTimer.Stop();

            //every top-level menu re-reads the state of its entries when it opens
            foreach (ToolStripItem top in mainMenu.Items)
            {
                var m = top as ToolStripMenuItem;
                if (m != null) m.DropDownOpening += (s, e) => RefreshMenus();
            }
            ThemeDropDowns(mainMenu.Items);

            //the menu is the last child: it docks first, so it is the top-most bar, above the toolbar
            Controls.Add(mainMenu);
            MainMenuStrip = mainMenu;
        }

        private ToolStripButton WindowButton(string glyph, string tip, Action run)
        {
            var b = new ToolStripButton(glyph);
            b.Alignment = ToolStripItemAlignment.Right;
            b.DisplayStyle = ToolStripItemDisplayStyle.Text;
            b.Font = new Font("Segoe MDL2 Assets", 9f); //the system's own caption glyphs
            b.AutoSize = false;
            b.Size = new Size(46, 31);
            b.Margin = Padding.Empty;
            b.Padding = Padding.Empty;
            b.ToolTipText = tip;
            b.Click += (s, e) => run();
            return b;
        }

        private void UpdateWindowButtons()
        {
            if (winMaxButton == null) return;
            var max = WindowState == FormWindowState.Maximized;
            winMaxButton.Text = max ? "\uE923" : "\uE922";
            winMaxButton.ToolTipText = max ? "Restore" : "Maximize";
        }

        private void UpdateMenuTitle()
        {
            var pf = (ProjectForm != null) ? ProjectForm.CurrentProjectFile : null;
            var name = (pf != null) ? pf.Name : null;
            var t = string.IsNullOrEmpty(name) ? "No project" : name;
            if (menuTitleLabel != null)
            {
                var title = t + " \u2014 CodeWalker";
                if (menuTitleLabel.Text != title) menuTitleLabel.Text = title;
            }
            if (projectButton != null && projectButton.Text != t) projectButton.Text = t;
        }

        private void RefreshMenus()
        {
            foreach (var r in menuRefreshers) r();
        }


        //------------------------------------------------------------------ the menus

        private ToolStripMenuItem BuildFileMenu()
        {
            var m = new ToolStripMenuItem("&File");
            var n = Sub(m, "&New", "Ctrl+N");
            Mirror(ToolbarNewButton.DropDownItems, n.DropDownItems);
            var o = Sub(m, "&Open", "Ctrl+O");
            Mirror(ToolbarOpenButton.DropDownItems, o.DropDownItems);
            m.DropDownItems.Add(new ToolStripSeparator());
            Cmd(m, "&Save", "Ctrl+S", ToolbarSaveButton, () => ToolbarSaveButton_Click(ToolbarSaveButton, EventArgs.Empty));
            Cmd(m, "Save &all", "Ctrl+Shift+S", ToolbarSaveAllButton, () => ToolbarSaveAllButton_Click(ToolbarSaveAllButton, EventArgs.Empty));
            m.DropDownItems.Add(new ToolStripSeparator());
            Cmd(m, "E&xit", null, null, () => Close());
            return m;
        }

        private ToolStripMenuItem BuildEditMenu()
        {
            var m = new ToolStripMenuItem("&Edit");
            Cmd(m, "&Undo", "Ctrl+Z", ToolbarUndoButton, () => ToolbarUndoButton_ButtonClick(ToolbarUndoButton, EventArgs.Empty));
            Cmd(m, "&Redo", "Ctrl+Y", ToolbarRedoButton, () => ToolbarRedoButton_ButtonClick(ToolbarRedoButton, EventArgs.Empty));
            m.DropDownItems.Add(new ToolStripSeparator());
            Cmd(m, "&Copy", "Ctrl+C", ToolbarCopyButton, () => ToolbarCopyButton_Click(ToolbarCopyButton, EventArgs.Empty));
            Cmd(m, "&Paste", "Ctrl+V", ToolbarPasteButton, () => ToolbarPasteButton_Click(ToolbarPasteButton, EventArgs.Empty));
            Cmd(m, "&Add item", null, ToolbarAddItemButton, () => ToolbarAddItemButton_Click(ToolbarAddItemButton, EventArgs.Empty));
            Cmd(m, "&Delete item", "Del", ToolbarDeleteItemButton, () => ToolbarDeleteItemButton_Click(ToolbarDeleteItemButton, EventArgs.Empty));
            m.DropDownItems.Add(new ToolStripSeparator());
            var sel = Sub(m, "&Select objects", null);
            Mirror(ToolbarSelectButton.DropDownItems, sel.DropDownItems);
            return m;
        }

        private ToolStripMenuItem BuildViewMenu()
        {
            var m = new ToolStripMenuItem("&View");
            var disp = Sub(m, "&Display", null);
            if (ToolbarViewOptionsButton != null) Mirror(ToolbarViewOptionsButton.DropDownItems, disp.DropDownItems);
            var cam = Sub(m, "&Camera", null);
            Mirror(ToolbarCameraModeButton.DropDownItems, cam.DropDownItems);
            var space = Sub(m, "Transform &space", null);
            Mirror(ToolbarTransformSpaceButton.DropDownItems, space.DropDownItems);
            var snap = Sub(m, "S&nap", null);
            Mirror(ToolbarSnapButton.DropDownItems, snap.DropDownItems);
            m.DropDownItems.Add(new ToolStripSeparator());
            Check(m, "&Status bar", () => StatusBarCheckBox.Checked, v => StatusBarCheckBox.Checked = v);
            Check(m, "Error &console", () => ErrorConsoleCheckBox.Checked, v => ErrorConsoleCheckBox.Checked = v);
            return m;
        }

        private ToolStripMenuItem BuildWorldMenu()
        {
            var m = new ToolStripMenuItem("&World");
            Check(m, "Load &GTA map", () => loadGtaCheck == null || loadGtaCheck.Checked, v => { if (loadGtaCheck != null) loadGtaCheck.Checked = v; });
            Check(m, "&Render GTA map", () => renderGtaCheck == null || renderGtaCheck.Checked, v => { if (renderGtaCheck != null) renderGtaCheck.Checked = v; },
                () => loadGtaCheck == null || loadGtaCheck.Checked); //what isn't loaded can't be drawn
            m.DropDownItems.Add(new ToolStripSeparator());
            Go(m, "&Time of day and weather...", OptionsTabPage, OptionsLightingTabPage);
            Go(m, "&Streaming and LOD...", ViewTabPage, ViewWorldTabPage);
            Go(m, "&Ymaps to load...", ViewTabPage, ViewYmapsTabPage);
            Go(m, "&Markers and locator...", MarkersTabPage, null);
            return m;
        }

        private ToolStripMenuItem BuildWindowMenu()
        {
            var m = new ToolStripMenuItem("W&indow");
            Check(m, "&Left panel (projects, world, RPF, bookmarks)", () => leftDock.Visible, v => SetDockVisible(true, v));
            Check(m, "&Right panel (selection, inspector, environment)", () => rightDock.Visible, v => SetDockVisible(false, v));
            m.DropDownItems.Add(new ToolStripSeparator());
            Go(m, "&Inspector", SelectionTabPage, null);
            Go(m, "&Environment", OptionsTabPage, OptionsGeneralTabPage);
            m.DropDownItems.Add(new ToolStripSeparator());
            Cmd(m, "Selection &info window", null, ToolbarInfoWindowButton, () => ToolbarInfoWindowButton_Click(ToolbarInfoWindowButton, EventArgs.Empty));
            Cmd(m, "&Project window", null, ToolbarProjectWindowButton, () => ToolbarProjectWindowButton_Click(ToolbarProjectWindowButton, EventArgs.Empty));
            return m;
        }

        private ToolStripMenuItem BuildProjectMenu()
        {
            var m = new ToolStripMenuItem("&Project");
            Cmd(m, "&Project window", null, ToolbarProjectWindowButton, () => ToolbarProjectWindowButton_Click(ToolbarProjectWindowButton, EventArgs.Empty));
            m.DropDownItems.Add(new ToolStripSeparator());
            Cmd(m, "&New project", null, ToolbarNewProjectButton, () => ToolbarNewProjectButton_Click(ToolbarNewProjectButton, EventArgs.Empty));
            Cmd(m, "&Open project...", null, ToolbarOpenProjectButton, () => ToolbarOpenProjectButton_Click(ToolbarOpenProjectButton, EventArgs.Empty));
            m.DropDownItems.Add(new ToolStripSeparator());
            var n = Sub(m, "New &file in the project", null);
            foreach (ToolStripItem s in ToolbarNewButton.DropDownItems)
            {
                if (s == ToolbarNewProjectButton) continue; //that one is above
                MirrorOne(s, n.DropDownItems);
            }
            m.DropDownItems.Add(new ToolStripSeparator());
            Cmd(m, "&Save all", null, ToolbarSaveAllButton, () => ToolbarSaveAllButton_Click(ToolbarSaveAllButton, EventArgs.Empty));
            m.DropDownOpening += (s2, e2) => ListProjectFormCommands(m);
            return m;
        }

        //The File tab shows only the editors; the commands of the project's own menu (Open files, Save item, New entity, Ymap/Ytyp/Ybn...) are listed
        //here each time the menu opens (what is enabled and which of the file menus applies depends on the selected file).
        private void ListProjectFormCommands(ToolStripMenuItem m)
        {
            for (int i = m.DropDownItems.Count - 1; i >= 0; i--)
            {
                if ((m.DropDownItems[i].Tag as string) == "pfmenu") m.DropDownItems.RemoveAt(i);
            }
            var src = (ProjectForm != null && !ProjectForm.IsDisposed) ? ProjectForm.CommandMenu : null;
            if (src == null) return;
            var sep = new ToolStripSeparator { Tag = "pfmenu" };
            m.DropDownItems.Add(sep);
            foreach (ToolStripItem top in src.Items)
            {
                var t = top as ToolStripMenuItem;
                if (t == null || !t.Available) continue; //Available: Visible is false for everything while the strip itself is hidden
                var name = t.Text.Replace("&", "");
                if (name == "File") name = "Project files";
                else if (name == "Edit") name = "Edit item";
                else if (name == "View") name = "Project view";
                else if (name == "Tools") name = "Project tools";
                else if (name == "Options") name = "Project options";
                var sub = new ToolStripMenuItem(name) { Tag = "pfmenu" };
                CopyLive(t.DropDownItems, sub.DropDownItems);
                if (sub.DropDownItems.Count > 0) m.DropDownItems.Add(sub);
            }
        }

        //a copy of a menu as it is now; each entry clicks the original
        private void CopyLive(ToolStripItemCollection src, ToolStripItemCollection dst)
        {
            foreach (ToolStripItem s in src)
            {
                if (!s.Available) continue;
                if (s is ToolStripSeparator)
                {
                    if (dst.Count > 0 && !(dst[dst.Count - 1] is ToolStripSeparator)) dst.Add(new ToolStripSeparator());
                    continue;
                }
                var smi = s as ToolStripMenuItem;
                var mi = new ToolStripMenuItem(s.Text) { Enabled = s.Enabled, Image = s.Image };
                if (smi != null) { mi.Checked = smi.Checked; mi.ShortcutKeyDisplayString = smi.ShortcutKeyDisplayString ?? (smi.ShortcutKeys != Keys.None ? new KeysConverter().ConvertToString(smi.ShortcutKeys) : null); }
                var sub = smi != null ? smi.DropDownItems : null;
                if (sub != null && sub.Count > 0) CopyLive(sub, mi.DropDownItems);
                else mi.Click += (a, b2) => s.PerformClick();
                dst.Add(mi);
            }
            if (dst.Count > 0 && dst[dst.Count - 1] is ToolStripSeparator) dst.RemoveAt(dst.Count - 1);
        }

        private ToolStripMenuItem BuildToolsMenu()
        {
            var m = new ToolStripMenuItem("&Tools");
            Mirror(ToolsMenu.Items, m.DropDownItems);
            return m;
        }

        private ToolStripMenuItem BuildHelpMenu()
        {
            var m = new ToolStripMenuItem("&Help");
            Cmd(m, "&About CodeWalker...", null, null, () => AboutButton_Click(this, EventArgs.Empty));
            return m;
        }


        //------------------------------------------------------------------ the menu bar is the title bar

        //The system title bar is gone: the window's client area starts at its top edge, and the menu bar takes its place. The borders on
        //the other three sides stay the system's, so resizing, snapping, the shadow and the system menu all keep working.
        private const int WM_NCCALCSIZE = 0x0083;
        private const int WM_NCHITTEST = 0x0084;
        private const int HTCLIENT = 1, HTCAPTION = 2, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14;
        private const int SM_CYFRAME = 33, SM_CXPADDEDBORDER = 92;

        [StructLayout(LayoutKind.Sequential)]
        private struct NcRect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct NcCalcSizeParams { public NcRect R0, R1, R2; public IntPtr Pos; }

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        protected override void WndProc(ref Message m)
        {
            if (mainMenu != null && FormBorderStyle == FormBorderStyle.Sizable)
            {
                if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
                {
                    var p = (NcCalcSizeParams)Marshal.PtrToStructure(m.LParam, typeof(NcCalcSizeParams));
                    int top = p.R0.Top;
                    base.WndProc(ref m); //left, right and bottom as the system wants them
                    p = (NcCalcSizeParams)Marshal.PtrToStructure(m.LParam, typeof(NcCalcSizeParams));
                    //a maximized window is laid out beyond the screen by the width of its frame
                    p.R0.Top = (WindowState == FormWindowState.Maximized) ? top + GetSystemMetrics(SM_CYFRAME) + GetSystemMetrics(SM_CXPADDEDBORDER) : top;
                    Marshal.StructureToPtr(p, m.LParam, false);
                    m.Result = IntPtr.Zero;
                    return;
                }
                if (m.Msg == WM_NCHITTEST)
                {
                    base.WndProc(ref m);
                    if (m.Result.ToInt32() == HTCLIENT)
                    {
                        long lp = m.LParam.ToInt64();
                        var pt = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                        if (WindowState == FormWindowState.Normal && pt.Y < 5) //the top edge: resize
                            m.Result = (IntPtr)(pt.X < 10 ? HTTOPLEFT : (pt.X >= ClientSize.Width - 10 ? HTTOPRIGHT : HTTOP));
                        else if (pt.Y < mainMenu.Bottom) //the bar where it holds no menu or button: drag to move, double click to maximize
                            m.Result = (IntPtr)HTCAPTION;
                    }
                    return;
                }
            }
            base.WndProc(ref m);
        }


        //------------------------------------------------------------------ building blocks

        private ToolStripMenuItem Sub(ToolStripMenuItem parent, string text, string shortcut)
        {
            var mi = new ToolStripMenuItem(text);
            if (shortcut != null) mi.ShortcutKeyDisplayString = shortcut;
            parent.DropDownItems.Add(mi);
            return mi;
        }

        //an entry that does something; follows the enabled state of the toolbar button it stands for
        private void Cmd(ToolStripMenuItem parent, string text, string shortcut, ToolStripItem like, Action run)
        {
            var mi = Sub(parent, text, shortcut);
            mi.Click += (s, e) => run();
            if (like != null) menuRefreshers.Add(() => mi.Enabled = like.Enabled);
        }

        //an entry with a check mark, bound to a getter/setter (usually a check box of the Tools panel)
        private void Check(ToolStripMenuItem parent, string text, Func<bool> get, Action<bool> set, Func<bool> enabled = null)
        {
            var mi = Sub(parent, text, null);
            mi.Click += (s, e) => { set(!get()); mi.Checked = get(); };
            menuRefreshers.Add(() => { mi.Checked = get(); if (enabled != null) mi.Enabled = enabled(); });
        }

        //an entry that opens the Tools panel on a page
        private void Go(ToolStripMenuItem parent, string text, TabPage page, TabPage sub)
        {
            var mi = Sub(parent, text, null);
            mi.Click += (s, e) => ShowToolsPage(page, sub);
        }

        /// <summary>Colour theme, chosen in Settings: this window changes at once, the Project window too when it is open. Without one only the setting is saved.</summary>
        public bool ApplyProjectTheme(string theme)
        {
            ApplyMainTheme(theme);
            if (ProjectForm != null && !ProjectForm.IsDisposed) return ProjectForm.ChangeTheme(theme);
            CodeWalker.Properties.Settings.Default.ProjectWindowTheme = theme;
            CodeWalker.Properties.Settings.Default.Save();
            return true;
        }

        //menu entry -> the toolbar item it copies (its icon follows the original)
        private readonly Dictionary<ToolStripItem, ToolStripItem> mirrorSource = new Dictionary<ToolStripItem, ToolStripItem>();

        //copy a drop-down of the toolbar (or the Tools menu) into a menu; each copy clicks the original and re-reads its state
        private void Mirror(ToolStripItemCollection src, ToolStripItemCollection dst)
        {
            foreach (ToolStripItem s in src) MirrorOne(s, dst);
        }

        private void MirrorOne(ToolStripItem s, ToolStripItemCollection dst)
        {
            if (s is ToolStripSeparator) { dst.Add(new ToolStripSeparator()); return; }

            var mi = new ToolStripMenuItem(s.Text);
            var smi = s as ToolStripMenuItem;
            var isHeader = s.GetType() == typeof(ToolStripLabel); //a group title inside a list of check items
            if (isHeader)
            {
                mi.Enabled = false;
                mi.Font = new Font(mi.Font, FontStyle.Bold);
                dst.Add(mi);
                return;
            }

            mi.Image = s.Image;
            mirrorSource[mi] = s;
            var tip = Regex.Match(s.ToolTipText ?? "", @"\(([^()]*)\)\s*$"); //"New... (Ctrl+N)" -> shows Ctrl+N
            if (tip.Success && tip.Groups[1].Value.IndexOf("Ctrl", StringComparison.OrdinalIgnoreCase) >= 0) mi.ShortcutKeyDisplayString = tip.Groups[1].Value;

            var sub = (s as ToolStripDropDownItem != null) ? ((ToolStripDropDownItem)s).DropDownItems : null;
            if (sub != null && sub.Count > 0)
            {
                Mirror(sub, mi.DropDownItems);
            }
            else
            {
                mi.Click += (a, b) => { s.PerformClick(); RefreshMenus(); };
            }

            menuRefreshers.Add(() =>
            {
                mi.Enabled = s.Enabled;
                if (mi.Text != s.Text) mi.Text = s.Text;
                if (smi != null) mi.Checked = smi.Checked;
            });
            dst.Add(mi);
        }
    }
}
