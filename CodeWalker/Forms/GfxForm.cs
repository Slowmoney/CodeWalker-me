using CodeWalker.Gfx;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CodeWalker.Forms
{
    //Viewer for Scaleform .gfx (and plain .swf) files: draws the stage or any single character, with pan/zoom and a frame slider.
    public class GfxForm : Form
    {
        private class Canvas : Panel
        {
            public Canvas()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
                SetStyle(ControlStyles.Selectable, true);
                TabStop = true;
            }
        }

        private ExploreForm ExpForm;
        private GfxFile File;
        private GfxRenderer Renderer;
        private GfxMovie Movie;           //what is playing: the stage or the picked clip
        private bool SyncingFrame;
        private int OutputShown = -1;
        private TextBox outputBox;
        private TextBox codeBox;
        private TextBox callBox;
        private TabControl tabs;
        private TabPage outputPage;
        private TreeView objTree;
        private TabPage objPage;
        private class InspItem { public string Path; public object Value; }
        private List<string> LoadLog = new List<string>();   //what the file did when it loaded (the main timeline's scripts)
        private string FileName;

        private Canvas canvas;
        private ListView list;
        private TextBox infoBox;
        private TextBox filterBox;
        private CheckBox namedOnlyCheck;
        private SplitContainer split;
        private ToolStripComboBox bgCombo;
        private ToolStripButton textBoxesButton;
        private ToolStripButton nestedButton;
        private CheckBox playCheck;
        private TrackBar frameBar;
        private Label frameLabel;
        private StatusStrip statusStrip;
        private ToolStripStatusLabel statusLabel;
        private ToolStripStatusLabel zoomLabel;
        private System.Windows.Forms.Timer timer;

        private GfxCharacter Target;      //null = whole stage
        private float Zoom = 1f;          //screen pixels per flash pixel
        private PointF Pan = new PointF(10, 10);
        private int Frame = 0;
        private bool Dragging;
        private Point DragStart;
        private PointF DragPan;
        private string RenderError;

        public GfxForm(ExploreForm exploreForm = null)
        {
            ExpForm = exploreForm;
            BuildUi();
        }

        private void BuildUi()
        {
            Text = "Scaleform Viewer";
            Size = new Size(1180, 760);
            StartPosition = FormStartPosition.CenterParent;

            var tools = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
            var fit = new ToolStripButton("Fit") { ToolTipText = "Fit to window" };
            fit.Click += (s, e) => FitView();
            var one = new ToolStripButton("100%");
            one.Click += (s, e) => SetZoomCentered(1f);
            var zin = new ToolStripButton("+");
            zin.Click += (s, e) => SetZoomCentered(Zoom * 1.25f);
            var zout = new ToolStripButton("-");
            zout.Click += (s, e) => SetZoomCentered(Zoom / 1.25f);
            bgCombo = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, ToolTipText = "Background behind the picture" };
            bgCombo.Items.AddRange(new object[] { "Dark", "Light", "Checker", "Black" });
            bgCombo.SelectedIndex = 0;
            bgCombo.SelectedIndexChanged += (s, e) => canvas.Invalidate();
            textBoxesButton = new ToolStripButton("Text boxes") { CheckOnClick = true, Checked = true, ToolTipText = "Outline text fields and show their initial text" };
            textBoxesButton.CheckedChanged += (s, e) => { Renderer.ShowTextBoxes = textBoxesButton.Checked; canvas.Invalidate(); };
            nestedButton = new ToolStripButton("Animate clips") { CheckOnClick = true, Checked = true, ToolTipText = "Nested movie clips follow the frame slider; off = they stay on their first frame" };
            nestedButton.CheckedChanged += (s, e) => { Renderer.AnimateNested = nestedButton.Checked; if (Movie != null) Movie.AnimateNested = nestedButton.Checked; canvas.Invalidate(); };
            nestedButton.ToolTipText = "Nested movie clips play on their own timelines; off = they stay where their scripts put them";
            var save = new ToolStripButton("Save PNG...");
            save.Click += (s, e) => SavePng();
            tools.Items.AddRange(new ToolStripItem[] { fit, one, zin, zout, new ToolStripSeparator(), new ToolStripLabel("Background:"), bgCombo, new ToolStripSeparator(), textBoxesButton, nestedButton, new ToolStripSeparator(), save });

            canvas = new Canvas { Dock = DockStyle.Fill, BackColor = Color.FromArgb(48, 48, 52) };
            canvas.Paint += Canvas_Paint;
            canvas.MouseDown += Canvas_MouseDown;
            canvas.MouseMove += Canvas_MouseMove;
            canvas.MouseUp += (s, e) => { Dragging = false; canvas.Cursor = Cursors.Default; };
            canvas.MouseWheel += Canvas_MouseWheel;
            canvas.MouseEnter += (s, e) => canvas.Focus();
            canvas.Resize += (s, e) => canvas.Invalidate();

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 36 };
            playCheck = new CheckBox { Appearance = Appearance.Button, Text = "Play", Width = 60, Height = 26, Left = 6, Top = 5, TextAlign = ContentAlignment.MiddleCenter };
            playCheck.CheckedChanged += (s, e) => { timer.Enabled = playCheck.Checked; playCheck.Text = playCheck.Checked ? "Pause" : "Play"; };
            frameBar = new TrackBar { Left = 70, Top = 2, Height = 30, TickStyle = TickStyle.None, Minimum = 0, Maximum = 0, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, Width = 400 };
            frameBar.ValueChanged += (s, e) =>
            {
                Frame = frameBar.Value;
                if (!SyncingFrame && (Movie != null)) { Movie.GotoRootFrame(Frame); ShowOutput(); }
                UpdateFrameLabel(); canvas.Invalidate();
            };
            frameLabel = new Label { Text = "Frame 1 / 1", AutoSize = false, Width = 110, Height = 26, Top = 9, TextAlign = ContentAlignment.MiddleLeft, Anchor = AnchorStyles.Right | AnchorStyles.Top };
            bottom.Controls.Add(playCheck);
            bottom.Controls.Add(frameBar);
            bottom.Controls.Add(frameLabel);
            bottom.Resize += (s, e) =>
            {
                frameLabel.Left = bottom.ClientSize.Width - frameLabel.Width - 6;
                frameBar.Width = Math.Max(50, frameLabel.Left - frameBar.Left - 4);
            };

            statusStrip = new StatusStrip();
            statusLabel = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
            zoomLabel = new ToolStripStatusLabel("100%");
            statusStrip.Items.Add(statusLabel);
            statusStrip.Items.Add(zoomLabel);

            filterBox = new TextBox { Dock = DockStyle.Top };
            filterBox.TextChanged += (s, e) => PopulateList();
            namedOnlyCheck = new CheckBox { Dock = DockStyle.Top, Text = "Only exported / named", Height = 22, Padding = new Padding(4, 0, 0, 0) };
            namedOnlyCheck.CheckedChanged += (s, e) => PopulateList();
            list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, GridLines = false };
            list.Columns.Add("ID", 50);
            list.Columns.Add("Type", 70);
            list.Columns.Add("Name", 130);
            list.Columns.Add("Info", 260);
            list.SelectedIndexChanged += List_SelectedIndexChanged;
            var charsPage = new TabPage("Characters");
            charsPage.Controls.Add(list);
            charsPage.Controls.Add(namedOnlyCheck);
            charsPage.Controls.Add(filterBox);
            infoBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9f) };
            var infoPage = new TabPage("Info");
            infoPage.Controls.Add(infoBox);
            outputBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9f) };
            callBox = new TextBox { Dock = DockStyle.Fill };
            var runButton = new Button { Text = "Call", Dock = DockStyle.Right, Width = 60 };
            var callPanel = new Panel { Dock = DockStyle.Top, Height = 26 };
            callPanel.Controls.Add(callBox);
            callPanel.Controls.Add(runButton);
            var callHint = new Label { Dock = DockStyle.Top, Height = 68, Text = "Call a function the way the game does, e.g.  _root.mc.method(\"text\", 1)  or  METHOD 1 2.\nSet a property:  _root.level_0._alpha = 100.  A bare name shows its value.\nThe calls the movie makes to the game (ExternalInterface.call) and trace() show up here." };
            Action runCall = () =>
            {
                if (Movie == null) return;
                Movie.Invoke(callBox.Text);
                callBox.SelectAll();
                ShowOutput(); canvas.Invalidate();
                if (tabs.SelectedTab == objPage) BuildObjectTree();
            };
            runButton.Click += (s, e) => runCall();
            callBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; runCall(); } };
            codeBox = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9f) };
            var codeLabel = new Label { Dock = DockStyle.Top, Height = 18, Text = "Code of the selected item (the whole file for Stage):" };
            var logLabel = new Label { Dock = DockStyle.Top, Height = 18, Text = "Log: what the movie sent to the game (-> game), trace(), your calls:" };
            var codePanel = new Panel { Dock = DockStyle.Fill };
            codePanel.Controls.Add(codeBox);
            codePanel.Controls.Add(codeLabel);
            var logPanel = new Panel { Dock = DockStyle.Fill };
            logPanel.Controls.Add(outputBox);
            logPanel.Controls.Add(logLabel);
            var codeSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
            codeSplit.Panel1.Controls.Add(codePanel);
            codeSplit.Panel2.Controls.Add(logPanel);
            outputPage = new TabPage("Script");
            outputPage.Controls.Add(codeSplit);
            outputPage.Controls.Add(callPanel);
            outputPage.Controls.Add(callHint);
            outputPage.Layout += (s, e) => { try { if (codeSplit.Height > 200 && codeSplit.SplitterDistance > codeSplit.Height - 60) codeSplit.SplitterDistance = codeSplit.Height * 3 / 5; } catch { } };
            tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(charsPage);
            tabs.TabPages.Add(infoPage);
            tabs.TabPages.Add(outputPage);

            objTree = new TreeView { Dock = DockStyle.Fill, HideSelection = false, Font = new Font("Consolas", 9f), ShowNodeToolTips = true };
            objTree.BeforeExpand += (s, e) => PopulateNode(e.Node);
            objTree.NodeMouseDoubleClick += (s, e) =>
            {
                var it = e.Node.Tag as InspItem;
                if (it == null) return;
                callBox.Text = it.Path;
                tabs.SelectedTab = outputPage;
                callBox.Focus(); callBox.SelectionStart = callBox.TextLength;
            };
            var objRefresh = new Button { Text = "Refresh", Dock = DockStyle.Left, Width = 70 };
            objRefresh.Click += (s, e) => BuildObjectTree();
            var objHint = new Label { Dock = DockStyle.Fill, Text = "  the live objects of the movie. Double-click: its path goes to the call box.", TextAlign = ContentAlignment.MiddleLeft };
            var objTop = new Panel { Dock = DockStyle.Top, Height = 28 };
            objTop.Controls.Add(objHint);
            objTop.Controls.Add(objRefresh);
            objPage = new TabPage("Objects");
            objPage.Controls.Add(objTree);
            objPage.Controls.Add(objTop);
            tabs.TabPages.Add(objPage);
            tabs.SelectedIndexChanged += (s, e) => { if (tabs.SelectedTab == objPage) BuildObjectTree(); };

            split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
            split.Panel1.Controls.Add(tabs);
            split.Panel2.Controls.Add(canvas);

            Controls.Add(split);
            Controls.Add(bottom);
            Controls.Add(tools);
            Controls.Add(statusStrip);

            timer = new System.Windows.Forms.Timer { Interval = 40 };
            timer.Tick += (s, e) =>
            {
                if (Movie == null)
                {
                    if (frameBar.Maximum <= 0) return;
                    frameBar.Value = (frameBar.Value >= frameBar.Maximum) ? 0 : frameBar.Value + 1;
                    return;
                }
                Movie.Step();
                SyncingFrame = true;
                try { frameBar.Value = Math.Max(0, Math.Min(frameBar.Maximum, Movie.Root.Frame)); }
                finally { SyncingFrame = false; }
                Frame = frameBar.Value;
                UpdateFrameLabel();
                ShowOutput();
                canvas.Invalidate();
            };
            Load += (s, e) => { try { split.SplitterDistance = Math.Min(430, Math.Max(100, ClientSize.Width / 3)); } catch { } };
            Shown += (s, e) => FitView();   //the first fit was made before the window had its size
            FormClosed += (s, e) => timer.Dispose();
        }

        public void LoadGfx(string name, string path, byte[] data)
        {
            FileName = name;
            Text = "Scaleform Viewer - " + name;
            try
            {
                File = GfxFile.Load(data, path);
            }
            catch (Exception ex)
            {
                File = null;
                infoBox.Text = "Could not read this file:\r\n" + ex.Message;
                statusLabel.Text = "Not a readable GFX/SWF file";
                return;
            }
            Renderer = new GfxRenderer(File) { ShowTextBoxes = textBoxesButton.Checked, AnimateNested = nestedButton.Checked };
            timer.Interval = Math.Max(16, Math.Min(200, (int)(1000f / Math.Max(1f, File.FrameRate))));
            LoadLog = new List<string>();
            try { LoadLog.AddRange(new GfxMovie(File, null).Output); } catch { }
            BuildInfo();
            PopulateList();
            SelectStartItem();
            statusLabel.Text = File.Signature + " v" + File.Version + ", " + File.Characters.Count + " characters, stage " + (File.Stage.Width / 20f) + " x " + (File.Stage.Height / 20f);
        }

        private void BuildInfo()
        {
            var sb = new StringBuilder();
            sb.AppendLine("File:        " + FileName);
            sb.AppendLine("Format:      " + File.Signature + (File.IsScaleform ? " (Scaleform GFx)" : " (Flash)") + ", version " + File.Version);
            sb.AppendLine("Stage:       " + (File.Stage.Width / 20f) + " x " + (File.Stage.Height / 20f) + " px   (" + File.Stage + ")");
            sb.AppendLine("Frame rate:  " + File.FrameRate + " fps, " + File.Root.FrameCount + " frame(s) on the main timeline");
            sb.AppendLine("Background:  " + (File.HasBackground ? "#" + File.Background.R.ToString("X2") + File.Background.G.ToString("X2") + File.Background.B.ToString("X2") : "(none)"));
            sb.AppendLine("Scripts:     " + File.ScriptCount + " action block(s) - the player runs them (see the Script tab), pseudo-code below");
            sb.AppendLine();
            var counts = new SortedDictionary<string, int>();
            foreach (var ch in File.Characters.Values)
            {
                int c; var k = ch.Type.ToString(); counts.TryGetValue(k, out c); counts[k] = c + 1;
            }
            sb.AppendLine("Characters:");
            foreach (var kv in counts) sb.AppendLine("  " + kv.Key.PadRight(12) + kv.Value);
            sb.AppendLine();
            sb.AppendLine("Tags:");
            var tags = new List<KeyValuePair<int, int>>(File.TagCounts);
            tags.Sort((a, b) => a.Key.CompareTo(b.Key));
            foreach (var kv in tags) sb.AppendLine("  " + (GfxFile.GetTagName(kv.Key) + " (" + kv.Key + ")").PadRight(30) + kv.Value);
            if (File.ExporterInfo.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Exporter info:");
                foreach (var s in File.ExporterInfo) sb.AppendLine("  " + s);
            }
            if (File.Imports.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Imports:");
                foreach (var s in File.Imports) sb.AppendLine("  " + s);
            }
            if (File.Exports.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Exports (" + File.Exports.Count + "):");
                foreach (var s in File.Exports) sb.AppendLine("  " + s);
            }
            if (File.Scripts.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("ActionScript (" + File.Scripts.Count + " block(s)). Pseudo-code read from the bytecode; jumps are shown as goto @offset.");
                foreach (var sc in File.Scripts) AppendScript(sb, sc);
            }
            if (File.ScriptStrings.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Strings found in scripts (" + File.ScriptStrings.Count + "):");
                foreach (var s in File.ScriptStrings) sb.AppendLine("  " + s);
            }
            if (File.Errors.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Read problems (" + File.Errors.Count + "):");
                foreach (var s in File.Errors) sb.AppendLine("  " + s);
            }
            infoBox.Text = sb.ToString();
        }

        private string ScriptOwnerName(GfxScript sc)
        {
            if (sc.OwnerId < 0) return "main timeline";
            GfxCharacter ch;
            File.Characters.TryGetValue((ushort)sc.OwnerId, out ch);
            return "sprite " + sc.OwnerId + ((ch != null) && !string.IsNullOrEmpty(ch.Name) ? " \"" + ch.Name + "\"" : "");
        }

        private void AppendScript(StringBuilder sb, GfxScript sc)
        {
            sb.AppendLine();
            sb.AppendLine((sc.IsInit ? "[init code of " : "[frame " + (sc.Frame + 1) + " script of ") + ScriptOwnerName(sc) + ", " + (sc.Code != null ? sc.Code.Length : 0) + " bytes]");
            var l = sc.GetListing();
            if (l.Members.Count > 0)
            {
                sb.AppendLine("  Summary:");
                foreach (var m in l.Members) sb.AppendLine("    " + m);
                sb.AppendLine("  Code:");
            }
            foreach (var line in l.Lines) sb.AppendLine("    " + line);
            if (l.Truncated) sb.AppendLine("    ... (cut: too long)");
            if (l.Error != null) sb.AppendLine("    ... (could not read the rest: " + l.Error + ")");
        }

        private string ScriptPackageText(GfxCharacter ch)
        {
            int methods = 0, scripts = 0;
            foreach (var sc in File.Scripts)
            {
                if (!sc.IsInit || (sc.OwnerId != ch.Id)) continue;
                scripts++;
                methods += sc.GetListing().MethodCount;
            }
            if (scripts == 0) return "ActionScript class (nothing to draw)";
            return "ActionScript class: " + methods + " method(s), code is in the Info tab";
        }

        private bool RootHasContent()
        {
            foreach (var fr in File.Root.Frames) if (fr.Count > 0) return true;
            return false;
        }

        //an empty main timeline means a library of exported clips (the game creates them from script): start on the first one that can be drawn
        private void SelectStartItem()
        {
            if (list.Items.Count == 0) return;
            ListViewItem pick = list.Items[0];
            if (!RootHasContent())
            {
                foreach (ListViewItem it in list.Items)
                {
                    var ch = it.Tag as GfxCharacter;
                    if ((ch == null) || string.IsNullOrEmpty(ch.Name) || ch.Name.StartsWith("__Packages")) continue;
                    var b = Renderer.GetBounds(ch, 0);
                    if (b.IsEmpty || b.Width < 1 || b.Height < 1) continue;
                    pick = it; break;
                }
            }
            pick.Selected = true;
            pick.EnsureVisible();
        }

        private static bool IsScriptPackage(GfxCharacter ch)
        {
            return (ch.Name != null) && ch.Name.StartsWith("__Packages");
        }

        private void PopulateList()
        {
            if (File == null) return;
            var filter = (filterBox.Text ?? "").Trim().ToLowerInvariant();
            var ids = new List<ushort>(File.Characters.Keys);
            ids.Sort();
            list.BeginUpdate();
            list.Items.Clear();
            var stage = new ListViewItem(new[] { "-", "Stage", "", "Whole stage (main timeline, " + File.Root.FrameCount + " frame(s))" });
            stage.Tag = null;
            list.Items.Add(stage);
            foreach (var id in ids)
            {
                var ch = File.Characters[id];
                var row = new[] { id.ToString(), ch.Type.ToString(), ch.Name ?? "", IsScriptPackage(ch) ? ScriptPackageText(ch) : (ch.Details ?? "") };
                if (namedOnlyCheck.Checked && string.IsNullOrEmpty(ch.Name)) continue;
                if (filter.Length > 0)
                {
                    var hit = false;
                    foreach (var c in row) if (c.ToLowerInvariant().Contains(filter)) { hit = true; break; }
                    if (!hit) continue;
                }
                var it = new ListViewItem(row);
                it.Tag = ch;
                if ((ch.Type == GfxCharType.Font && !(ch is GfxFont)) || ch.Type == GfxCharType.Sound || IsScriptPackage(ch)) it.ForeColor = SystemColors.GrayText;
                list.Items.Add(it);
            }
            list.EndUpdate();
        }

        private static bool Expandable(object v)
        {
            var c = v as GfxClip;
            if (c != null) return true;
            var o = v as AsObject;
            return (o != null) && (((o.Items != null) && (o.Items.Count > 0)) || (o.Props.Count > 0) || (o.Proto != null));
        }

        private static string Brief(object v)
        {
            var o = v as AsObject;
            if ((o != null) && !(o is AsFunc)) return (o.Items != null) ? "Array [" + o.Items.Count + "]" : "Object {" + o.Props.Count + "}";
            return GfxVm.Describe(v);
        }

        private TreeNode MakeInspNode(string key, string path, object value)
        {
            var n = new TreeNode(key + " = " + Brief(value)) { Tag = new InspItem { Path = path, Value = value } };
            if (Expandable(value)) n.Nodes.Add(new TreeNode("...") { Tag = "dummy" });
            return n;
        }

        private static string ChildPath(string parent, string key)
        {
            return key.StartsWith("[") ? parent + key : parent + "." + key;
        }

        private void PopulateNode(TreeNode node)
        {
            if ((node.Nodes.Count != 1) || !(node.Nodes[0].Tag is string)) return;
            node.Nodes.Clear();
            var it = node.Tag as InspItem;
            if (it == null) return;
            var c = it.Value as GfxClip;
            if (c != null)
            {
                node.Nodes.Add(new TreeNode("frame " + (c.Frame + 1) + " / " + c.Timeline.FrameCount + (c.Playing ? "  playing" : "  stopped")));
                node.Nodes.Add(new TreeNode("_visible = " + c.Visible + "   _alpha = " + ((c.AlphaSet ? c.Alpha : c.PlacedAlpha()) * 100.0)));
                if (c.ClassCtor != null) node.Nodes.Add(new TreeNode("class = " + GfxVm.Describe(c.ClassCtor)));
                foreach (var ch in c.Children.Values)
                {
                    var key = ch.Name ?? ("instance" + ch.Depth);
                    node.Nodes.Add(MakeInspNode(key, ChildPath(it.Path, key), ch));
                }
                foreach (var kv in c.Vars) node.Nodes.Add(MakeInspNode(kv.Key, ChildPath(it.Path, kv.Key), kv.Value));
                return;
            }
            var o = it.Value as AsObject;
            if (o == null) return;
            if (o.Items != null)
                for (int i = 0; (i < o.Items.Count) && (i < 500); i++) node.Nodes.Add(MakeInspNode("[" + i + "]", it.Path + "[" + i + "]", o.Items[i]));
            foreach (var kv in o.Props) if (kv.Key != "__constructor__") node.Nodes.Add(MakeInspNode(kv.Key, ChildPath(it.Path, kv.Key), kv.Value));
            if (o.Proto != null) node.Nodes.Add(MakeInspNode("__proto__", it.Path + ".__proto__", o.Proto));
        }

        //the live objects: the clips with their variables, and _global (where the classes are)
        private void BuildObjectTree()
        {
            objTree.BeginUpdate();
            try
            {
                objTree.Nodes.Clear();
                if (Movie == null) { objTree.Nodes.Add(new TreeNode("(nothing is running: pick the Stage or a clip in the Characters tab)")); return; }
                var root = MakeInspNode("_root", "_root", Movie.Root);
                objTree.Nodes.Add(root);
                objTree.Nodes.Add(MakeInspNode("_global", "_global", Movie.Vm.Global));
                root.Expand();
            }
            finally { objTree.EndUpdate(); }
        }

        //the scripts of the selected item (the stage: every script of the file)
        private void ShowCode()
        {
            var sb = new StringBuilder();
            int n = 0;
            foreach (var sc in File.Scripts)
            {
                if ((Target != null) && (sc.OwnerId != Target.Id)) continue;
                n++;
                AppendScript(sb, sc);
            }
            if (n == 0) sb.AppendLine((Target == null) ? "(this file has no scripts)" : "(no script on this item; the scripts of the clips inside it are under their own rows)");
            codeBox.Text = sb.ToString().TrimStart('\r', '\n');
            codeBox.SelectionStart = 0; codeBox.SelectionLength = 0;
        }

        private void ShowOutput()
        {
            if ((Movie == null) || (OutputShown == Movie.OutputVersion)) return;
            OutputShown = Movie.OutputVersion;
            var lines = new List<string>();
            if ((Target != null) && (LoadLog.Count > 0))
            {
                lines.Add("--- when the file loads (its main timeline) ---");
                lines.AddRange(LoadLog);
                lines.Add("--- this clip ---");
            }
            lines.AddRange(Movie.Output);
            outputBox.Text = string.Join("\r\n", lines).Replace("\r\n", "\n").Replace("\n", "\r\n");
            outputBox.SelectionStart = outputBox.TextLength;
            outputBox.ScrollToCaret();
        }

        private void List_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (list.SelectedItems.Count == 0) return;
            Target = list.SelectedItems[0].Tag as GfxCharacter;
            int frames = 1;
            var sp = Target as GfxSprite;
            //play the stage or the picked clip: its scripts run, the clips on it get their own state
            Movie = null;
            if ((File != null) && ((Target == null) || (sp != null)))
            {
                try { Movie = new GfxMovie(File, sp, nestedButton.Checked); }
                catch (Exception ex) { outputBox.Text = "Could not start the movie: " + ex.Message; }
            }
            OutputShown = -1;
            ShowOutput();
            ShowCode();
            if ((tabs != null) && (tabs.SelectedTab == objPage)) BuildObjectTree();
            if ((Target != null) && IsScriptPackage(Target)) tabs.SelectedTab = outputPage;   //a class has nothing to draw: its code is what to look at
            if (Target == null) frames = File.Root.FrameCount;
            else if (sp != null) frames = sp.Timeline.FrameCount;
            SyncingFrame = true;
            try
            {
                frameBar.Maximum = Math.Max(0, frames - 1);
                frameBar.Value = Math.Min(Movie != null ? Movie.Root.Frame : frameBar.Value, frameBar.Maximum);
            }
            finally { SyncingFrame = false; }
            Frame = frameBar.Value;
            frameBar.Enabled = frames > 1;
            playCheck.Enabled = frames > 1 || Target == null || sp != null;
            UpdateFrameLabel();
            FitView();
        }

        private void UpdateFrameLabel()
        {
            frameLabel.Text = "Frame " + (frameBar.Value + 1) + " / " + (frameBar.Maximum + 1);
        }

        //bounds of what is shown, in twips
        private RectangleF GetTargetBounds()
        {
            if (Target == null) return new RectangleF(File.Stage.XMin, File.Stage.YMin, Math.Max(20, File.Stage.Width), Math.Max(20, File.Stage.Height));
            var b = Renderer.GetBounds(Target, Frame);
            if (b.IsEmpty || b.Width < 1 || b.Height < 1)
            {
                var bmp = Target as GfxBitmap;
                if (bmp != null) return new RectangleF(0, 0, Math.Max(20, bmp.Width * 20), Math.Max(20, bmp.Height * 20));
                return new RectangleF(0, 0, 2000, 2000);
            }
            return b;
        }

        private void FitView()
        {
            if (File == null) return;
            var b = GetTargetBounds();
            float w = b.Width / 20f, h = b.Height / 20f;
            float cw = Math.Max(50, canvas.ClientSize.Width - 24), ch = Math.Max(50, canvas.ClientSize.Height - 24);
            Zoom = Math.Max(0.02f, Math.Min(64f, Math.Min(cw / w, ch / h)));
            Pan = new PointF((canvas.ClientSize.Width - w * Zoom) / 2f - b.X / 20f * Zoom, (canvas.ClientSize.Height - h * Zoom) / 2f - b.Y / 20f * Zoom);
            canvas.Invalidate();
            UpdateZoomLabel();
        }

        private void SetZoomCentered(float z)
        {
            SetZoomAt(z, new PointF(canvas.ClientSize.Width / 2f, canvas.ClientSize.Height / 2f));
        }
        private void SetZoomAt(float z, PointF at)
        {
            z = Math.Max(0.02f, Math.Min(64f, z));
            Pan = new PointF(at.X - (at.X - Pan.X) * z / Zoom, at.Y - (at.Y - Pan.Y) * z / Zoom);
            Zoom = z;
            canvas.Invalidate();
            UpdateZoomLabel();
        }
        private void UpdateZoomLabel() { zoomLabel.Text = (int)Math.Round(Zoom * 100) + "%"; }

        private void Canvas_MouseWheel(object sender, MouseEventArgs e)
        {
            if (File == null) return;
            SetZoomAt(e.Delta > 0 ? Zoom * 1.2f : Zoom / 1.2f, e.Location);
        }
        private void Canvas_MouseDown(object sender, MouseEventArgs e)
        {
            canvas.Focus();
            if ((e.Button == MouseButtons.Left) || (e.Button == MouseButtons.Middle))
            {
                Dragging = true; DragStart = e.Location; DragPan = Pan; canvas.Cursor = Cursors.SizeAll;
            }
        }
        private void Canvas_MouseMove(object sender, MouseEventArgs e)
        {
            if (Dragging)
            {
                Pan = new PointF(DragPan.X + e.X - DragStart.X, DragPan.Y + e.Y - DragStart.Y);
                canvas.Invalidate();
            }
            else if (File != null)
            {
                statusLabel.Text = ((e.X - Pan.X) / Zoom).ToString("0.0") + ", " + ((e.Y - Pan.Y) / Zoom).ToString("0.0") + "  px" + (Renderer?.LastStats != null ? "    " + Renderer.LastStats : "");
            }
        }

        private void DrawBackground(Graphics g, Rectangle r)
        {
            switch (bgCombo.SelectedIndex)
            {
                default:
                case 0: g.Clear(Color.FromArgb(48, 48, 52)); break;
                case 1: g.Clear(Color.FromArgb(235, 235, 235)); break;
                case 3: g.Clear(Color.Black); break;
                case 2:
                    {
                        g.Clear(Color.FromArgb(200, 200, 200));
                        using (var br = new SolidBrush(Color.FromArgb(160, 160, 160)))
                        {
                            for (int y = 0; y < r.Height; y += 16)
                                for (int x = ((y / 16) % 2) * 16; x < r.Width; x += 32)
                                    g.FillRectangle(br, x, y, 16, 16);
                        }
                        break;
                    }
            }
        }

        private void Canvas_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            DrawBackground(g, canvas.ClientRectangle);
            if ((File == null) || (Renderer == null)) return;
            RenderError = null;
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.TranslateTransform(Pan.X, Pan.Y);
                g.ScaleTransform(Zoom / 20f, Zoom / 20f);
                RenderScene(g);
            }
            catch (Exception ex)
            {
                RenderError = ex.Message;
            }
            g.ResetTransform();
            if ((Target == null) && !RootHasContent())
            {
                using (var br = new SolidBrush(Color.FromArgb(230, 230, 230)))
                    g.DrawString("The main timeline of this file is empty.\nIt is a library of clips that the game's script puts on screen.\nPick a clip in the list on the left (try the ones with a name).", SystemFonts.MessageBoxFont, br, 16, 16);
            }
            if (RenderError != null)
                g.DrawString("Draw error: " + RenderError, SystemFonts.DefaultFont, Brushes.OrangeRed, 8, 8);
        }

        //draws the current target; g is already transformed to twips
        private void RenderScene(Graphics g)
        {
            Renderer.PixelScale = Zoom / 20f;
            Renderer.GlyphColor = (bgCombo.SelectedIndex == 1) || (bgCombo.SelectedIndex == 2) ? Color.FromArgb(30, 30, 34) : Color.FromArgb(235, 235, 235);
            if (Target == null)
            {
                var st = File.Stage;
                var fill = File.HasBackground ? Color.FromArgb(File.Background.R, File.Background.G, File.Background.B) : Color.White;
                using (var br = new SolidBrush(fill)) g.FillRectangle(br, st.XMin, st.YMin, st.Width, st.Height);
                var state = g.Save();
                g.SetClip(new RectangleF(st.XMin, st.YMin, st.Width, st.Height));
                if (Movie != null) Renderer.DrawMovie(g, Movie); else Renderer.DrawStage(g, Frame);
                g.Restore(state);
                using (var pen = new Pen(Color.FromArgb(120, 128, 128, 128), 1f / Renderer.PixelScale))
                    g.DrawRectangle(pen, st.XMin, st.YMin, st.Width, st.Height);
            }
            else
            {
                if ((Movie != null) && (Target is GfxSprite)) Renderer.DrawMovie(g, Movie); else Renderer.DrawCharacter(g, Target.Id, Frame);
            }
        }

        private void SavePng()
        {
            if ((File == null) || (Renderer == null)) return;
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = "PNG image|*.png";
                var baseName = Path.GetFileNameWithoutExtension(FileName ?? "gfx");
                dlg.FileName = (Target == null) ? baseName + ".png" : baseName + "_" + Target.Id + (string.IsNullOrEmpty(Target.Name) ? "" : "_" + Target.Name) + ".png";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var b = GetTargetBounds();
                    float scale = Math.Max(1f, Zoom);
                    int w = (int)Math.Ceiling(b.Width / 20f * scale), h = (int)Math.Ceiling(b.Height / 20f * scale);
                    if ((w > 8192) || (h > 8192)) { var k = 8192f / Math.Max(w, h); scale *= k; w = (int)Math.Ceiling(b.Width / 20f * scale); h = (int)Math.Ceiling(b.Height / 20f * scale); }
                    using (var bmp = new Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format32bppArgb))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.ScaleTransform(scale / 20f, scale / 20f);
                        g.TranslateTransform(-b.X, -b.Y);
                        RenderScene(g);
                        bmp.Save(dlg.FileName, ImageFormat.Png);
                    }
                    statusLabel.Text = "Saved " + dlg.FileName;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not save the image:\n" + ex.Message, "Save PNG", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }
    }
}
