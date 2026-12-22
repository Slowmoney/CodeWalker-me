using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Color = System.Drawing.Color;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace CodeWalker.ParticleViewer
{
    /// <summary>
    /// Particle effect (.ypt) viewer: the effect plays on a timeline, every emitter / particle rule / behaviour / shader var / texture
    /// is listed in the tree and can be edited (property grid and keyframe curves). Changes are visible immediately.
    /// </summary>
    public class ParticleViewerForm : Form
    {
        private YptFile ypt;
        private string fileName;
        private ExploreForm explorer;
        private ParticleSimulation sim;
        private ParticleSoftRenderer renderer;
        private readonly List<ParticleEffectRule> effects = new List<ParticleEffectRule>();

        //ui
        private ToolStrip toolbar;
        private ToolStripButton btnPlay, btnStop, btnStep, btnFrame;
        private ToolStripButton chkLoop, chkPre, chkGrid, chkSmall, chkRefract;
        private ToolStripComboBox cmbEffect, cmbSpeed, cmbScale, cmbAlpha;
        private TreeView tree;
        private RenderView view;
        private TimelineControl timeline;
        private PropertyGrid grid;
        private KeyframeGraphControl graph;
        private PictureBox texPic;
        private Label texInfo;
        private NumericUpDown atlasCols, atlasRows;
        private TabControl tabs;
        private Label status;
        private PtfxProblemsPanel problems;
        private TabPage problemsPage;
        private TabControl bottomTabs;

        private readonly Timer timer = new Timer();
        private readonly Stopwatch clock = new Stopwatch();
        private bool playing;
        private bool dirty;       //the effect was edited: rebuild and re-simulate at the next tick
        private bool needsDraw = true;
        private bool updatingUi;
        private ParticleRule currentRule;
        private double lastTick;

        public ParticleViewerForm(ExploreForm owner = null)
        {
            explorer = owner;
            Text = "Particle Viewer";
            Size = new Size(1500, 900);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            DoubleBuffered = true;
            BuildUi();
            timer.Interval = 16;
            timer.Tick += OnTick;
            timer.Start();
        }

        // ---------------------------------------------------------------- ui

        private static readonly Color Dark = Color.FromArgb(37, 37, 41);
        private static readonly Color Darker = Color.FromArgb(28, 28, 32);

        private void BuildUi()
        {
            BackColor = Dark; ForeColor = Color.Gainsboro;

            toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, BackColor = Color.FromArgb(48, 48, 54), ForeColor = Color.Gainsboro, Renderer = new ToolStripProfessionalRenderer(new DarkColors()) };
            btnPlay = Btn("Play", "Play / pause (Space)", (s, e) => TogglePlay());
            btnStop = Btn("Stop", "Back to the start (Home)", (s, e) => Stop());
            btnStep = Btn("Step", "One frame forward (Right)", (s, e) => StepFrame(1));
            toolbar.Items.AddRange(new ToolStripItem[] { btnPlay, btnStop, btnStep, new ToolStripSeparator() });
            chkLoop = Chk("Loop", "Wrap around at the end of the effect (the game does this for looping effects)", (s, e) => { sim.Loop = chkLoop.Checked; Resim(); });
            chkPre = Chk("Pre-update", "Start already running for effects with a pre-update time", (s, e) => { sim.PreUpdate = chkPre.Checked; Resim(); });
            toolbar.Items.AddRange(new ToolStripItem[] { chkLoop, chkPre });
            cmbSpeed = Combo(new[] { "0.1x", "0.25x", "0.5x", "1x", "2x" }, 3, 55);
            toolbar.Items.Add(new ToolStripLabel("Speed") { ForeColor = Color.Silver });
            toolbar.Items.Add(cmbSpeed);
            toolbar.Items.Add(new ToolStripSeparator());
            toolbar.Items.Add(new ToolStripLabel("Effect") { ForeColor = Color.Silver });
            cmbEffect = Combo(new string[0], -1, 240);
            cmbEffect.SelectedIndexChanged += (s, e) => { if (!updatingUi && (cmbEffect.SelectedIndex >= 0)) SelectEffect(effects[cmbEffect.SelectedIndex], true); };
            toolbar.Items.Add(cmbEffect);
            toolbar.Items.Add(new ToolStripSeparator());
            chkGrid = Chk("Grid", "Ground grid and axes", (s, e) => { renderer.ShowGrid = chkGrid.Checked; Draw(); });
            updatingUi = true; chkGrid.Checked = true; updatingUi = false;
            chkSmall = Chk("Tiny visible", "Draw very small particles at least 3 pixels wide so they can be seen", (s, e) => { renderer.MinSpritePx = chkSmall.Checked ? 1.5f : 0; Draw(); });
            chkRefract = Chk("Refraction", "Show distortion (refraction) sprites, faintly", (s, e) => { renderer.ShowRefraction = chkRefract.Checked; Draw(); });
            updatingUi = true; chkRefract.Checked = true; updatingUi = false;
            toolbar.Items.AddRange(new ToolStripItem[] { chkGrid, chkSmall, chkRefract });
            toolbar.Items.Add(new ToolStripLabel("Alpha") { ForeColor = Color.Silver });
            cmbAlpha = Combo(new[] { "x1", "x2", "x4", "x8" }, 0, 45);
            cmbAlpha.SelectedIndexChanged += (s, e) => { if (renderer == null) return; renderer.AlphaBoost = (float)Math.Pow(2, cmbAlpha.SelectedIndex); Draw(); };
            toolbar.Items.Add(cmbAlpha);
            toolbar.Items.Add(new ToolStripLabel("Quality") { ForeColor = Color.Silver });
            cmbScale = Combo(new[] { "100%", "75%", "50%", "33%" }, 1, 55);
            cmbScale.SelectedIndexChanged += (s, e) => Draw();
            toolbar.Items.Add(cmbScale);
            btnFrame = Btn("Frame", "Move the camera so the particles fit", (s, e) => { renderer.Frame(sim); Draw(); });
            toolbar.Items.Add(btnFrame);
            toolbar.Items.Add(new ToolStripSeparator());
            toolbar.Items.Add(Btn("Screenshot", "Save the view as PNG", (s, e) => Screenshot()));
            toolbar.Items.Add(Btn("Save YPT…", "Save the (edited) particle file", (s, e) => SaveAs()));
            toolbar.Items.Add(Btn("Model viewer", "Open the models and textures of this file in the model viewer", (s, e) => OpenModelViewer()));

            tree = new TreeView { Dock = DockStyle.Fill, BackColor = Darker, ForeColor = Color.Gainsboro, BorderStyle = BorderStyle.None, HideSelection = false, ShowNodeToolTips = true };
            tree.AfterSelect += OnTreeSelect;

            view = new RenderView(this) { Dock = DockStyle.Fill };
            timeline = new TimelineControl { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 8.25f) };
            timeline.TimeChanged += t => { SeekTo(t); };
            timeline.TrackSelected += ev => SelectTreeNodeFor(ev.Event);
            timeline.MuteChanged += () => { Resim(); };

            grid = new PropertyGrid { Dock = DockStyle.Fill, BackColor = Dark, ViewBackColor = Darker, ViewForeColor = Color.Gainsboro, LineColor = Color.FromArgb(60, 60, 66), CategoryForeColor = Color.Silver, HelpBackColor = Dark, HelpForeColor = Color.Silver, CommandsBackColor = Dark, SelectedItemWithFocusBackColor = Color.FromArgb(60, 90, 140), SelectedItemWithFocusForeColor = Color.White, ToolbarVisible = false, PropertySort = PropertySort.NoSort };
            grid.PropertyValueChanged += (s, e) => { dirty = true; RefreshGraphList(); problems?.Schedule(); };

            graph = new KeyframeGraphControl { Dock = DockStyle.Fill };
            graph.Changed += () => { dirty = true; problems?.Schedule(); };

            var texPanel = new Panel { Dock = DockStyle.Fill, BackColor = Darker };
            texPic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(18, 18, 20) };
            var texTop = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 92, Padding = new Padding(4), BackColor = Dark };
            texInfo = new Label { AutoSize = true, MaximumSize = new Size(400, 0), ForeColor = Color.Silver, Text = "Select a texture or a particle rule", Margin = new Padding(3, 4, 12, 0) };
            atlasCols = new NumericUpDown { Minimum = 1, Maximum = 16, Value = 1, Width = 50 };
            atlasRows = new NumericUpDown { Minimum = 1, Maximum = 16, Value = 1, Width = 50 };
            atlasCols.ValueChanged += OnAtlasChanged; atlasRows.ValueChanged += OnAtlasChanged;
            texTop.Controls.Add(texInfo);
            texTop.Controls.Add(new Label { Text = "Atlas columns", AutoSize = true, ForeColor = Color.Silver, Margin = new Padding(3, 6, 0, 0) });
            texTop.Controls.Add(atlasCols);
            texTop.Controls.Add(new Label { Text = "rows", AutoSize = true, ForeColor = Color.Silver, Margin = new Padding(3, 6, 0, 0) });
            texTop.Controls.Add(atlasRows);
            texPanel.Controls.Add(texPic);
            texPanel.Controls.Add(texTop);

            tabs = new TabControl { Dock = DockStyle.Fill };
            var tp1 = new TabPage("Properties") { BackColor = Dark }; tp1.Controls.Add(grid);
            var tp2 = new TabPage("Curves") { BackColor = Dark }; tp2.Controls.Add(graph);
            var tp3 = new TabPage("Texture") { BackColor = Dark }; tp3.Controls.Add(texPanel);
            tabs.TabPages.AddRange(new[] { tp1, tp2, tp3 });

            status = new Label { Dock = DockStyle.Bottom, Height = 20, ForeColor = Color.Silver, BackColor = Color.FromArgb(48, 48, 54), TextAlign = ContentAlignment.MiddleLeft };

            var centerSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, BackColor = Color.FromArgb(60, 60, 66), SplitterWidth = 5 };
            centerSplit.Panel1.Controls.Add(view);
            problems = new PtfxProblemsPanel();
            problems.CurrentEffectName = () => sim?.Effect?.Name.ToString();
            problems.OpenProblem += pr => { tabs.SelectedIndex = 0; SelectTreeNodeFor(pr.Target); };
            problems.Fixed += () => { dirty = true; grid.Refresh(); };
            problems.SummaryChanged += t => { if (problemsPage != null) problemsPage.Text = "Problems (" + t + ")"; };
            var timelinePage = new TabPage("Timeline") { BackColor = Dark, Padding = new Padding(0) };
            timelinePage.Controls.Add(timeline);
            problemsPage = new TabPage("Problems") { BackColor = Dark, Padding = new Padding(0) };
            problemsPage.Controls.Add(problems);
            bottomTabs = new TabControl { Dock = DockStyle.Fill };
            bottomTabs.TabPages.AddRange(new[] { timelinePage, problemsPage });
            centerSplit.Panel2.Controls.Add(bottomTabs);
            bottomTabs.SelectedIndexChanged += (s2, e2) =>
            {
                //the list needs more room than the timeline
                if ((bottomTabs.SelectedTab == problemsPage) && (centerSplit.Panel2.Height < 240) && (centerSplit.Height > 480))
                    centerSplit.SplitterDistance = Math.Max(200, centerSplit.Height - 260);
            };
            var rightSplit = new SplitContainer { Dock = DockStyle.Fill, BackColor = Color.FromArgb(60, 60, 66), SplitterWidth = 5 };
            rightSplit.Panel1.Controls.Add(centerSplit);
            rightSplit.Panel2.Controls.Add(tabs);
            var leftSplit = new SplitContainer { Dock = DockStyle.Fill, BackColor = Color.FromArgb(60, 60, 66), SplitterWidth = 5 };
            leftSplit.Panel1.Controls.Add(tree);
            leftSplit.Panel2.Controls.Add(rightSplit);

            Controls.Add(leftSplit);
            Controls.Add(status);
            Controls.Add(toolbar);

            Load += (s, e) =>
            {
                try
                {
                    leftSplit.SplitterDistance = 340;
                    rightSplit.SplitterDistance = Math.Max(300, rightSplit.Width - 430);
                    centerSplit.SplitterDistance = Math.Max(200, (int)(centerSplit.Height * 0.68));
                }
                catch { }
            };
            FormClosed += (s, e) => { timer.Stop(); timer.Dispose(); };
        }

        private ToolStripButton Btn(string text, string tip, EventHandler click)
        {
            var b = new ToolStripButton(text) { ToolTipText = tip, ForeColor = Color.Gainsboro, DisplayStyle = ToolStripItemDisplayStyle.Text };
            b.Click += click;
            return b;
        }
        private ToolStripButton Chk(string text, string tip, EventHandler changed)
        {
            var b = new ToolStripButton(text) { ToolTipText = tip, CheckOnClick = true, ForeColor = Color.Gainsboro, DisplayStyle = ToolStripItemDisplayStyle.Text };
            b.CheckedChanged += (s, e) => { if (!updatingUi) changed(s, e); };
            return b;
        }
        private ToolStripComboBox Combo(string[] items, int sel, int width)
        {
            var c = new ToolStripComboBox { AutoSize = false, DropDownStyle = ComboBoxStyle.DropDownList, Width = width, BackColor = Color.FromArgb(60, 60, 66), ForeColor = Color.Gainsboro, FlatStyle = FlatStyle.Flat };
            c.Items.AddRange(items);
            if (sel >= 0) c.SelectedIndex = sel;
            return c;
        }

        private class DarkColors : ProfessionalColorTable
        {
            public override Color ToolStripGradientBegin { get { return Color.FromArgb(48, 48, 54); } }
            public override Color ToolStripGradientMiddle { get { return Color.FromArgb(48, 48, 54); } }
            public override Color ToolStripGradientEnd { get { return Color.FromArgb(48, 48, 54); } }
            public override Color ButtonSelectedHighlight { get { return Color.FromArgb(70, 70, 80); } }
            public override Color ButtonSelectedGradientBegin { get { return Color.FromArgb(70, 70, 80); } }
            public override Color ButtonSelectedGradientMiddle { get { return Color.FromArgb(70, 70, 80); } }
            public override Color ButtonSelectedGradientEnd { get { return Color.FromArgb(70, 70, 80); } }
            public override Color ButtonCheckedGradientBegin { get { return Color.FromArgb(70, 100, 150); } }
            public override Color ButtonCheckedGradientMiddle { get { return Color.FromArgb(70, 100, 150); } }
            public override Color ButtonCheckedGradientEnd { get { return Color.FromArgb(70, 100, 150); } }
            public override Color ButtonPressedGradientBegin { get { return Color.FromArgb(90, 120, 170); } }
            public override Color ButtonPressedGradientMiddle { get { return Color.FromArgb(90, 120, 170); } }
            public override Color ButtonPressedGradientEnd { get { return Color.FromArgb(90, 120, 170); } }
            public override Color ButtonSelectedBorder { get { return Color.FromArgb(110, 140, 190); } }
            public override Color ButtonCheckedHighlight { get { return Color.FromArgb(70, 100, 150); } }
            public override Color SeparatorDark { get { return Color.FromArgb(80, 80, 86); } }
            public override Color SeparatorLight { get { return Color.FromArgb(80, 80, 86); } }
            public override Color ToolStripBorder { get { return Color.FromArgb(48, 48, 54); } }
        }

        // ---------------------------------------------------------------- loading

        public void LoadYpt(YptFile y, string name)
        {
            ypt = y;
            fileName = name;
            Text = "Particle Viewer - " + name;
            effects.Clear();
            var list = y?.PtfxList?.EffectRuleDictionary?.EffectRules?.data_items;
            if (list != null) effects.AddRange(list.Where(x => x != null));
            renderer = new ParticleSoftRenderer(y);
            renderer.ShowGrid = true;
            problems.SetFile(y, name);

            updatingUi = true;
            cmbEffect.Items.Clear();
            foreach (var e in effects) cmbEffect.Items.Add(e.Name.ToString());
            updatingUi = false;
            BuildTree();
            if (effects.Count > 0)
            {
                //the biggest effect is usually the "main" one; start with the first that has the longest list of events
                var main = effects.OrderByDescending(e => e.EventEmittersCount).First();
                SelectEffect(main, true);
                var node = FindNode(tree.Nodes, main);
                if (node != null) tree.SelectedNode = node;
            }
        }

        public static bool HasEffects(YptFile y)
        {
            var l = y?.PtfxList?.EffectRuleDictionary?.EffectRules?.data_items;
            return (l != null) && (l.Length > 0);
        }

        private void SelectEffect(ParticleEffectRule e, bool frame)
        {
            if ((sim != null) && (sim.Effect == e)) return;
            bool loop = (sim != null) ? sim.Loop : false;
            sim = new ParticleSimulation(ypt, e);
            updatingUi = true;
            cmbEffect.SelectedIndex = effects.IndexOf(e);
            chkLoop.Checked = sim.Loop;
            chkPre.Checked = sim.PreUpdate;
            updatingUi = false;
            timeline.Sim = sim;
            problems?.EffectChanged();
            playing = false; btnPlay.Text = "Play";
            sim.SeekTo(0);
            if (frame)
            {
                //look at the effect somewhere in the middle of its life to find a good camera distance
                sim.SeekTo(Math.Min(2.0f, Math.Max(0.5f, sim.TimelineLength * 0.4f)));
                renderer.Frame(sim);
                sim.SeekTo(0);
            }
            timeline.Time = 0;
            Draw();
        }

        // ---------------------------------------------------------------- tree

        private void BuildTree()
        {
            tree.BeginUpdate();
            tree.Nodes.Clear();
            var root = new TreeNode(fileName ?? "ypt") { Tag = ypt?.PtfxList };
            tree.Nodes.Add(root);
            var fx = new TreeNode("Effects (" + effects.Count + ")");
            root.Nodes.Add(fx);
            foreach (var e in effects)
            {
                var en = new TreeNode(e.Name.ToString()) { Tag = e };
                fx.Nodes.Add(en);
                var evs = e.EventEmitters?.data_items;
                for (int i = 0; (evs != null) && (i < e.EventEmittersCount) && (i < evs.Length); i++)
                {
                    var ev = evs[i];
                    if (ev == null) continue;
                    var evn = new TreeNode("Event " + i + ": " + ev.EmitterRuleName + "  [" + ev.StartRatio.ToString("0.##") + " – " + ev.EndRatio.ToString("0.##") + "]") { Tag = ev };
                    en.Nodes.Add(evn);
                    var er = ev.EmitterRule;
                    if (er != null)
                    {
                        var ern = new TreeNode("Emitter: " + er.Name) { Tag = er };
                        evn.Nodes.Add(ern);
                        AddDomain(ern, "Creation domain", er.CreationDomainObj);
                        AddDomain(ern, "Target domain", er.TargetDomainObj);
                        AddDomain(ern, "Attractor domain", er.AttractorDomainObj);
                    }
                    var pr = ev.ParticleRule;
                    if (pr != null)
                    {
                        var prn = new TreeNode("Particle: " + pr.Name + "  (blend " + pr.BlendSet + ")") { Tag = pr };
                        evn.Nodes.Add(prn);
                        var bn = new TreeNode("Behaviours");
                        prn.Nodes.Add(bn);
                        var behs = pr.AllBehaviours?.data_items;
                        if (behs != null) foreach (var b in behs) if (b != null) bn.Nodes.Add(new TreeNode(b.Type.ToString()) { Tag = b });
                        var sn = new TreeNode("Shader vars");
                        prn.Nodes.Add(sn);
                        var svs = pr.ShaderVars?.data_items;
                        if (svs != null)
                            foreach (var sv in svs)
                            {
                                if (sv == null) continue;
                                string label = sv.GetType().Name.Replace("ParticleShaderVar", "") + ": " + sv.Name;
                                var tv = sv as ParticleShaderVarTexture;
                                if (tv != null) label = "Texture " + sv.Name + " = " + tv.TextureName;
                                sn.Nodes.Add(new TreeNode(label) { Tag = sv });
                            }
                    }
                }
            }
            var tx = ypt?.PtfxList?.TextureDictionary?.Textures?.data_items;
            if ((tx != null) && (tx.Length > 0))
            {
                var tn = new TreeNode("Textures (" + tx.Length + ")");
                root.Nodes.Add(tn);
                foreach (var t in tx) if (t != null) tn.Nodes.Add(new TreeNode(t.Name + "  " + t.Width + "x" + t.Height + " " + t.Format) { Tag = t });
            }
            var dr = ypt?.PtfxList?.DrawableDictionary?.Drawables?.data_items;
            if ((dr != null) && (dr.Length > 0))
            {
                var dn = new TreeNode("Models (" + dr.Length + ")");
                root.Nodes.Add(dn);
                for (int i = 0; i < dr.Length; i++) if (dr[i] != null) dn.Nodes.Add(new TreeNode("Model " + i) { Tag = dr[i] });
            }
            root.Expand(); fx.Expand();
            foreach (TreeNode n in fx.Nodes) n.Expand();
            tree.EndUpdate();
        }

        private void AddDomain(TreeNode parent, string label, ParticleDomain d)
        {
            if (d == null) return;
            parent.Nodes.Add(new TreeNode(label + ": " + d.DomainType) { Tag = d });
        }

        private TreeNode FindNode(TreeNodeCollection nodes, object tag)
        {
            foreach (TreeNode n in nodes)
            {
                if (n.Tag == tag) return n;
                var c = FindNode(n.Nodes, tag);
                if (c != null) return c;
            }
            return null;
        }

        private void SelectTreeNodeFor(object tag)
        {
            var n = FindNode(tree.Nodes, tag);
            if (n != null) { tree.SelectedNode = n; n.EnsureVisible(); }
        }

        private void OnTreeSelect(object sender, TreeViewEventArgs e)
        {
            var tag = e.Node?.Tag;
            //switch the played effect when the node belongs to another one
            for (var n = e.Node; n != null; n = n.Parent)
            {
                var fx = n.Tag as ParticleEffectRule;
                if (fx != null) { SelectEffect(fx, true); break; }
            }
            grid.SelectedObject = tag;
            var props = CollectProps(tag);
            graph.SetProps(props);
            if (props.Count > 0 && (tabs.SelectedIndex == 2) && !(tag is ParticleRule) && !(tag is Texture)) tabs.SelectedIndex = 1;

            var ev = tag as ParticleEventEmitter;
            timeline.SelectedEvent = (ev != null) ? sim?.Events.FirstOrDefault(x => x.Event == ev) : null;

            currentRule = tag as ParticleRule;
            if (currentRule == null && tag is ParticleShaderVarTexture) currentRule = (e.Node.Parent?.Parent?.Tag as ParticleRule);
            if (currentRule == null && tag is ParticleBehaviour) currentRule = (e.Node.Parent?.Parent?.Tag as ParticleRule);
            ShowTexture(tag as Texture ?? (currentRule != null ? renderer.GetRuleTexture(currentRule) : null));
            Draw();
        }

        private void RefreshGraphList()
        {
            //the property grid changed something that might have changed the keyframe lists (rarely)
            graph.SetProps(CollectProps(grid.SelectedObject));
        }

        /// <summary>All keyframe properties of an object: the ones of the object itself, of its domains or of its behaviours.</summary>
        private List<ParticleKeyframeProp> CollectProps(object o)
        {
            var res = new List<ParticleKeyframeProp>();
            void add(ParticleKeyframeProp p) { if ((p != null) && !res.Contains(p)) res.Add(p); }
            void addAll(object x)
            {
                if (x == null) return;
                foreach (var pi in x.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (pi.GetIndexParameters().Length > 0) continue;
                    if (pi.PropertyType == typeof(ParticleKeyframeProp)) { try { add((ParticleKeyframeProp)pi.GetValue(x)); } catch { } }
                }
                var b = x as ParticleBehaviour;
                var kl = (b != null) ? b.KeyframeProps?.data_items : null;
                if (kl != null) foreach (var k in kl) add(k);
            }
            if (o is ParticleEmitterRule)
            {
                var er = (ParticleEmitterRule)o;
                var kp = er.KeyframeProps;
                if (kp != null) foreach (var k in kp) add(k);
                addAll(er.CreationDomainObj); addAll(er.TargetDomainObj); addAll(er.AttractorDomainObj);
            }
            else if (o is ParticleDomain) { addAll(o); }
            else if (o is ParticleBehaviour) { addAll(o); }
            else if (o is ParticleRule)
            {
                var behs = ((ParticleRule)o).AllBehaviours?.data_items;
                if (behs != null) foreach (var b in behs) addAll(b);
            }
            return res;
        }

        // ---------------------------------------------------------------- texture panel

        private void ShowTexture(Texture t)
        {
            var old = texPic.Image;
            texPic.Image = null;
            old?.Dispose();
            updatingUi = true;
            if (currentRule != null)
            {
                var se = sim?.Events.FirstOrDefault(x => x.Rule == currentRule);
                int frames = (se != null) ? se.FrameCount : Math.Max(1, (int)currentRule.TexFrameIDMax + 1);
                var a = (se != null) ? renderer.GetAtlas(se) : new Point(1, 1);
                atlasCols.Value = Math.Max(1, Math.Min(16, a.X)); atlasRows.Value = Math.Max(1, Math.Min(16, a.Y));
                atlasCols.Enabled = atlasRows.Enabled = true;
                texInfo.Text = "Rule " + currentRule.Name + ": frames 0.." + (frames - 1) + ".  The atlas layout is guessed; correct it here if frames look wrong.";
            }
            else
            {
                atlasCols.Enabled = atlasRows.Enabled = false;
                texInfo.Text = (t != null) ? "" : "Select a texture or a particle rule";
            }
            updatingUi = false;
            if (t != null)
            {
                texPic.Image = ParticleSoftRenderer.TextureToBitmap(t, 0);
                texInfo.Text = t.Name + "  " + t.Width + "x" + t.Height + "  " + t.Format + "  mips " + t.Levels + (texInfo.Text.Length > 0 ? "\r\n" + texInfo.Text : "");
            }
        }

        private void OnAtlasChanged(object sender, EventArgs e)
        {
            if (updatingUi || (currentRule == null)) return;
            renderer.AtlasOverride[currentRule] = new Point((int)atlasCols.Value, (int)atlasRows.Value);
            Draw();
        }

        // ---------------------------------------------------------------- playback

        private float Speed
        {
            get
            {
                float[] v = { 0.1f, 0.25f, 0.5f, 1f, 2f };
                return v[Math.Max(0, Math.Min(v.Length - 1, cmbSpeed.SelectedIndex))];
            }
        }

        private void TogglePlay()
        {
            if (sim == null) return;
            playing = !playing;
            if (playing && !sim.Loop && !sim.Infinite && (sim.Time >= sim.TimelineLength - 1e-3f)) sim.SeekTo(0);
            btnPlay.Text = playing ? "Pause" : "Play";
            lastTick = 0; clock.Restart();
        }

        private void Stop()
        {
            playing = false; btnPlay.Text = "Play";
            SeekTo(0);
        }

        private void StepFrame(int n)
        {
            if (sim == null) return;
            playing = false; btnPlay.Text = "Play";
            if (n > 0) { sim.Advance(ParticleSimulation.Step * n, false); }
            else SeekTo(Math.Max(0, sim.Time - ParticleSimulation.Step * (-n)));
            timeline.Time = sim.Time;
            Draw();
        }

        private void SeekTo(float t)
        {
            if (sim == null) return;
            sim.SeekTo(t);
            timeline.Time = sim.Time;
            Draw();
        }

        /// <summary>Simulates again up to the current time (after an edit, a mute or a changed option).</summary>
        private void Resim()
        {
            if (sim == null) return;
            float t = sim.Time;
            sim.SeekTo(t);
            timeline.Time = sim.Time;
            timeline.Invalidate();
            Draw();
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (sim == null) return;
            if (dirty)
            {
                dirty = false;
                sim.Rebuild();
                Resim();
            }
            if (playing)
            {
                double now = clock.Elapsed.TotalSeconds;
                double dt = (lastTick == 0) ? 0 : Math.Min(0.1, now - lastTick);
                lastTick = now;
                sim.Advance((float)(dt * Speed));
                timeline.Time = sim.Time;
                if (!sim.Loop && !sim.Infinite && (sim.Time >= sim.TimelineLength - 1e-3f))
                {
                    playing = false; btnPlay.Text = "Play";
                }
                needsDraw = true;
            }
            if (needsDraw && view.IsHandleCreated)
            {
                needsDraw = false;
                view.Invalidate();
            }
        }

        private void Draw() { needsDraw = true; }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (!(ActiveControl is TextBoxBase) && !(ActiveControl is NumericUpDown) && !(ActiveControl is PropertyGrid) && !(ActiveControl is ComboBox))
            {
                if (keyData == Keys.Space) { TogglePlay(); return true; }
                if (keyData == Keys.Right) { StepFrame(1); return true; }
                if (keyData == Keys.Left) { StepFrame(-1); return true; }
                if (keyData == Keys.Home) { Stop(); return true; }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---------------------------------------------------------------- actions

        private void Screenshot()
        {
            using (var dlg = new SaveFileDialog { Filter = "PNG|*.png", FileName = (sim?.Effect?.Name.ToString() ?? "particles") + ".png" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                using (var bmp = renderer.Render(sim, Math.Max(16, view.Width), Math.Max(16, view.Height)))
                    bmp.Save(dlg.FileName, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        private void SaveAs()
        {
            if (ypt == null) return;
            using (var dlg = new SaveFileDialog { Filter = "YPT|*.ypt", FileName = fileName ?? "effect.ypt" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var data = ypt.Save();
                    File.WriteAllBytes(dlg.FileName, data);
                    status.Text = "Saved " + dlg.FileName + " (" + data.Length + " bytes)";
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not save: " + ex.Message, "Particle Viewer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void OpenModelViewer()
        {
            var f = new CodeWalker.Forms.ModelForm(explorer, null, true);
            f.Show();
            f.LoadParticles(ypt);
        }

        // ---------------------------------------------------------------- render view

        private class RenderView : Control
        {
            private ParticleViewerForm p;
            private Point last;
            private Bitmap cache;

            public RenderView(ParticleViewerForm owner)
            {
                p = owner;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                BackColor = Color.Black;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                if ((p.sim == null) || (p.renderer == null) || (Width < 8) || (Height < 8)) { g.Clear(Color.Black); return; }
                float[] scales = { 1.0f, 0.75f, 0.5f, 0.33f };
                float sc = scales[Math.Max(0, Math.Min(scales.Length - 1, p.cmbScale.SelectedIndex))];
                int w = Math.Max(16, (int)(Width * sc)), h = Math.Max(16, (int)(Height * sc));
                var sw = Stopwatch.StartNew();
                using (var bmp = p.renderer.Render(p.sim, w, h))
                {
                    g.InterpolationMode = (sc < 1) ? InterpolationMode.Bilinear : InterpolationMode.NearestNeighbor;
                    g.DrawImage(bmp, 0, 0, Width, Height);
                }
                long ms = sw.ElapsedMilliseconds;
                string hud = "t " + p.sim.Time.ToString("0.00") + " / " + p.sim.TimelineLength.ToString("0.00") + " s    particles " + p.sim.Particles.Count + "    drawn " + p.renderer.LastSpriteCount + "    " + ms + " ms";
                g.DrawString(hud, Font, Brushes.Black, 9, 9);
                g.DrawString(hud, Font, Brushes.White, 8, 8);
                g.DrawString(p.sim.Effect.Name.ToString(), Font, Brushes.Silver, 8, 26);
                p.status.Text = "LMB rotate   MMB/RMB pan   wheel zoom   Space play/pause   Left/Right step   " + (p.sim.Loop ? "looping" : "once");
            }

            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); last = e.Location; }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (p.renderer == null) return;
                int dx = e.X - last.X, dy = e.Y - last.Y;
                last = e.Location;
                if (e.Button == MouseButtons.Left) { p.renderer.Orbit(-dx, dy); p.Draw(); }
                else if ((e.Button == MouseButtons.Middle) || (e.Button == MouseButtons.Right)) { p.renderer.Pan(dx, dy, Height); p.Draw(); }
            }
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                if (p.renderer == null) return;
                p.renderer.Zoom(e.Delta > 0 ? 0.85f : 1.0f / 0.85f);
                p.Draw();
            }
        }
    }
}
