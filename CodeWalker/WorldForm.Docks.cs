using CodeWalker.GameFiles;
using CodeWalker.Project;
using CodeWalker.World;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace CodeWalker
{
    //The old floating "Tools" panel (View / Markers / Selection / Options tabs over the 3D view) is gone. Its controls are the same objects,
    //moved into two docks next to the view, laid out as in the interface mock-up:
    //
    //  left dock:   Projects | World | RPF | Bookmarks
    //  right dock:  Selection (mode, name)
    //               Inspector | Environment
    //
    //Nothing was re-implemented: every check box, slider and property grid is the old control with its old handler, so settings, the
    //toolbar's display menu and the MCP tools still see them. The dock only decides where they sit and how they look.
    public partial class WorldForm
    {
        private TabbedDock leftDock, rightDock;
        private Splitter leftSplit, rightSplit;
        private SectionList envList;
        private SectionList bookmarksList;
        private readonly Dictionary<string, Section> envSections = new Dictionary<string, Section>();
        private int tabProjects, tabWorld, tabRpf, tabBookmarks, tabInspector, tabEnvironment;

        private TreeView projTree, rpfTree;
        private TextBox projFilter, rpfFilter;
        private string projSignature = "";
        private Label projHint;
        private Timer dockTimer;
        private ImageList dockIcons;

        private void InitDocks()
        {
            SuspendLayout();

            //the old panel can't come back: it is empty now. A one pixel button stays for what it always did: taking the keyboard focus away from text boxes
            ToolsPanel.Visible = false;
            ToolsPanel.VisibleChanged += (s, e) => { if (ToolsPanel.Visible) ToolsPanel.Visible = false; };
            ToolsPanelShowButton.Text = "";
            ToolsPanelShowButton.TabStop = false;
            ToolsPanelShowButton.Size = new Size(1, 1);
            ToolsPanelShowButton.Location = new Point(-4, -4);
            ToolsPanelShowButton.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            ToolsPanelShowButton.Visible = true;
            ToolsPanelShowButton.VisibleChanged += (s, e) => { if (!ToolsPanelShowButton.Visible) ToolsPanelShowButton.Visible = true; };

            dockIcons = new ImageList { ImageSize = new Size(16, 16), ColorDepth = ColorDepth.Depth32Bit };
            foreach (var n in new[] { "project", "folder", "file", "ymap", "ytyp", "ybn", "cube", "bulb", "marker" })
                dockIcons.Images.Add(n, LineIcons.Get(n, 16, DockUi.Text) ?? new Bitmap(16, 16));

            BuildLeftDock();
            BuildRightDock();

            leftSplit = new Splitter { Dock = DockStyle.Left, Width = 3, BackColor = DockUi.Line, MinSize = 180, MinExtra = 320 };
            rightSplit = new Splitter { Dock = DockStyle.Right, Width = 3, BackColor = DockUi.Line, MinSize = 220, MinExtra = 320 };

            //docking order: the highest child index docks first; the view (index 0) takes what is left
            Controls.Add(rightSplit);
            Controls.Add(rightDock);
            Controls.Add(leftSplit);
            Controls.Add(leftDock);
            Controls.SetChildIndex(renderPanel, 0);
            Controls.SetChildIndex(rightSplit, 1);
            Controls.SetChildIndex(rightDock, 2);
            Controls.SetChildIndex(leftSplit, 3);
            Controls.SetChildIndex(leftDock, 4);
            Controls.SetChildIndex(ToolbarPanel, 5);
            Controls.SetChildIndex(StatusStrip, 6);

            DockUi.Skin(leftDock);
            DockUi.Skin(rightDock);

            //status bar in the same colours
            StatusStrip.Renderer = new TopBarRenderer();
            StatusStrip.BackColor = TopBarTheme.MenuBar;
            StatusStrip.ForeColor = TopBarTheme.Text;
            foreach (ToolStripItem it in StatusStrip.Items) it.ForeColor = TopBarTheme.Text;
            StatusStrip.SizingGrip = false;

            ResumeLayout(true);

            dockTimer = new Timer { Interval = 1000 };
            dockTimer.Tick += (s, e) => { RefreshProjectTree(false); FillRpfTree(); };
            dockTimer.Start();
            RefreshProjectTree(true);
        }

        //------------------------------------------------------------------ left dock

        private void BuildLeftDock()
        {
            leftDock = new TabbedDock { Dock = DockStyle.Left, Width = 300 };
            tabProjects = leftDock.Add("Projects", "project", BuildProjectsTab());
            tabWorld = leftDock.Add("World", "world", BuildWorldTab());
            tabRpf = leftDock.Add("RPF", "folder", BuildRpfTab());
            tabBookmarks = leftDock.Add("Bookmarks", "marker", BuildBookmarksTab());
        }

        private Control BuildProjectsTab()
        {
            var p = new Panel { Dock = DockStyle.Fill, BackColor = DockUi.Body };
            var head = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = DockUi.Body, Padding = new Padding(6, 5, 4, 4) };
            projFilter = new TextBox { Dock = DockStyle.Fill };
            projFilter.TextChanged += (s, e) => RefreshProjectTree(true);
            var open = HeadButton("open", "Open project...", () => ToolbarOpenProjectButton_Click(ToolbarOpenProjectButton, EventArgs.Empty));
            var neu = HeadButton("newf", "New project...", () => ToolbarNewProjectButton_Click(ToolbarNewProjectButton, EventArgs.Empty));
            var win = HeadButton("layout", "Project window (editing panels, problems)", () => ToolbarProjectWindowButton_Click(ToolbarProjectWindowButton, EventArgs.Empty));
            head.Controls.Add(projFilter);
            head.Controls.Add(open); head.Controls.Add(neu); head.Controls.Add(win);
            projFilter.Margin = new Padding(0);

            projTree = new TreeView { Dock = DockStyle.Fill, ImageList = dockIcons, ShowLines = false, ShowRootLines = false, HideSelection = false, ItemHeight = 22, FullRowSelect = true, Indent = 14 };
            projTree.NodeMouseDoubleClick += (s, e) => OpenProjectNode(e.Node);
            projTree.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && projTree.SelectedNode != null) OpenProjectNode(projTree.SelectedNode); };
            projHint = new Label { Dock = DockStyle.Bottom, AutoSize = false, Height = 36, ForeColor = DockUi.Muted, Tag = "caption", Padding = new Padding(8, 4, 8, 0), Text = "Double-click a file to edit it in the project window." };

            p.Controls.Add(projTree);
            p.Controls.Add(projHint);
            p.Controls.Add(head);
            projFilter.Tag = null;
            return p;
        }

        private Button HeadButton(string icon, string tip, Action click)
        {
            var b = new Button { Dock = DockStyle.Right, Width = 28, Text = "", Image = LineIcons.Get(icon, 16, DockUi.Text), Margin = new Padding(0) };
            new ToolTip().SetToolTip(b, tip);
            b.Click += (s, e) => click();
            return b;
        }

        private Control BuildWorldTab()
        {
            var list = new SectionList();

            var mode = list.Add("mode", "View", "world", true);
            mode.Row("View mode", ViewModeComboBox);
            list.Controls.Add(MakeWorldPages());
            return list;
        }

        //the old "View" pages: what is shown follows the view mode (World view / Ymap view / Model view), as the old code switches them
        private Control MakeWorldPages()
        {
            var worldNote = new SectionList();
            var ws = worldNote.Add(null, null, null, true);
            ws.Note("World view streams the map from the game files. Streaming, LOD and DLC settings are in Environment, on the right.");
            ViewWorldTabPage.Controls.Clear();
            ViewWorldTabPage.Controls.Add(worldNote);

            var ys = new SectionList();
            var y = ys.Add(null, null, null, true);
            y.Check(ShowYmapChildrenCheckBox);
            y.Check(DynamicLODCheckBox);
            y.Slider("Detail", DetailTrackBar, null);
            y.Note("Ymaps to load, one per line:");
            y.Full(YmapsTextBox, 220);
            YmapsTextBox.Multiline = true;
            ViewYmapsTabPage.Controls.Clear();
            ViewYmapsTabPage.Controls.Add(ys);

            var ms = new SectionList();
            var m = ms.Add(null, null, null, true);
            m.Row("Model", ModelComboBox);
            m.Note("Type or pick the name of a model (ydr, yft). Double-click a model in the RPF tab to view it.");
            ViewModelTabPage.Controls.Clear();
            ViewModelTabPage.Controls.Add(ms);

            var host = new ClippedTabs(ViewTabControl);
            host.Dock = DockStyle.None;
            host.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            host.Height = 330;
            host.Margin = new Padding(0);
            return host;
        }

        private Control BuildRpfTab()
        {
            var p = new Panel { Dock = DockStyle.Fill, BackColor = DockUi.Body };
            var head = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = DockUi.Body, Padding = new Padding(6, 5, 4, 4) };
            rpfFilter = new TextBox { Dock = DockStyle.Fill };
            rpfFilter.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SearchRpf(rpfFilter.Text); } };
            var explorer = HeadButton("folder", "Open the RPF Explorer window", () => ToolsMenuRPFExplorer_Click(this, EventArgs.Empty));
            head.Controls.Add(rpfFilter);
            head.Controls.Add(explorer);

            rpfTree = new TreeView { Dock = DockStyle.Fill, ImageList = dockIcons, ShowLines = false, ShowRootLines = false, HideSelection = false, ItemHeight = 22, FullRowSelect = true, Indent = 14 };
            rpfTree.BeforeExpand += (s, e) => ExpandRpfNode(e.Node);
            rpfTree.NodeMouseDoubleClick += (s, e) => OpenRpfNode(e.Node);
            var hint = new Label { Dock = DockStyle.Bottom, AutoSize = false, Height = 36, ForeColor = DockUi.Muted, Tag = "caption", Padding = new Padding(8, 4, 8, 0), Text = "Type a name and press Enter to search. Double-click a model to view it." };
            p.Controls.Add(rpfTree);
            p.Controls.Add(hint);
            p.Controls.Add(head);
            return p;
        }

        private Control BuildBookmarksTab()
        {
            var list = new SectionList();
            bookmarksList = list;
            var cam = list.Add("camera", "Camera", "camera", true);
            cam.Row("Position", CameraPositionTextBox);
            cam.Buttons(AddCurrentPositonMarkerButton, AddSelectionMarkerButton);

            var loc = list.Add("locate", "Locate", "marker", true);
            loc.Row("X, Y, Z", LocateTextBox);
            loc.Buttons(GoToButton);
            loc.Check(ShowLocatorCheckBox);

            var mk = list.Add("markers", "Markers", "marker", true);
            mk.Buttons(ResetMarkersButton, ClearMarkersButton);
            mk.Note("Multi-find: one marker per line, X, Y, Z, Name");
            mk.Full(MultiFindTextBox, 120);
            MultiFindTextBox.Multiline = true;
            mk.Buttons(AddMarkersButton);
            return list;
        }

        //------------------------------------------------------------------ right dock

        private void BuildRightDock()
        {
            rightDock = new TabbedDock { Dock = DockStyle.Right, Width = 310 };

            //the Inspector / Environment pair sits in a TabbedDock; the Selection box goes above it, and the pair's own tab row replaces the dock's title row
            tabInspector = rightDock.Add("Inspector", "cursor", BuildInspectorTab());
            tabEnvironment = rightDock.Add("Environment", "sun", BuildEnvironmentTab());

            var sel = BuildSelectionBox();
            //docking: add the box last, so that it docks first and sits on top of the tab row
            var splitH = new Splitter { Dock = DockStyle.Top, Height = 3, BackColor = DockUi.Line, MinSize = 60, MinExtra = 200 };
            rightDock.Controls.Add(splitH);
            rightDock.Controls.Add(sel);
        }

        private Control BuildSelectionBox()
        {
            var box = new Panel { Dock = DockStyle.Top, Height = 120, BackColor = DockUi.Body };
            var strip = new DockTabs();
            strip.SetItems(new[] { "Selection" }, new[] { "cursor" });
            strip.Selected = 0;
            var list = new SectionList { Dock = DockStyle.Fill };
            var s = list.Add(null, null, null, true);
            s.Row("Mode", SelectionModeComboBox);
            s.Full(SelectionNameTextBox, 0);
            s.Check(MouseSelectCheckBox);
            box.Controls.Add(list);
            box.Controls.Add(strip);
            return box;
        }

        private Control BuildInspectorTab()
        {
            var p = new Panel { Dock = DockStyle.Fill, BackColor = DockUi.Body };

            //the entity / archetype / drawable (and extension) pages, with their own small tab row
            var strip = new DockTabs { Height = 26 };
            var host = new ClippedTabs(SelectionTabControl);
            ClippedTabs.Mirror(strip, SelectionTabControl, SelectionExtensionTabPage);

            //the drawable page has tabs of its own (properties / models / textures)
            var strip3 = new DockTabs { Height = 26 };
            var page = SelectionDrawableTabPage;
            page.Controls.Remove(tabControl3);
            var host3 = new ClippedTabs(tabControl3);
            page.Controls.Add(host3);
            page.Controls.Add(strip3);
            ClippedTabs.Mirror(strip3, tabControl3);
            tabControl3.TabPages[0].Text = "Properties";
            tabControl3.TabPages[1].Text = "Models";
            tabControl3.TabPages[2].Text = "Textures";

            //the project (the former Project window): menu, toolbar and the editors of the files of the project
            fileTabPage = new TabPage("File") { BackColor = DockUi.Body, Padding = new Padding(0) };
            SelectionTabControl.TabPages.Add(fileTabPage);
            SelectionTabControl.SelectedIndexChanged += (s2, e2) =>
            {
                if (SelectionTabControl.SelectedTab == fileTabPage) { EnsureProjectForm(); WidenRightDockForFile(); }
            };

            p.Controls.Add(host);
            p.Controls.Add(strip);
            return p;
        }

        private TabPage fileTabPage;

        /// <summary>Makes the project object (it is hidden: its menu, toolbar and editors live in the File tab) when it is not there yet.</summary>
        private void EnsureProjectForm()
        {
            if (ProjectForm != null) return;
            ProjectForm = new ProjectForm(this);
            var content = ProjectForm.DetachContent();
            fileTabPage.Controls.Add(content);
            ProjectForm.OnWorldSelectionChanged(SelectedItem); // so that the project isn't stuck on the welcome panel.
            ToolbarProjectWindowButton.Checked = true;
        }

        /// <summary>Shows the File tab of the Inspector (and the right dock when it is hidden or narrow: the editors need room).</summary>
        private void ShowFileTab()
        {
            rightDock.Visible = rightSplit.Visible = true;
            rightDock.SelectTab(tabInspector);
            SelectionTabControl.SelectedTab = fileTabPage;
            WidenRightDockForFile();
        }

        //the editors of the files need room: the dock is made wider when it is narrower than that (it can be pulled back by hand)
        private void WidenRightDockForFile()
        {
            int want = Math.Min(560, ClientSize.Width / 2);
            if (rightDock.Width < want) rightDock.Width = want;
        }

        private Control BuildEnvironmentTab()
        {
            var list = new SectionList();
            envList = list;
            Section s;

            s = EnvSection(list, "time", "Time & weather", "sun", true);
            s.Slider("Time of day", TimeOfDayTrackBar, TimeOfDayLabel);
            s.Slider("Time speed", TimeSpeedTrackBar, TimeSpeedLabel);
            s.Buttons(TimeStartStopButton);
            s.Row("Weather", WeatherComboBox);
            s.Row("Clouds", CloudsComboBox);
            s.Row("Cloud param", CloudParamComboBox);
            s.Slider("", CloudParamTrackBar, null);
            s.Row("Region", WeatherRegionComboBox);
            s.Check(ControlTimeOfDayCheckBox);

            s = EnvSection(list, "lighting", "Lighting", "bulb", true);
            foreach (var c in new[] { HDLightsCheckBox, LODLightsCheckBox, ShadowsCheckBox, DeferredShadingCheckBox, HDRRenderingCheckBox, SkydomeCheckBox, NaturalAmbientLightCheckBox, ArtificialAmbientLightCheckBox, ControlLightDirectionCheckBox })
                s.Check(c);

            s = EnvSection(list, "streaming", "Streaming & LOD", "layers", false);
            s.Check(EnableModsCheckBox);
            s.Check(EnableDlcCheckBox);
            s.Row("DLC level", DlcLevelComboBox);
            s.Check(WorldYmapWeatherFilterCheckBox);
            s.Check(WorldYmapTimeFilterCheckBox);
            s.Check(WorldScriptedYmapsCheckBox);
            s.Slider("Detail distance", WorldDetailDistTrackBar, WorldDetailDistLabel);
            s.Row("Max LOD", WorldMaxLodComboBox);
            s.Check(WaitForChildrenCheckBox);

            s = EnvSection(list, "camera", "Camera", "camera", false);
            s.Row("Camera mode", CameraModeComboBox);
            s.Slider("Field of view", FieldOfViewTrackBar, FieldOfViewLabel);
            s.Row("Near clip", NearClipUpDown);
            s.Row("Far clip", FarClipUpDown);
            s.Slider("Map view detail", MapViewDetailTrackBar, MapViewDetailLabel);

            s = EnvSection(list, "rendering", "Rendering", "eye", false);
            s.Row("Render mode", RenderModeComboBox);
            s.Row("Tex sampler", TextureSamplerComboBox);
            s.Row("Tex coords", TextureCoordsComboBox);
            s.Check(WireframeCheckBox);
            s.Check(HDTexturesCheckBox);
            s.Check(AnisotropicFilteringCheckBox);

            s = EnvSection(list, "display", "Display", "eye", false);
            TimedEntitiesAlwaysOnCheckBox.Text = "Timed entities: always on";
            foreach (var c in new[] { RenderEntitiesCheckBox, GrassCheckBox, InteriorsCheckBox, TimedEntitiesCheckBox, TimedEntitiesAlwaysOnCheckBox, ProxiesCheckBox, WaterQuadsCheckBox, CarGeneratorsCheckBox, LaddersCheckBox, DoorsCheckBox, LightCullPlanesCheckBox, SkeletonsCheckBox, SelectionBoundsCheckBox })
                s.Check(c);
            s.Check(CollisionMeshesCheckBox);
            s.Inline("Collision layers", CollisionMeshLayer0CheckBox, CollisionMeshLayer1CheckBox, CollisionMeshLayer2CheckBox, CollisionMeshLayerDrawableCheckBox);
            s.Slider("Collision / nav range", CollisionMeshRangeTrackBar, null);
            foreach (var c in new[] { PathsCheckBox, TrainPathsCheckBox, NavMeshesCheckBox, NavMeshLinksCheckBox, PopZonesCheckBox, AudioOuterBoundsCheckBox })
                s.Check(c);

            s = EnvSection(list, "snapping", "Snapping & helpers", "snap", false);
            s.Row("Grid size", SnapGridSizeUpDown);
            s.Row("Angle (deg)", SnapAngleUpDown);
            s.Check(SelectionWidgetCheckBox);
            s.Check(MarkerDepthClipCheckBox);
            s.Check(BoundsDepthClipCheckBox);
            s.Check(PathsDepthClipCheckBox);
            s.Check(PathBoundsCheckBox);
            s.Row("Bounds style", BoundsStyleComboBox);
            s.Slider("Bounds range", BoundsRangeTrackBar, null);
            s.Row("Marker style", MarkerStyleComboBox);
            s.Row("Locator style", LocatorStyleComboBox);

            s = EnvSection(list, "preferences", "Preferences", "gear", false);
            s.Check(SaveTimeOfDayCheckBox);
            s.Check(SavePositionCheckBox);
            s.Check(FullScreenCheckBox);
            s.Check(StatusBarCheckBox);
            s.Check(ErrorConsoleCheckBox);
            var themeBtn = new Button { Text = "Theme..." };
            themeBtn.Click += (a, b) => ShowSettingsForm("Theme");
            s.Buttons(ControlSettingsButton, AdvancedSettingsButton, themeBtn);
            s.Buttons(SaveSettingsButton, ResetSettingsButton);

            ShowToolbarCheckBox.Visible = false;
            return list;
        }

        private Section EnvSection(SectionList list, string key, string title, string icon, bool open)
        {
            var s = list.Add(key, title, icon, open);
            envSections[key] = s;
            return s;
        }

        //------------------------------------------------------------------ navigation from menus, toolbar and the old code

        /// <summary>Brings up where a page of the old Tools panel went. Replaces showing that panel.</summary>
        private void ShowToolsPage(TabPage page, TabPage sub)
        {
            string env = null;
            if (page == OptionsTabPage)
            {
                if (sub == OptionsLightingTabPage) env = "time";
                else if (sub == OptionsHelpersTabPage) env = "snapping";
                else if (sub == OptionsRenderTabPage) env = "rendering";
                else env = "display";
            }
            else if (page == ViewTabPage && sub == ViewWorldTabPage) env = "streaming";

            if (env != null)
            {
                rightDock.Visible = rightSplit.Visible = true;
                rightDock.SelectTab(tabEnvironment);
                Section s;
                if (envSections.TryGetValue(env, out s)) envList.Reveal(s, true);
            }
            else if (page == SelectionTabPage)
            {
                rightDock.Visible = rightSplit.Visible = true;
                rightDock.SelectTab(tabInspector);
            }
            else if (page == MarkersTabPage)
            {
                leftDock.Visible = leftSplit.Visible = true;
                leftDock.SelectTab(tabBookmarks);
            }
            else if (page == ViewTabPage)
            {
                leftDock.Visible = leftSplit.Visible = true;
                leftDock.SelectTab(tabWorld);
                if (sub != null) ViewTabControl.SelectedTab = sub;
            }
        }

        private void SetDockVisible(bool left, bool visible)
        {
            if (left) leftDock.Visible = leftSplit.Visible = visible;
            else rightDock.Visible = rightSplit.Visible = visible;
        }

        //------------------------------------------------------------------ projects tree

        private class ProjGroup
        {
            public string Title, Icon;
            public List<ProjItem> Items = new List<ProjItem>();
        }
        private class ProjItem
        {
            public string Name;
            public object File;
            public bool Dirty;
        }

        private List<ProjGroup> CollectProject()
        {
            var res = new List<ProjGroup>();
            var pf = ProjectForm != null ? ProjectForm.CurrentProjectFile : null;
            if (pf == null) return res;
            Action<string, string, System.Collections.IEnumerable, Func<object, string>, Func<object, bool>> add = (title, icon, files, name, dirty) =>
            {
                var g = new ProjGroup { Title = title, Icon = icon };
                foreach (var f in files) g.Items.Add(new ProjItem { Name = name(f), File = f, Dirty = dirty != null && dirty(f) });
                if (g.Items.Count > 0) res.Add(g);
            };
            add("Ymaps", "ymap", pf.YmapFiles, f => ((YmapFile)f).Name, f => ((YmapFile)f).HasChanged);
            add("Ytyps", "ytyp", pf.YtypFiles, f => ((YtypFile)f).Name, f => ((YtypFile)f).HasChanged);
            add("Collisions (ybn)", "ybn", pf.YbnFiles, f => ((YbnFile)f).Name, f => ((YbnFile)f).HasChanged);
            add("Path nodes (ynd)", "file", pf.YndFiles, f => ((YndFile)f).Name, f => ((YndFile)f).HasChanged);
            add("Nav meshes (ynv)", "file", pf.YnvFiles, f => ((YnvFile)f).Name, f => ((YnvFile)f).HasChanged);
            add("Train tracks", "file", pf.TrainsFiles, f => ((TrainTrack)f).Name, f => ((TrainTrack)f).HasChanged);
            add("Scenarios", "file", pf.ScenarioFiles, f => ((YmtFile)f).Name, null);
            add("Audio (rel)", "file", pf.AudioRelFiles, f => ((RelFile)f).Name, null);
            add("Models (ydr)", "cube", pf.YdrFiles, f => ((YdrFile)f).Name, null);
            add("Drawable dictionaries (ydd)", "cube", pf.YddFiles, f => ((YddFile)f).Name, null);
            add("Fragments (yft)", "cube", pf.YftFiles, f => ((YftFile)f).Name, null);
            add("Textures (ytd)", "file", pf.YtdFiles, f => ((YtdFile)f).Name, null);
            return res;
        }

        private void RefreshProjectTree(bool force)
        {
            if (projTree == null) return;
            var pf = ProjectForm != null ? ProjectForm.CurrentProjectFile : null;
            var groups = CollectProject();
            var q = (projFilter != null ? projFilter.Text : "").Trim();

            var sb = new StringBuilder();
            sb.Append(pf == null ? "-" : pf.Name).Append('|').Append(q);
            foreach (var g in groups) foreach (var i in g.Items) sb.Append(g.Title).Append(i.Name).Append(i.Dirty ? '*' : ' ').Append(';');
            var sig = sb.ToString();
            if (!force && sig == projSignature) return;
            projSignature = sig;

            var expanded = new HashSet<string>();
            foreach (TreeNode n in projTree.Nodes) CollectExpanded(n, expanded);
            var selTag = projTree.SelectedNode != null ? projTree.SelectedNode.Tag : null;

            projTree.BeginUpdate();
            projTree.Nodes.Clear();
            if (pf == null)
            {
                projTree.Nodes.Add(new TreeNode("No project open") { ImageKey = "project", SelectedImageKey = "project", ForeColor = DockUi.Muted });
                projTree.Nodes.Add(new TreeNode("Open or create one with the buttons above") { ImageKey = "file", SelectedImageKey = "file", ForeColor = DockUi.Muted });
            }
            else
            {
                var root = new TreeNode(pf.Name + "  .cwproj") { ImageKey = "project", SelectedImageKey = "project", Name = "root" };
                projTree.Nodes.Add(root);
                foreach (var g in groups)
                {
                    var items = g.Items.Where(i => q.Length == 0 || i.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                    if (items.Count == 0) continue;
                    var gn = new TreeNode(g.Title + "  (" + items.Count + ")") { ImageKey = "folder", SelectedImageKey = "folder", Name = "g:" + g.Title };
                    foreach (var i in items)
                    {
                        var fn = new TreeNode(i.Name + (i.Dirty ? "  ●" : "")) { ImageKey = g.Icon, SelectedImageKey = g.Icon, Tag = i.File, Name = "f:" + g.Title + ":" + i.Name };
                        gn.Nodes.Add(fn);
                    }
                    root.Nodes.Add(gn);
                }
                root.Expand();
                foreach (TreeNode gn in root.Nodes) if (expanded.Contains(gn.Name) || q.Length > 0 || expanded.Count == 0) gn.Expand();
            }
            if (selTag != null) SelectByTag(projTree.Nodes, selTag);
            projTree.EndUpdate();
        }

        private static void CollectExpanded(TreeNode n, HashSet<string> set)
        {
            if (n.IsExpanded && n.Name.Length > 0) set.Add(n.Name);
            foreach (TreeNode c in n.Nodes) CollectExpanded(c, set);
        }

        private static bool SelectByTag(TreeNodeCollection nodes, object tag)
        {
            foreach (TreeNode n in nodes)
            {
                if (n.Tag == tag) { n.TreeView.SelectedNode = n; return true; }
                if (SelectByTag(n.Nodes, tag)) return true;
            }
            return false;
        }

        private void OpenProjectNode(TreeNode n)
        {
            if (n == null || n.Tag == null) return;
            if (ProjectForm == null) ShowProjectForm();
            if (ProjectForm != null) ProjectForm.ShowProjectItem(n.Tag, true);
        }

        //------------------------------------------------------------------ RPF tree

        private class RpfDir { public RpfFile Rpf; public RpfDirectoryEntry Dir; }
        private class RpfLeaf { public RpfFile Rpf; public RpfFileEntry File; }
        private const string RpfDummy = "…";

        private void FillRpfTree()
        {
            if (rpfTree == null || rpfTree.Nodes.Count > 0) return;
            var man = gameFileCache != null ? gameFileCache.RpfMan : null;
            if (man == null || man.BaseRpfs == null || man.BaseRpfs.Count == 0) return;
            if (rpfFilter != null && rpfFilter.Text.Trim().Length > 0) return; //a search result is shown
            rpfTree.BeginUpdate();
            foreach (var rpf in man.BaseRpfs.ToList()) rpfTree.Nodes.Add(RpfFileNode(rpf));
            rpfTree.EndUpdate();
        }

        private static TreeNode RpfFileNode(RpfFile rpf)
        {
            var n = new TreeNode(rpf.Name) { ImageKey = "folder", SelectedImageKey = "folder", Tag = rpf };
            n.Nodes.Add(RpfDummy);
            return n;
        }

        private void ExpandRpfNode(TreeNode n)
        {
            if (n.Nodes.Count != 1 || n.Nodes[0].Text != RpfDummy) return;
            n.Nodes.Clear();
            RpfFile rpf = n.Tag as RpfFile;
            RpfDirectoryEntry dir = null;
            var d = n.Tag as RpfDir;
            if (d != null) { rpf = d.Rpf; dir = d.Dir; }
            else if (rpf != null) dir = rpf.Root;
            if (rpf == null || dir == null) return;

            foreach (var sub in dir.Directories.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                var dn = new TreeNode(sub.Name) { ImageKey = "folder", SelectedImageKey = "folder", Tag = new RpfDir { Rpf = rpf, Dir = sub } };
                dn.Nodes.Add(RpfDummy);
                n.Nodes.Add(dn);
            }
            foreach (var f in dir.Files.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (f.Name != null && f.Name.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase))
                {
                    var child = rpf.Children != null ? rpf.Children.FirstOrDefault(c => string.Equals(c.Name, f.Name, StringComparison.OrdinalIgnoreCase)) : null;
                    if (child != null) { n.Nodes.Add(RpfFileNode(child)); continue; }
                }
                n.Nodes.Add(new TreeNode(f.Name) { ImageKey = RpfIcon(f.Name), SelectedImageKey = RpfIcon(f.Name), Tag = new RpfLeaf { Rpf = rpf, File = f } });
            }
        }

        private static string RpfIcon(string name)
        {
            var e = (System.IO.Path.GetExtension(name) ?? "").ToLowerInvariant();
            switch (e)
            {
                case ".ymap": return "ymap";
                case ".ytyp": return "ytyp";
                case ".ybn": return "ybn";
                case ".ydr": case ".ydd": case ".yft": return "cube";
                default: return "file";
            }
        }

        private void SearchRpf(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) { rpfTree.Nodes.Clear(); FillRpfTree(); return; }
            var man = gameFileCache != null ? gameFileCache.RpfMan : null;
            if (man == null || man.AllRpfs == null) return;
            rpfTree.BeginUpdate();
            rpfTree.Nodes.Clear();
            int found = 0;
            foreach (var rpf in man.AllRpfs.ToList())
            {
                if (rpf.AllEntries == null) continue;
                foreach (var e in rpf.AllEntries)
                {
                    var f = e as RpfFileEntry;
                    if (f == null || f.Name == null || f.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    rpfTree.Nodes.Add(new TreeNode(f.Name + "   " + rpf.Path) { ImageKey = RpfIcon(f.Name), SelectedImageKey = RpfIcon(f.Name), Tag = new RpfLeaf { Rpf = rpf, File = f } });
                    if (++found >= 400) break;
                }
                if (found >= 400) break;
            }
            if (found == 0) rpfTree.Nodes.Add(new TreeNode("Nothing found") { ForeColor = DockUi.Muted });
            else if (found >= 400) rpfTree.Nodes.Add(new TreeNode("... only the first 400 are shown, narrow the search") { ForeColor = DockUi.Muted });
            rpfTree.EndUpdate();
        }

        private void OpenRpfNode(TreeNode n)
        {
            var leaf = n.Tag as RpfLeaf;
            if (leaf == null || leaf.File == null) return;
            var name = leaf.File.Name ?? "";
            var ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
            if (ext == ".ydr" || ext == ".yft")
            {
                ShowModel(System.IO.Path.GetFileNameWithoutExtension(name));
            }
        }
    }
}
