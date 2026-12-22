using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.World;
using System.Numerics;
using CodeWalker.Mathematics;
using Vortice.Direct3D11;
using WeifenLuo.WinFormsUI.Docking;
using Point = System.Drawing.Point;

namespace CodeWalker.Studio
{
    /// <summary>A dock panel with a stable key, used to save and restore the layout.</summary>
    public class StudioPanel : DockContent
    {
        public string Key { get; private set; }
        public StudioPanel(string key, string title)
        {
            Key = key;
            Text = title;
            HideOnClose = true;     //closing a panel hides it, so it can be brought back from the View menu
        }
        protected override string GetPersistString() { return Key; }
    }

    /// <summary>The Panel the 3D view is drawn into: no background painting, so the swap chain isn't flickered over.</summary>
    public class RenderSurface : Panel
    {
        public RenderSurface()
        {
            SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint | ControlStyles.Selectable, true);
            TabStop = true;
        }
        protected override void OnPaintBackground(PaintEventArgs e) { }
    }

    /// <summary>
    /// Studio: browse vehicles, see them in 3D and try variants. One window, dock panels around a 3D view.
    /// All the user-toggled state lives in <see cref="State"/>; the render loop and MCP read it.
    /// </summary>
    public class StudioForm : Form, DXForm, IDXHost
    {
        public GameFileCache Gfc { get; private set; }
        public DataLoop Loop { get; private set; }
        public Renderer Renderer { get; private set; }
        public StudioState State { get; } = new StudioState();
        public VehicleCatalog Catalog { get; private set; }

        /// <summary>Model names of the vehicles in the open project (set by the main window; null = no project source).</summary>
        public Func<IEnumerable<string>> ProjectVehicleSource
        {
            get { return Catalog.ProjectSource; }
            set { Catalog.ProjectSource = value; RefreshProjectVehicles(); }
        }

        /// <summary>Adds / drops the project's vehicles in the list; pictures of project models are made again when they changed.</summary>
        public void RefreshProjectVehicles()
        {
            var before = Catalog.Entries.Where(e => e.Source == "project").Select(e => e.Name).ToList();
            if (!Catalog.RefreshProject()) return;
            var now = Catalog.Entries.Where(e => e.Source == "project").Select(e => e.Name);
            Thumbs?.Forget(before.Concat(now));
        }
        public BrowserPanel Browser { get; private set; }
        public ThumbnailService Thumbs { get; private set; }

        public static string ThumbnailDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodeWalker", "studio-thumbs"); }
        }
        public PaintPanel PaintPanel { get; private set; }
        public LiveryPanel LiveryPanel { get; private set; }
        public ModsPanel ModsPanel { get; private set; }
        public MetaPanel MetaPanel { get; private set; }
        public PartsPanel PartsPanel { get; private set; }
        public WheelsPanel WheelsPanel { get; private set; }

        /// <summary>The game's mod-shop wheels, flattened (StudioState.WheelIndex points into this list). Empty until the game cache is ready.</summary>
        public IReadOnlyList<WheelEntry> Wheels
        {
            get
            {
                var w = wheels;
                if ((w == null) && Gfc.IsInited) { w = WheelCatalog.FromCache(Gfc); wheels = w; }
                return w ?? (IReadOnlyList<WheelEntry>)new List<WheelEntry>();
            }
        }
        private volatile List<WheelEntry> wheels;

        /// <summary>Raised on the UI thread after the chosen mods were pushed into the renderer (Mods.HiddenStockParts is up to date).</summary>
        public event Action ModsApplied;
        private int modsApplyQueued;
        private int framesRendered;
        private Thread contentThread;

        /// <summary>How many frames the 3D view has drawn (0 until the first paint).</summary>
        public int FramesRendered { get { return framesRendered; } }

        /// <summary>
        /// Runs something on the UI thread. Panels use this instead of their own BeginInvoke: a panel that sits in a background tab has no
        /// window handle yet, but it must still keep its data current for when it is shown.
        /// </summary>
        public void PostUi(Action a)
        {
            try
            {
                if (IsDisposed) return;
                if (!IsHandleCreated) { a(); return; }
                BeginInvoke(a);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        /// <summary>The game's colour table; null until the game cache is ready.</summary>
        public PaintPalette Palette
        {
            get
            {
                var p = palette;
                if ((p == null) && Gfc.IsInited) { p = PaintPalette.FromCache(Gfc); palette = p; }
                return p;
            }
        }
        private volatile PaintPalette palette;
        private int syncedVersion = -1;
        public VehicleModApplier Mods { get; private set; }
        public DockPanel DockHost { get; private set; }

        public Form Form { get { return this; } }
        public Control RenderControl { get { return renderSurface; } }

        /// <summary>The vehicle being shown (or null). Replaced as a whole when a load finishes.</summary>
        public Vehicle CurrentVehicle { get { return currentVehicle; } }
        /// <summary>Raised on a loop thread after a vehicle load finished and was published to the renderer.</summary>
        public event Action<Vehicle> VehicleLoaded;
        /// <summary>Raised when a vehicle could not be loaded (name, reason).</summary>
        public event Action<string, string> VehicleLoadFailed;

        private volatile Vehicle currentVehicle;
        private int loadGeneration;
        private readonly RenderSurface renderSurface = new RenderSurface();
        private readonly StudioPanel viewPanel;
        private readonly Dictionary<string, StudioPanel> panels = new Dictionary<string, StudioPanel>();
        private readonly Dictionary<string, DockState> defaultStates = new Dictionary<string, DockState>();
        private readonly StatusStrip statusStrip = new StatusStrip();
        private readonly ToolStripStatusLabel statusLabel = new ToolStripStatusLabel("Studio");
        private readonly MenuStrip menu = new MenuStrip();
        private ToolStripMenuItem viewMenu;

        private Camera camera;
        private readonly Entity camEntity = new Entity();
        private readonly Stopwatch frameTimer = new Stopwatch();
        private volatile bool formOpen;
        private volatile bool worldReady;
        private bool rendererStarted;
        private bool mouseL, mouseM;
        private bool freeCamera;
        private Vector3 orbitFocus;
        private float orbitDistance = 6f;
        private float flySpeed = 3f;                                   //metres per second at the normal pace
        private readonly HashSet<Keys> flyKeys = new HashSet<Keys>();
        private readonly ToolStrip toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
        private ToolStripButton lodButton, freeCameraButton;
        private readonly Dictionary<StudioRenderMode, ToolStripButton> modeButtons = new Dictionary<StudioRenderMode, ToolStripButton>();
        private int mouseX, mouseY;

        public StudioForm(GameFileCache gfc, DataLoop loop)
        {
            Gfc = gfc;
            Loop = loop;
            Text = "Studio";
            ClientSize = new Size(1280, 800);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            DockHost = new DockPanel { Dock = DockStyle.Fill, DocumentStyle = DocumentStyle.DockingSdi, Theme = new VS2015LightTheme() };
            viewPanel = new StudioPanel("view", "3D view") { CloseButtonVisible = false, CloseButton = false };
            viewPanel.Controls.Add(renderSurface);
            renderSurface.Dock = DockStyle.Fill;
            RegisterPanel(viewPanel, DockState.Document);

            BuildChrome();

            Renderer = new Renderer(this, gfc);
            Renderer.controllightdir = true;
            Renderer.renderclouds = false;
            Renderer.rendermoon = false;
            Renderer.rendercollisionmeshes = false;
            Renderer.renderskeletons = false;
            Renderer.renderfragwindows = false;
            Renderer.SelectionFlagsTestAll = true;
            camera = Renderer.camera;

            Mods = new VehicleModApplier(gfc, Renderer, st => SetStatus(st));   //before the panels: they read it while they are built
            Catalog = new VehicleCatalog(gfc);
            Browser = new BrowserPanel(Catalog, Loop, n => SelectVehicle(n));
            RegisterPanel(Browser, DockState.DockLeft);
            Thumbs = new ThumbnailService(gfc, loop, ThumbnailDir, ThumbnailService.BuildKey(gfc.GetGTAFolder()));
            Browser.ThumbnailProvider = n => { var img = Thumbs.TryGet(n); if (img == null) Thumbs.Request(n); return img; };
            Thumbs.Ready += n => PostUi(Browser.InvalidateRows);
            Thumbs.MemoryOnly = n => Catalog.IsProject(n);
            Activated += (s, e) => RefreshProjectVehicles();    //the project may have changed while another window was in front
            DockHost.DockLeftPortion = 320;
            PaintPanel = new PaintPanel(this);
            RegisterPanel(PaintPanel, DockState.DockRight);
            LiveryPanel = new LiveryPanel(this);
            RegisterPanel(LiveryPanel, DockState.DockRight);
            ModsPanel = new ModsPanel(this);
            RegisterPanel(ModsPanel, DockState.DockRight);
            MetaPanel = new MetaPanel(this);
            RegisterPanel(MetaPanel, DockState.DockBottom);
            PartsPanel = new PartsPanel(this);
            RegisterPanel(PartsPanel, DockState.DockRight);
            WheelsPanel = new WheelsPanel(this);
            RegisterPanel(WheelsPanel, DockState.DockRight);
            DockHost.DockRightPortion = 320;
            State.Changed += OnStateChanged;

            renderSurface.MouseDown += RenderSurface_MouseDown;
            renderSurface.MouseUp += RenderSurface_MouseUp;
            renderSurface.MouseMove += RenderSurface_MouseMove;
            renderSurface.MouseWheel += (s, e) => { if (e.Delta == 0) return; if (freeCamera) FlyStep(Math.Sign(e.Delta) * flySpeed * 0.3f, 0, 0); else camera.MouseZoom(e.Delta); };
            renderSurface.MouseEnter += (s, e) => { if (!IsTypingInPanel()) renderSurface.Focus(); };
        }

        private void BuildChrome()
        {
            statusStrip.Items.Add(statusLabel);
            var file = new ToolStripMenuItem("File");
            var openYft = new ToolStripMenuItem("Open .yft...");
            openYft.Click += (s, e) =>
            {
                using (var dlg = new OpenFileDialog { Filter = "Vehicle fragment (*.yft)|*.yft", Title = "Open a vehicle .yft" })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK) OpenYft(dlg.FileName);
                }
            };
            var close = new ToolStripMenuItem("Close");
            close.Click += (s, e) => Close();
            file.DropDownItems.AddRange(new ToolStripItem[] { openYft, new ToolStripSeparator(), close });
            viewMenu = new ToolStripMenuItem("View");
            var reset = new ToolStripMenuItem("Reset layout");
            reset.Click += (s, e) => ResetLayout();
            viewMenu.DropDownItems.Add(reset);
            viewMenu.DropDownItems.Add(new ToolStripSeparator());
            menu.Items.AddRange(new ToolStripItem[] { file, viewMenu });
            MainMenuStrip = menu;

            BuildToolbar();
            Controls.Add(DockHost);
            Controls.Add(statusStrip);
            Controls.Add(toolbar);
            Controls.Add(menu);
            KeyPreview = true;
            KeyDown += (s, e) => { if (FlyKey(e.KeyCode) && TypingInPanel()) return; lock (flyKeys) flyKeys.Add(e.KeyCode); };
            KeyUp += (s, e) => { lock (flyKeys) flyKeys.Remove(e.KeyCode); };
            Deactivate += (s, e) => { lock (flyKeys) flyKeys.Clear(); };
        }

        private static bool FlyKey(Keys k) { return k == Keys.W || k == Keys.A || k == Keys.S || k == Keys.D || k == Keys.Q || k == Keys.E || k == Keys.ShiftKey; }
        private bool TypingInPanel() { return IsTypingInPanel(); }

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetFocus();

        /// <summary>The control that really has the keyboard (a text box inside a docked panel; Form.ActiveControl only names the dock pane).</summary>
        private Control FocusedControl()
        {
            Control c = null;
            try { var h = GetFocus(); if (h != IntPtr.Zero) c = Control.FromChildHandle(h); } catch { }
            if (c == null) { c = this; while (c is ContainerControl cc && cc.ActiveControl != null) c = cc.ActiveControl; }
            return c;
        }

        /// <summary>True while a text box or combo box has the keyboard, so W A S D Q E are typing and not camera keys.</summary>
        public bool IsTypingInPanel() { var c = FocusedControl(); return c is TextBoxBase || c is ComboBox || c is NumericUpDown; }

        private void BuildToolbar()
        {
            lodButton = new ToolStripButton("High detail") { CheckOnClick = true, Checked = State.HighDetail, ToolTipText = "Model detail: the _hi model or the normal one" };
            lodButton.Click += (s, e) => State.HighDetail = lodButton.Checked;
            toolbar.Items.Add(lodButton);
            toolbar.Items.Add(new ToolStripSeparator());
            foreach (StudioRenderMode m in Enum.GetValues(typeof(StudioRenderMode)))
            {
                var mode = m;
                var b = new ToolStripButton(m.ToString()) { CheckOnClick = false, Checked = (State.RenderMode == m) };
                b.Click += (s, e) => State.RenderMode = mode;
                modeButtons[m] = b;
                toolbar.Items.Add(b);
            }
            toolbar.Items.Add(new ToolStripSeparator());
            freeCameraButton = new ToolStripButton("Free camera") { CheckOnClick = true, ToolTipText = "Orbit around the car, or fly with W A S D Q E (Shift = faster)" };
            freeCameraButton.Click += (s, e) => FreeCamera = freeCameraButton.Checked;
            toolbar.Items.Add(freeCameraButton);
            State.Changed += (st, name) =>
            {
                if (name == "HighDetail" || name == "RenderMode")
                    PostUi(() =>
                    {
                        lodButton.Checked = State.HighDetail;
                        foreach (var kv in modeButtons) kv.Value.Checked = (kv.Key == State.RenderMode);
                    });
            };
        }

        //------------------------------------------------------------------ panels and layout

        /// <summary>Adds a panel to the View menu and to the default layout. Call before the window is shown.</summary>
        public void RegisterPanel(StudioPanel panel, DockState defaultState)
        {
            panels[panel.Key] = panel;
            defaultStates[panel.Key] = defaultState;
            if (viewMenu != null && panel.Key != "view")
            {
                var item = new ToolStripMenuItem(panel.Text) { CheckOnClick = false };
                item.Click += (s, e) => { if (panel.IsHidden || panel.DockState == DockState.Unknown) panel.Show(DockHost, defaultState); else panel.Hide(); };
                viewMenu.DropDownItems.Add(item);
            }
        }

        public static string DefaultLayoutPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CodeWalker", "studio-layout.xml"); }
        }

        /// <summary>Where the window keeps its layout; null = the STUDIO_LAYOUT environment variable, else <see cref="DefaultLayoutPath"/>. Tests point it elsewhere so they never touch the user's file.</summary>
        public static string LayoutPath { get; set; }
        private static string LayoutFile
        {
            get
            {
                if (!string.IsNullOrEmpty(LayoutPath)) return LayoutPath;
                var env = Environment.GetEnvironmentVariable("STUDIO_LAYOUT");
                return string.IsNullOrEmpty(env) ? DefaultLayoutPath : env;
            }
        }

        public bool SaveLayout(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                DockHost.SaveAsXml(path);
                return true;
            }
            catch (Exception ex) { SetStatus("Could not save the layout: " + ex.Message); return false; }
        }

        /// <summary>Restores a saved layout. A missing, corrupt or stale file returns false and leaves the default layout.</summary>
        public bool LoadLayout(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                DockHost.LoadFromXml(path, key => { StudioPanel p; return panels.TryGetValue(key, out p) ? p : null; });
                if (viewPanel.DockState == DockState.Unknown || viewPanel.IsHidden) return false;
                //a panel the file doesn't know (saved by an older build, or before the panels were docked) gets its default place; panels the user closed stay closed
                foreach (var p in panels.Values) if (p.DockState == DockState.Unknown) p.Show(DockHost, defaultStates[p.Key]);
                return true;
            }
            catch (Exception ex)
            {
                SetStatus("Layout file ignored: " + ex.Message);
                return false;
            }
        }

        public void ResetLayout()
        {
            foreach (var p in panels.Values) p.Show(DockHost, defaultStates[p.Key]);
        }

        //------------------------------------------------------------------ life cycle

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!LoadLayout(LayoutFile)) ResetLayout();
            renderSurface.CreateControl();
            if (!Renderer.Init())
            {
                SetStatus("The graphics device could not be created.");
                return;
            }
            Renderer.Start();       //InitScene + render loop
            rendererStarted = true;
            Catalog.ErrorLog = s => SetStatus(s);
            Catalog.BuildAsync(Loop);
            if (Gfc.IsInited) Loop.Partition("studio-world").Post(InitWorld, "studio-world-init");
            else WorldWhenCacheReady();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!e.Cancel) SaveLayout(LayoutFile);
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            DropPendingSelect();
            lock (this) { if (worldInitHandler != null) { Gfc.Inited -= worldInitHandler; worldInitHandler = null; } }
            formOpen = false;
            Interlocked.Increment(ref loadGeneration);   //any load still running drops its result
            try { Thumbs?.Dispose(); } catch { }
            base.OnFormClosed(e);
        }

        /// <summary>True once the sky, clouds and time of day are set up (they need the game cache).</summary>
        public bool WorldReady { get { return worldReady; } }

        private Action worldInitHandler;

        //The sky reads the game's files, so it can only be set up once the cache is ready.
        private void WorldWhenCacheReady()
        {
            lock (this)
            {
                worldInitHandler = () =>
                {
                    lock (this) { Gfc.Inited -= worldInitHandler; }
                    if (formOpen) Loop.Partition("studio-world").Post(InitWorld, "studio-world-init");
                };
                Gfc.Inited += worldInitHandler;
            }
            if (Gfc.IsInited) worldInitHandler();     //it finished between the check and the subscription
        }

        private void InitWorld()
        {
            try
            {
                Renderer.timecycle.Init(Gfc, s => { });
                Renderer.timecycle.SetTime(Renderer.timeofday);
                Renderer.weather.Init(Gfc, s => { }, Renderer.timecycle);
                Renderer.clouds.Init(Gfc, s => { }, Renderer.weather);
                worldReady = true;
            }
            catch (Exception ex) { SetStatus("Sky setup failed: " + ex.Message); }
        }

        //------------------------------------------------------------------ DXForm

        public void InitScene(ID3D11Device device)
        {
            Renderer.DeviceCreated(device, renderSurface.ClientSize.Width, renderSurface.ClientSize.Height);

            camera.FollowEntity = camEntity;
            camEntity.Position = Vector3.Zero;
            camEntity.Orientation = MathCompat.LookAtLH(Vector3.Zero, MathCompat.Up, MathCompat.ForwardLH);
            camera.TargetDistance = 6.0f; camera.CurrentDistance = 6.0f;
            camera.TargetRotation.Y = 0.2f; camera.CurrentRotation.Y = 0.2f;
            camera.TargetRotation.X = 0.75f * (float)Math.PI; camera.CurrentRotation.X = 0.75f * (float)Math.PI;
            Renderer.shaders.deferred = false;

            formOpen = true;
            contentThread = new Thread(() =>
            {
                while (formOpen && !IsDisposed)    //renderable content (GPU resources for loaded drawables)
                {
                    bool pending = Renderer.ContentThreadProc();
                    if (!pending) Thread.Sleep(1);
                }
            }) { IsBackground = true, Name = "StudioRendererContent" };
            contentThread.Start();
            frameTimer.Start();
        }

        public void CleanupScene()
        {
            formOpen = false;     //frames that start from now on do nothing
            //the content thread may be in the middle of creating a GPU resource: the device must not go away under it
            var ct = contentThread;
            if (ct != null && ct != Thread.CurrentThread) ct.Join(5000);
            bool locked = Monitor.TryEnter(Renderer.RenderSyncRoot, 3000);   //let a frame that is mid-way finish before its device goes away
            try { Renderer.DeviceDestroyed(); }
            finally { if (locked) Monitor.Exit(Renderer.RenderSyncRoot); }
        }

        public void RenderScene(ID3D11DeviceContext context)
        {
            float elapsed = (float)frameTimer.Elapsed.TotalSeconds;
            frameTimer.Restart();

            if (!formOpen) return;
            Gfc.BeginFrame();
            if (!Monitor.TryEnter(Renderer.RenderSyncRoot, 50)) return;   //try again next frame
            try
            {
                SyncPaint();
                if (freeCamera) FlyFromKeys(elapsed);
                Renderer.Update(elapsed, mouseX, mouseY);
                Renderer.BeginRender(context);
                if (worldReady) Renderer.RenderSkyAndClouds();
                Renderer.SelectedDrawable = null;
                var v = currentVehicle;
                if (v != null) Renderer.RenderVehicle(v, null);
                Renderer.RenderQueued();
                Renderer.RenderFinalPass();
                Renderer.EndRender();
                Interlocked.Increment(ref framesRendered);
            }
            finally { Monitor.Exit(Renderer.RenderSyncRoot); }
        }

        /// <summary>Copies the paint choices of StudioState into the renderer when the state changed. Runs under the render lock.</summary>
        private void SyncPaint()
        {
            int v = State.Version;
            if (v == syncedVersion) return;
            var pal = Palette;
            if (pal == null) return;                 //try again once the cache is ready
            syncedVersion = v;
            Func<int?, PaintFinish, Color4> col = (id, finish) =>
            {
                var pc = id.HasValue ? pal.ById(id.Value) : null;
                if (pc == null) return default(Color4);        //alpha 0 = leave that part stock
                var c = PaintPalette.Apply(finish, pc.Rgb);
                return new Color4(c.R / 255f, c.G / 255f, c.B / 255f, 1f);
            };
            var paint = new VehiclePaint
            {
                Primary = col(State.PrimaryColorId, State.PrimaryFinish),
                Secondary = col(State.SecondaryColorId, PaintFinish.Classic),
                Pearl = col(State.PearlColorId, PaintFinish.Classic),
                Wheel = col(State.WheelColorId, PaintFinish.Classic),
                Interior = col(State.InteriorColorId, PaintFinish.Classic),
                Dash = col(State.DashColorId, PaintFinish.Classic),
            };
            paint.Enabled = paint.Primary.Alpha > 0 || paint.Interior.Alpha > 0 || paint.Dash.Alpha > 0 || paint.Secondary.Alpha > 0 || paint.Pearl.Alpha > 0 || paint.Wheel.Alpha > 0;
            Renderer.Paint = paint;
        }

        public void BuffersResized(int w, int h) { Renderer.BuffersResized(w, h); }
        public bool ConfirmQuit() { return true; }

        //------------------------------------------------------------------ vehicles

        /// <summary>
        /// Shows a game vehicle. The load runs on the data loop; if another vehicle is selected meanwhile, the older result is dropped.
        /// </summary>
        public void SelectVehicle(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim().ToLowerInvariant();
            if (!Gfc.IsInited) { SelectWhenCacheReady(name); return; }
            if (Gfc.VehiclesInitDict != null && !Gfc.VehiclesInitDict.ContainsKey(JenkHash.GenHash(name)) && !VehicleLoader.HasProjectModel(Gfc, name))
            {
                //a name that isn't a vehicle must not touch anything: changing State.VehicleName would wipe the variant of the car that is shown
                JenkIndex.Ensure(name);
                Fail(name, "unknown vehicle", loadGeneration);
                return;
            }
            State.VehicleName = name;
            int gen = Interlocked.Increment(ref loadGeneration);
            SetStatus("Loading " + name + "...");
            Loop.Partition("studio-load").Post(() => LoadVehicleJob(name, gen), "studio-load");
        }

        //The game cache is still loading: remember the choice (the latest one wins) and make it when the cache announces it is ready.
        private string pendingSelect;
        private Action pendingInitHandler;

        private void SelectWhenCacheReady(string name)
        {
            lock (this)
            {
                pendingSelect = name;
                if (pendingInitHandler == null)
                {
                    pendingInitHandler = () =>
                    {
                        string n;
                        lock (this) { n = pendingSelect; pendingSelect = null; Gfc.Inited -= pendingInitHandler; pendingInitHandler = null; }
                        if (n != null) PostUi(() => { if (!IsDisposed) SelectVehicle(n); });
                    };
                    Gfc.Inited += pendingInitHandler;
                }
            }
            SetStatus("Waiting for the game files, then " + name + " opens...");
            if (Gfc.IsInited) { var h = pendingInitHandler; if (h != null) h(); }   //it finished between the check and the subscription
        }

        private void DropPendingSelect()
        {
            lock (this)
            {
                pendingSelect = null;
                if (pendingInitHandler != null) { Gfc.Inited -= pendingInitHandler; pendingInitHandler = null; }
            }
        }

        private void LoadVehicleJob(string name, int gen)
        {
            try
            {
                var v = new Vehicle();
                bool hi = State.HighDetail;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Func<bool> giveUp = () => gen != loadGeneration || !formOpen || clock.Elapsed.TotalSeconds > 30;    //superseded, closed, or the model never loads
                VehicleLoader.Init(v, name, Gfc, hi, giveUp);          //a game vehicle, or a model that only the project has
                if (gen != loadGeneration) return;
                if (v.Yft == null)
                {
                    Fail(name, (v.InitData == null) ? "unknown vehicle" : (clock.Elapsed.TotalSeconds > 30 ? "the model did not load in time" : "no model file"), gen);
                    return;
                }
                VehicleMods mods = null;
                try { mods = Mods.Build(v); }       //the car on screen is not touched until this one is published
                catch (Exception ex) { SetStatus("Mods of " + name + ": " + ex.Message); }
                if (gen != loadGeneration) return;
                Publish(v, mods, gen);
            }
            catch (Exception ex) { Fail(name, ex.Message, gen); }
        }

        /// <summary>Shows a local .yft file: paint, parts and LOD work; livery and mods need meta, which a bare file doesn't have.</summary>
        public void OpenYft(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            State.VehicleName = name;
            int gen = Interlocked.Increment(ref loadGeneration);
            SetStatus("Loading " + Path.GetFileName(path) + "...");
            Loop.Partition("studio-load").Post(() =>
            {
                try
                {
                    var data = File.ReadAllBytes(path);
                    var entry = new RpfResourceFileEntry();
                    entry.Name = Path.GetFileName(path);
                    entry.NameLower = entry.Name.ToLowerInvariant();
                    entry.ShortNameHash = JenkHash.GenHash(name);
                    JenkIndex.Ensure(name);
                    var yft = new YftFile { RpfFileEntry = entry, Name = entry.Name, FilePath = path };
                    yft.Load(data);
                    if (yft.Fragment?.Drawable == null) { Fail(name, "the file has no drawable", gen); return; }
                    var v = new Vehicle { Name = name, NameHash = entry.ShortNameHash, ModelHash = entry.ShortNameHash, Yft = yft, DisplayName = entry.Name, DisplayMake = "(file)" };
                    v.UpdateEntity();
                    VehicleMods mods = null;
                    try { mods = Mods.Build(v); } catch { }
                    if (gen != loadGeneration) return;
                    Publish(v, mods, gen);
                }
                catch (Exception ex) { Fail(name, ex.Message, gen); }
            }, "studio-load");
        }

        private void Publish(Vehicle v, VehicleMods mods, int gen)
        {
            lock (Renderer.RenderSyncRoot)
            {
                if (gen != loadGeneration) return;
                Mods.Install(v, mods);          //renderer state, kit and vehicle change together
                currentVehicle = v;
                var dr = v.Yft?.Fragment?.Drawable;
                if (dr != null) MoveCameraToView(dr.BoundingCenter, dr.BoundingSphereRadius);
            }
            SetStatus(string.IsNullOrEmpty(v.DisplayName) ? v.Name : (v.DisplayMake + " " + v.DisplayName).Trim());
            QueueApplyMods();       //hides the fragment's own mod parts until an option is chosen
            var h = VehicleLoaded;
            if (h != null) h(v);
        }

        /// <summary>
        /// Pushes State.ModSelection / HideStockBody into the renderer. Runs on the UI thread (which owns the state), once per burst of changes;
        /// the renderer part is a few dictionary writes under its lock.
        /// </summary>
        private void QueueApplyMods()
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (Interlocked.Exchange(ref modsApplyQueued, 1) == 1) return;
            try { BeginInvoke(new Action(ApplyModsNow)); }
            catch { Interlocked.Exchange(ref modsApplyQueued, 0); }
        }

        private void OnStateChanged(StudioState st, string name)
        {
            switch (name)
            {
                case "ModSelection":
                case "HideStockBody":
                case "HiddenParts":
                case "IsolatedPart":
                case "WheelIndex":
                    QueueApplyMods();
                    break;
                case "HighDetail":
                    PostUi(ReloadForLod);
                    break;
                case "RenderMode":
                    ApplyRenderMode();
                    break;
            }
        }

        /// <summary>Switching the model detail reloads the current vehicle (the variant stays: it lives in StudioState).</summary>
        private void ReloadForLod()
        {
            var v = currentVehicle;
            if (v == null || (v.InitData == null && !VehicleLoader.IsProject(v)) || string.IsNullOrEmpty(State.VehicleName)) return;   //a bare .yft has only the one detail level
            SelectVehicle(State.VehicleName);
        }

        /// <summary>Solid = shaded by normals, Wireframe = outlines, Material = plain textures without lighting, Rendered = the full game shading.</summary>
        private void ApplyRenderMode()
        {
            var shaders = Renderer.shaders;
            switch (State.RenderMode)
            {
                case StudioRenderMode.Wireframe: shaders.wireframe = true; shaders.RenderMode = WorldRenderMode.Default; break;
                case StudioRenderMode.Solid: shaders.wireframe = false; shaders.RenderMode = WorldRenderMode.VertexNormals; break;
                case StudioRenderMode.Material: shaders.wireframe = false; shaders.RenderMode = WorldRenderMode.SingleTexture; shaders.RenderTextureSampler = ShaderParamNames.DiffuseSampler; break;
                default: shaders.wireframe = false; shaders.RenderMode = WorldRenderMode.Default; break;
            }
        }

        private void ApplyModsNow()
        {
            Interlocked.Exchange(ref modsApplyQueued, 0);
            var v = currentVehicle;
            var current = Mods.Current;
            if (v == null || IsDisposed) return;
            try
            {
                if (current != null)
                {
                    foreach (var slot in current.Slots)
                    {
                        int idx;
                        Mods.Select(slot.Type, State.ModSelection.TryGetValue((int)slot.Type, out idx) ? idx : -1);
                    }
                }
                if (Mods.IsStockBodyHidden(v) != State.HideStockBody) Mods.SetHideStock(State.HideStockBody, v);

                var all = Wheels;
                var wi = State.WheelIndex;
                if (wi.HasValue && wi.Value >= 0 && wi.Value < all.Count) Mods.SelectWheel(all[wi.Value].Type, all[wi.Value].Index);
                else Mods.SelectWheel(-1, -1);
                Mods.SetPartFilter(State.HiddenParts, State.IsolatedPart);

                Mods.Apply(v);
            }
            catch (Exception ex) { SetStatus("Mods: " + ex.Message); }
            var h = ModsApplied;
            if (h != null) h();
        }

        private void Fail(string name, string why, int gen)
        {
            if (gen != loadGeneration) return;
            SetStatus("Could not load " + name + ": " + why);
            //the car that is still on screen stays the selected one (panels follow the state)
            PostUi(() =>
            {
                var shown = currentVehicle;
                if (gen == loadGeneration && shown != null && !IsDisposed && State.VehicleName != shown.Name) State.VehicleName = shown.Name;
            });
            var h = VehicleLoadFailed;
            if (h != null) h(name, why);
        }

        private void MoveCameraToView(Vector3 pos, float rad)
        {
            rad = Math.Max(0.01f, rad);
            flySpeed = Math.Max(1f, rad * 1.5f);
            if (freeCamera) FreeCamera = false;
            camEntity.Position = pos;
            camera.TargetDistance = rad * 1.6f;
            camera.CurrentDistance = rad * 1.6f;
            camera.UpdateProj = true;
        }

        //------------------------------------------------------------------ camera

        /// <summary>The point the camera looks around (orbit) or the camera itself (free camera).</summary>
        public Vector3 CameraPosition { get { return camEntity.Position; } }

        /// <summary>
        /// False: the camera orbits the car (mouse drag, wheel zoom). True: it flies (mouse look, W A S D Q E, wheel = forward/back).
        /// Going back to orbit returns to the view before flying.
        /// </summary>
        public bool FreeCamera
        {
            get { return freeCamera; }
            set
            {
                if (value == freeCamera) return;
                freeCamera = value;
                if (value)
                {
                    orbitFocus = camEntity.Position;
                    orbitDistance = camera.TargetDistance;
                    var eye = camera.Position;
                    if (MathCompat.NearEqual(eye, Vector3.Zero)) eye = orbitFocus - camera.ViewDirection * orbitDistance;
                    camEntity.Position = eye;
                    camera.TargetDistance = 0.01f; camera.CurrentDistance = 0.01f;
                }
                else
                {
                    camEntity.Position = orbitFocus;
                    camera.TargetDistance = orbitDistance; camera.CurrentDistance = orbitDistance;
                }
                camera.UpdateProj = true;
                if (freeCameraButton != null) PostUi(() => freeCameraButton.Checked = freeCamera);
            }
        }

        /// <summary>Moves the free camera by this many metres along its own forward / right / up axes.</summary>
        public void FlyStep(float forward, float right, float up)
        {
            var m = camera.ViewInvMatrix;
            var f = new Vector3(m.M31, m.M32, m.M33);
            var r = new Vector3(m.M11, m.M12, m.M13);
            var u = new Vector3(m.M21, m.M22, m.M23);
            if (f.LengthSquared() < 0.5f) { f = camera.ViewDirection; r = Vector3.UnitX; u = Vector3.UnitZ; }   //view not computed yet
            camEntity.Position += f * forward + r * right + u * up;
        }

        private void FlyFromKeys(float elapsed)
        {
            float f = 0, r = 0, u = 0; bool fast;
            lock (flyKeys)
            {
                if (flyKeys.Count == 0) return;
                if (flyKeys.Contains(Keys.W)) f += 1; if (flyKeys.Contains(Keys.S)) f -= 1;
                if (flyKeys.Contains(Keys.D)) r += 1; if (flyKeys.Contains(Keys.A)) r -= 1;
                if (flyKeys.Contains(Keys.E)) u += 1; if (flyKeys.Contains(Keys.Q)) u -= 1;
                fast = flyKeys.Contains(Keys.ShiftKey);
            }
            float d = flySpeed * elapsed * (fast ? 4f : 1f);
            FlyStep(f * d, r * d, u * d);
        }

        //------------------------------------------------------------------ mouse

        private void RenderSurface_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) mouseL = true;
            if (e.Button == MouseButtons.Middle) mouseM = true;
            mouseX = e.X; mouseY = e.Y;
            renderSurface.Focus();
        }

        private void RenderSurface_MouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) mouseL = false;
            if (e.Button == MouseButtons.Middle) mouseM = false;
        }

        private void RenderSurface_MouseMove(object sender, MouseEventArgs e)
        {
            int dx = e.X - mouseX, dy = e.Y - mouseY;
            if (mouseM && (ModifierKeys & Keys.Shift) != 0) camera.Pan(dx, dy);     //Blender-style: MMB orbits, Shift+MMB pans
            else if (mouseM || mouseL) camera.MouseRotate(dx, dy);
            mouseX = e.X; mouseY = e.Y;
        }

        //------------------------------------------------------------------ status

        public string StatusText { get { return statusLabel.Text; } }

        public void SetStatus(string text)
        {
            try
            {
                if (IsDisposed) return;
                if (InvokeRequired) BeginInvoke(new Action(() => { if (!IsDisposed) statusLabel.Text = text; }));
                else statusLabel.Text = text;
            }
            catch { }
        }
    }
}
