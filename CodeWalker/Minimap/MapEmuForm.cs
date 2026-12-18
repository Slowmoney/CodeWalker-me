using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace CodeWalker.Minimap
{
    /// <summary>
    /// The map emulator: the resources the project lists (left), the radar / pause map / interior views (right) and what is needed to make the
    /// map work (below). Everything it shows comes from the model's snapshot; the window only paints it.
    /// </summary>
    public sealed class MapEmuForm : Form
    {
        private readonly MapEmuModel model;
        private readonly ToolStrip toolbar;
        private readonly Label status;
        public TreeView ResourceTree { get; private set; }
        public ListView FindingsList { get; private set; }
        public TabControl Tabs { get; private set; }
        public RadarCanvas Radar { get; private set; }
        public CheckBox AlwaysCheck { get; private set; }
        public PauseCanvas Pause { get; private set; }
        public ListView InteriorList { get; private set; }
        public TextBox InteriorLog { get; private set; }
        public ListBox InteriorFloors { get; private set; }
        public MapInteriorView InteriorView { get { return interiorView; } }

        private sealed class FloorItem
        {
            public string Level; public int FloorId;
            public override string ToString() { return Level + "  (floorId " + FloorId + ")"; }
        }
        private MapInteriorView interiorView;
        private readonly Label pauseStatus = new Label { Dock = DockStyle.Bottom, Height = 18, Padding = new Padding(4, 2, 4, 0) };
        private readonly Label radarStatus = new Label { Dock = DockStyle.Bottom, Height = 18, Padding = new Padding(4, 2, 4, 0) };

        public MapEmuForm(MapEmuModel model)
        {
            this.model = model;
            Text = "Map emulator";
            ClientSize = new Size(1100, 720);
            StartPosition = FormStartPosition.CenterParent;

            toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
            var addFiles = new ToolStripButton("Add files...");
            var addFolder = new ToolStripButton("Add folder...");
            var remove = new ToolStripButton("Remove from project");
            var refresh = new ToolStripButton("Refresh");
            var exportCsv = new ToolStripButton("Export CSV...");
            toolbar.Items.AddRange(new ToolStripItem[] { addFiles, addFolder, remove, new ToolStripSeparator(), refresh, exportCsv });
            exportCsv.Click += (s, e) => ExportCsv();
            addFiles.Click += (s, e) => AddFiles();
            addFolder.Click += (s, e) => AddFolder();
            remove.Click += (s, e) => RemoveSelected();
            refresh.Click += (s, e) => model.Rebuild();

            ResourceTree = new TreeView { Dock = DockStyle.Fill, HideSelection = false };

            Tabs = new TabControl { Dock = DockStyle.Fill };
            foreach (var name in new[] { "Radar", "Pause map", "Interior" })
            {
                var page = new TabPage(name);
                Tabs.TabPages.Add(page);
            }
            BuildRadarTab(Tabs.TabPages[0]);
            BuildPauseTab(Tabs.TabPages[1]);
            BuildInteriorTab(Tabs.TabPages[2]);

            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterDistance = 300 };   //the tree keeps its width, the picture gets the rest
            split.Panel1.Controls.Add(ResourceTree);
            split.Panel2.Controls.Add(Tabs);

            FindingsList = new ListView { Dock = DockStyle.Bottom, Height = 220, View = View.Details, FullRowSelect = true, GridLines = true, HideSelection = false };
            FindingsList.Columns.Add("Level", 70);
            FindingsList.Columns.Add("Check", 170);
            FindingsList.Columns.Add("What is needed", 760);
            FindingsList.Columns.Add("", 80);

            status = new Label { Dock = DockStyle.Bottom, Height = 20, Padding = new Padding(6, 3, 6, 0), Text = "Reading the map resources..." };

            Controls.Add(split);
            Controls.Add(FindingsList);
            Controls.Add(status);
            Controls.Add(toolbar);

            model.Changed += OnModelChanged;
            Shown += (s, e) =>
            {
                try { split.SplitterDistance = 300; } catch (Exception) { }   //the distance given before the window had its size is clipped
                model.Rebuild();
            };
            Activated += (s, e) => model.RebuildIfFilesChanged();   //looks at the folders on a worker thread: a big stream folder must not stall the window
            FormClosed += (s, e) => model.Changed -= OnModelChanged;
        }

        private void BuildRadarTab(TabPage page)
        {
            Radar = new RadarCanvas { Dock = DockStyle.Fill };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 28, WrapContents = false, Padding = new Padding(2) };
            var bitmap = new CheckBox { Text = "Raster", Checked = true, AutoSize = true };
            var vector = new CheckBox { Text = "Vector", Checked = true, AutoSize = true };
            var always = new CheckBox { Text = "bAlwaysDrawBitmap (local, not saved)", Checked = Radar.AlwaysDrawBitmap, AutoSize = true };
            AlwaysCheck = always;
            Radar.AlwaysDrawBitmapChanged += () => always.Checked = Radar.AlwaysDrawBitmap;   //a new ymt changes the value: the box shows it
            var rotate = new Button { Text = "Rotate 15\u00b0", AutoSize = true };
            bitmap.CheckedChanged += (s, e) => Radar.ShowBitmap = bitmap.Checked;
            vector.CheckedChanged += (s, e) => Radar.ShowVector = vector.Checked;
            always.CheckedChanged += (s, e) => Radar.AlwaysDrawBitmap = always.Checked;
            rotate.Click += (s, e) => Radar.Rotate(15);
            bar.Controls.AddRange(new Control[] { bitmap, vector, always, rotate });
            Radar.StatusChanged += () => radarStatus.Text = Radar.StatusText + "   (drag: move, wheel: zoom, R: rotate)";
            page.Controls.Add(Radar);
            page.Controls.Add(radarStatus);
            page.Controls.Add(bar);
            Radar.SetModel(model);
        }

        private void BuildPauseTab(TabPage page)
        {
            Pause = new PauseCanvas { Dock = DockStyle.Fill };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 28, WrapContents = false, Padding = new Padding(2) };
            var minus = new Button { Text = "-", Width = 28 };
            var plus = new Button { Text = "+", Width = 28 };
            var vector = new CheckBox { Text = "Vector (when the ymt draws it)", Checked = true, AutoSize = true };
            minus.Click += (s, e) => { if (Pause.ZoomSteps != null) Pause.StepZoom(-1); else Pause.ZoomAt(new PointF(Pause.Width / 2f, Pause.Height / 2f), 1f / 1.5f); };
            plus.Click += (s, e) => { if (Pause.ZoomSteps != null) Pause.StepZoom(+1); else Pause.ZoomAt(new PointF(Pause.Width / 2f, Pause.Height / 2f), 1.5f); };
            vector.CheckedChanged += (s, e) => Pause.ShowVector = vector.Checked;
            bar.Controls.AddRange(new Control[] { minus, plus, vector });
            Pause.StatusChanged += () => pauseStatus.Text = Pause.StatusText;
            page.Controls.Add(Pause);
            page.Controls.Add(pauseStatus);
            page.Controls.Add(bar);
            Pause.SetModel(model);
        }

        private void BuildInteriorTab(TabPage page)
        {
            InteriorList = new ListView { Dock = DockStyle.Left, Width = 320, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
            InteriorList.Columns.Add("MLO", 150);
            InteriorList.Columns.Add("Movie", 90);
            InteriorList.Columns.Add("Floors", 70);
            InteriorFloors = new ListBox { Dock = DockStyle.Right, Width = 140 };
            InteriorLog = new TextBox { Dock = DockStyle.Bottom, Height = 90, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font(FontFamily.GenericMonospace, 8.5f) };
            interiorView = new MapInteriorView { Dock = DockStyle.Fill };
            page.Controls.Add(interiorView);
            page.Controls.Add(InteriorFloors);
            page.Controls.Add(InteriorLog);
            page.Controls.Add(InteriorList);
            InteriorList.SelectedIndexChanged += (s, e) => ShowInterior();
            InteriorFloors.SelectedIndexChanged += (s, e) => ShowFloor();
        }

        private void FillInteriors()
        {
            var list = model.Interiors ?? new MapInterior[0];
            var keep = (InteriorList.SelectedItems.Count > 0) ? ((MapInterior)InteriorList.SelectedItems[0].Tag).Hash : 0u;
            InteriorList.BeginUpdate();
            try
            {
                InteriorList.Items.Clear();
                foreach (var i in list)
                {
                    var it = new ListViewItem(new[] { i.Name, i.Movie.Source == MapSource.Missing ? "[missing]" : "[" + i.Movie.Source.ToString().ToLowerInvariant() + "]", string.Join(",", i.Floors) }) { Tag = i };
                    if (i.Movie.Source == MapSource.Missing) it.ForeColor = Color.Firebrick;
                    InteriorList.Items.Add(it);
                    if (i.Hash == keep) it.Selected = true;
                }
            }
            finally { InteriorList.EndUpdate(); }
        }

        private void ShowInterior()
        {
            InteriorFloors.Items.Clear();
            if (InteriorList.SelectedItems.Count == 0) { interiorView.Stop(); InteriorLog.Text = ""; return; }
            var i = (MapInterior)InteriorList.SelectedItems[0].Tag;
            foreach (var f in i.Floors) InteriorFloors.Items.Add(new FloorItem { Level = MapInteriors.LevelName(f), FloorId = f });
            if (i.Movie.Source == MapSource.Missing) { interiorView.Stop(); InteriorLog.Text = i.Movie.Name + " is not in the project: nothing to play."; return; }
            try
            {
                var file = CodeWalker.Gfx.GfxFile.Load(i.Movie.Read(), i.Movie.Path);
                interiorView.Play(file, "INT" + i.Hash);
                InteriorLog.Text = string.Join(Environment.NewLine, interiorView.Movie.Output);
                //the game switches a floor on itself (it sets _alpha of level_N); here the first floor of the MLO is on at once, the list picks another
                if (InteriorFloors.Items.Count > 0) InteriorFloors.SelectedIndex = 0; else interiorView.ShowFloor(null);
            }
            catch (Exception ex)
            {
                interiorView.Stop();
                InteriorLog.Text = i.Movie.Name + " cannot be played: " + ex.Message;
            }
        }

        private void ShowFloor()
        {
            var item = InteriorFloors.SelectedItem as FloorItem;
            if (item == null) return;
            if (!interiorView.ShowFloor(item.Level))
                InteriorLog.Text += Environment.NewLine + "the movie has no clip " + item.Level + " inside \"interior\": the game would show nothing for the floor " + item.FloorId + ".";
        }

        private void OnModelChanged()
        {
            try
            {
                if (IsDisposed) return;
                if (InvokeRequired) BeginInvoke(new Action(Fill)); else Fill();
            }
            catch (Exception) { } //the window was closed meanwhile
        }

        private static string GroupName(MapResourceKind k)
        {
            switch (k)
            {
                case MapResourceKind.RadarTile: return "Radar tiles";
                case MapResourceKind.PauseTile: return "Pause map tiles";
                case MapResourceKind.LodTile: return "Far zoom tile";
                case MapResourceKind.VectorTile: return "Vector tiles";
                case MapResourceKind.Archive: return "Archives";
                case MapResourceKind.Tunables: return "minimap.ymt";
                case MapResourceKind.ZoomData: return "mapZoomData.meta";
                case MapResourceKind.InteriorMovie: return "Interior movies";
                case MapResourceKind.FrameMovie: return "Frame movies";
            }
            return "Other";
        }

        private static string Where(MapResource r)
        {
            //the folder or the archive it comes from
            if (r.Source != MapSource.Project) return "";
            if (r.EntryPath != null) return System.IO.Path.GetFileName(r.Path);
            var dir = System.IO.Path.GetDirectoryName(r.Path ?? "");
            return string.IsNullOrEmpty(dir) ? "" : System.IO.Path.GetFileName(dir);
        }

        private void Fill()
        {
            var set = model.Resources;
            if (set == null) return;

            ResourceTree.BeginUpdate();
            try
            {
                ResourceTree.Nodes.Clear();
                foreach (var grp in set.All.GroupBy(r => GroupName(r.Kind)).OrderBy(g => g.Key))
                {
                    var node = ResourceTree.Nodes.Add(grp.Key + " (" + grp.Count() + ")");
                    foreach (var r in grp.OrderBy(x => x.Name))
                    {
                        var child = node.Nodes.Add(r.Name + "  [" + r.Source.ToString().ToLowerInvariant() + "]  " + Where(r));
                        child.Tag = r;
                        if (!string.IsNullOrEmpty(r.Note)) child.ToolTipText = r.Note;
                    }
                    node.Expand();
                }
            }
            finally { ResourceTree.EndUpdate(); }

            FillInteriors();

            var findings = model.Findings ?? new MapFinding[0];
            var items = new List<ListViewItem>();
            foreach (var f in findings.OrderBy(x => x.Level).ThenBy(x => x.Id))
            {
                var it = new ListViewItem(f.Level.ToString());
                it.SubItems.Add(f.Id);
                it.SubItems.Add(f.Text);
                it.SubItems.Add(f.Assumption ? "assumption" : "");
                it.Tag = f;
                it.ForeColor = (f.Level == FindingLevel.Error) ? Color.Firebrick : (f.Level == FindingLevel.Warning) ? Color.DarkGoldenrod : SystemColors.GrayText;
                items.Add(it);
            }
            FindingsList.BeginUpdate();
            try { FindingsList.Items.Clear(); FindingsList.Items.AddRange(items.ToArray()); }
            finally { FindingsList.EndUpdate(); }

            int e = findings.Count(x => x.Level == FindingLevel.Error), w = findings.Count(x => x.Level == FindingLevel.Warning);
            status.Text = set.All.Count + " resource(s), " + e + " error(s), " + w + " warning(s)" + (model.ProjectTunables ? ", minimap.ymt from the project" : ", the game's minimap.ymt values");
        }

        /// <summary>Saves the "what is needed" list as a CSV file that Excel opens.</summary>
        private void ExportCsv()
        {
            var findings = model.Findings ?? new MapFinding[0];
            if (findings.Count == 0) { status.Text = "Nothing to export yet: the list is empty"; return; }
            using (var dlg = new SaveFileDialog { Filter = "CSV file (*.csv)|*.csv", FileName = "map-emulator.csv", DefaultExt = "csv", Title = "Export what the map needs" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string err;
                if (CsvTable.TryWrite(dlg.FileName, MapFindingsCsv.Build(findings, System.Globalization.CultureInfo.CurrentCulture), out err))
                    status.Text = "Exported " + findings.Count + " line(s) to " + dlg.FileName;
                else
                {
                    status.Text = err;
                    MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void AddFiles()
        {
            var pf = model.Project;
            if (pf == null) { MessageBox.Show(this, "Open or create a project first.", Text); return; }
            using (var dlg = new OpenFileDialog { Multiselect = true, Title = "Add map resources", Filter = "Map resources|*.ytd;*.ydd;*.ymt;*.meta;*.gfx;*.rpf|All files|*.*" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                foreach (var f in dlg.FileNames) pf.AddMapResource(f);
            }
            model.Rebuild();
        }

        private void AddFolder()
        {
            var pf = model.Project;
            if (pf == null) { MessageBox.Show(this, "Open or create a project first.", Text); return; }
            //the same folder picker as the project window's Open folder: the Explorer one, several folders at once
            using (var dlg = new FolderBrowserDialog { Description = "Folders with map resources (searched with their sub folders)" })
            {
                string[] folders;
                if (dlg.ShowDialogMulti(out folders) != DialogResult.OK) return;
                if ((folders == null) || (folders.Length == 0)) return;
                foreach (var f in folders) pf.AddMapResource(f);
            }
            model.Rebuild();
        }

        private void RemoveSelected()
        {
            var pf = model.Project;
            var r = ResourceTree.SelectedNode?.Tag as MapResource;
            if ((pf == null) || (r == null)) return;
            //only what was listed itself can be removed: the file (or the archive); a file inside a listed folder is removed by removing the folder
            if (!pf.RemoveMapResource(r.Path))
                MessageBox.Show(this, r.Name + " comes from a listed folder or archive: remove that from the project instead.", Text);
            model.Rebuild();
        }
    }
}
