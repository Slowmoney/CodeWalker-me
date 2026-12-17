using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker
{
    //The toolbar, laid out as in the interface mock-up (groups left to right, thin separators between them):
    //
    //  [New v][Open v][Save][Save all] | [project v] | [Select v][Move][Rotate][Scale][Space v][Snap v] | [Undo v][Redo v] | [Add][Delete][Copy][Paste] | [Panels v][Display v][Problems]  ....  [time of day][camera v]
    //
    //The buttons are the ones the form always had (same objects, same handlers, same shortcuts); what is new is their order, their icons
    //(line icons that follow the bar's colours), the dark look, and five entries that were only reachable through the Tools panel before:
    //the project drop-down, Panels, Problems, the time of day and the camera mode on the right.
    public partial class WorldForm
    {
        private ToolStripDropDownButton projectButton;
        private ToolStripButton timeButton;

        private static readonly Size ToolbarIconSize = new Size(18, 18);

        //which icon each item shows, so that a colour theme change can draw it again in the new text colour
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ToolStripItem, string> iconNames = new System.Runtime.CompilerServices.ConditionalWeakTable<ToolStripItem, string>();

        private static void SetIcon(ToolStripItem item, string name)
        {
            iconNames.Remove(item); iconNames.Add(item, name);
            item.Image = LineIcons.Get(name, ToolbarIconSize.Width, TopBarTheme.Text);
            item.ImageScaling = ToolStripItemImageScaling.None;
        }

        private void InitToolbarLayout()
        {
            var font = new Font("Segoe UI", 9f);
            Toolbar.Font = font;
            TopBarTheme.Apply(Toolbar);
            Toolbar.BackColor = TopBarTheme.ToolBar;
            Toolbar.GripStyle = ToolStripGripStyle.Hidden;
            Toolbar.ImageScalingSize = ToolbarIconSize;
            Toolbar.Padding = new Padding(8, 0, 8, 0);
            Toolbar.AutoSize = false;
            ToolbarPanel.BackColor = TopBarTheme.ToolBar;
            ToolbarPanel.Height = 40;

            //icons (the old ones were 16px colour bitmaps)
            SetIcon(ToolbarNewButton, "newf");
            SetIcon(ToolbarOpenButton, "open");
            SetIcon(ToolbarSaveButton, "save");
            SetIcon(ToolbarSaveAllButton, "saveall");
            SetIcon(ToolbarSelectButton, "cursor");
            SetIcon(ToolbarMoveButton, "move");
            SetIcon(ToolbarRotateButton, "rotate");
            SetIcon(ToolbarScaleButton, "scale");
            SetIcon(ToolbarTransformSpaceButton, Widget != null && Widget.ObjectSpace ? "local" : "world");
            SetIcon(ToolbarSnapButton, "snap");
            SetIcon(ToolbarUndoButton, "undo");
            SetIcon(ToolbarRedoButton, "redo");
            SetIcon(ToolbarAddItemButton, "plus");
            SetIcon(ToolbarDeleteItemButton, "trash");
            SetIcon(ToolbarCopyButton, "copy");
            SetIcon(ToolbarPasteButton, "paste");
            SetIcon(ToolbarCameraModeButton, "camera");
            if (ToolbarViewOptionsButton != null) SetIcon(ToolbarViewOptionsButton, "eye");

            //new entries
            projectButton = new ToolStripDropDownButton();
            projectButton.Name = "ToolbarProjectSelector";
            projectButton.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            projectButton.TextImageRelation = TextImageRelation.ImageBeforeText;
            projectButton.ToolTipText = "The project that is open (the project window has the files)";
            SetIcon(projectButton, "project");
            projectButton.DropDownItems.Add(MenuEntry("&Project window", () => ToolbarProjectWindowButton_Click(ToolbarProjectWindowButton, EventArgs.Empty)));
            projectButton.DropDownItems.Add(new ToolStripSeparator());
            projectButton.DropDownItems.Add(MenuEntry("&New project", () => ToolbarNewProjectButton_Click(ToolbarNewProjectButton, EventArgs.Empty)));
            projectButton.DropDownItems.Add(MenuEntry("&Open project...", () => ToolbarOpenProjectButton_Click(ToolbarOpenProjectButton, EventArgs.Empty)));
            projectButton.DropDownItems.Add(new ToolStripSeparator());
            projectButton.DropDownItems.Add(MenuEntry("Save &all", () => ToolbarSaveAllButton_Click(ToolbarSaveAllButton, EventArgs.Empty)));
            UpdateMenuTitle();

            var panelsButton = new ToolStripDropDownButton();
            panelsButton.Name = "ToolbarPanelsButton";
            panelsButton.DisplayStyle = ToolStripItemDisplayStyle.Image;
            panelsButton.ToolTipText = "Panels and windows";
            SetIcon(panelsButton, "layout");
            var win = BuildWindowMenu(); //the same entries as the Window menu, with a second set of items for this button
            while (win.DropDownItems.Count > 0)
            {
                var it = win.DropDownItems[0];
                win.DropDownItems.Remove(it);
                panelsButton.DropDownItems.Add(it);
            }
            panelsButton.DropDownOpening += (s, e) => RefreshMenus();

            var problemsButton = new ToolStripButton();
            problemsButton.Name = "ToolbarProblemsButton";
            problemsButton.DisplayStyle = ToolStripItemDisplayStyle.Image;
            problemsButton.ToolTipText = "Problems: open the checks of the project";
            SetIcon(problemsButton, "warn");
            problemsButton.Click += (s, e) =>
            {
                if (ProjectForm == null) ShowProjectForm();
                if (ProjectForm != null) ProjectForm.ShowProblemsPanel(false);
            };

            timeButton = new ToolStripButton();
            timeButton.Name = "ToolbarTimeButton";
            timeButton.Alignment = ToolStripItemAlignment.Right;
            timeButton.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            timeButton.ToolTipText = "Time of day (opens the lighting options)";
            SetIcon(timeButton, "sun");
            timeButton.Click += (s, e) => ShowToolsPage(OptionsTabPage, OptionsLightingTabPage);
            UpdateToolbarTime();

            ToolbarCameraModeButton.Alignment = ToolStripItemAlignment.Right;
            ToolbarCameraModeButton.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            ToolbarCameraModeButton.TextImageRelation = TextImageRelation.ImageBeforeText;
            UpdateCameraModeText("Perspective");

            //the old bar's own items go out (they stay alive: the menus and handlers still use them); then the new order goes in
            var oldItems = new List<ToolStripItem>();
            foreach (ToolStripItem it in Toolbar.Items) oldItems.Add(it);
            foreach (var it in oldItems) Toolbar.Items.Remove(it);

            ToolbarInfoWindowButton.Visible = false; //these two are in the Panels menu now
            ToolbarProjectWindowButton.Visible = false;

            Func<ToolStripSeparator> sep = () => new ToolStripSeparator();
            var order = new List<ToolStripItem>
            {
                ToolbarNewButton, ToolbarOpenButton, ToolbarSaveButton, ToolbarSaveAllButton, sep(),
                projectButton, sep(),
                ToolbarSelectButton, ToolbarMoveButton, ToolbarRotateButton, ToolbarScaleButton, ToolbarTransformSpaceButton, ToolbarSnapButton, sep(),
                ToolbarUndoButton, ToolbarRedoButton, sep(),
                ToolbarAddItemButton, ToolbarDeleteItemButton, ToolbarCopyButton, ToolbarPasteButton, sep(),
                panelsButton,
            };
            if (ToolbarViewOptionsButton != null) order.Add(ToolbarViewOptionsButton);
            order.Add(problemsButton);
            //right-aligned entries stack from the right edge, in the order they are added
            order.Add(BuildRenderLookButton());
            order.Add(ToolbarCameraModeButton);
            order.Add(timeButton);
            order.Add(ToolbarInfoWindowButton);
            order.Add(ToolbarProjectWindowButton);
            foreach (var it in order)
            {
                if (it is ToolStripButton || it is ToolStripSplitButton || it is ToolStripDropDownButton) it.Padding = new Padding(3, 0, 3, 0);
                it.Margin = new Padding(1, 0, 1, 0);
                Toolbar.Items.Add(it);
            }

            ThemeDropDowns(Toolbar.Items);
        }

        private ToolStripMenuItem MenuEntry(string text, Action run)
        {
            var mi = new ToolStripMenuItem(text);
            mi.Click += (s, e) => run();
            return mi;
        }

        private void UpdateToolbarTime()
        {
            if (timeButton == null) return;
            var t = TimeOfDayLabel.Text;
            if (timeButton.Text != t) timeButton.Text = t;
        }

        private void UpdateCameraModeText(string mode)
        {
            if (ToolbarCameraModeButton.Text != mode) ToolbarCameraModeButton.Text = mode;
        }

        //give every drop-down below these items the dark look (a drop-down doesn't take it from its bar by itself)
        private void ThemeDropDowns(ToolStripItemCollection items)
        {
            foreach (ToolStripItem it in items)
            {
                var d = it as ToolStripDropDownItem;
                if (d == null) continue;
                d.DropDown.Renderer = new TopBarRenderer();
                d.DropDown.BackColor = TopBarTheme.DropDown;
                d.DropDown.ForeColor = TopBarTheme.Text;
                d.DropDown.Font = new Font("Segoe UI", 9f);
                ThemeDropDowns(d.DropDownItems);
            }
        }
    }
}
