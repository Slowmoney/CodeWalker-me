using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Color = System.Drawing.Color;

namespace CodeWalker.ParticleViewer
{
    /// <summary>
    /// The "Problems" page of the particle viewer: the findings of PtfxDiagnostics for the open ypt (or for a whole folder / an xml),
    /// one row each with where it is, what it does in the game, and a fix button where there is a fix.
    /// </summary>
    public class PtfxProblemsPanel : UserControl
    {
        /// <summary>The user opened a row: select its rule / field in the effect tree.</summary>
        public event Action<PtfxProblem> OpenProblem;
        /// <summary>A fix changed the ypt.</summary>
        public event Action Fixed;
        /// <summary>The short summary for the tab title changed ("2 invisible, 1 warn").</summary>
        public event Action<string> SummaryChanged;
        /// <summary>Name of the effect that is open in the viewer (for "selected effect only").</summary>
        public Func<string> CurrentEffectName;

        private static readonly Color Dark = Color.FromArgb(37, 37, 41);
        private static readonly Color Darker = Color.FromArgb(28, 28, 32);
        private static readonly Color Line = Color.FromArgb(60, 60, 66);

        private YptFile ypt;
        private string dictName;
        private List<PtfxProblem> all = new List<PtfxProblem>();
        private string mode = "";           //what the list shows when it isn't the open ypt: "folder xxx", "xml xxx"

        private readonly ToolStrip bar;
        private readonly ToolStripButton btnCheck, btnSelOnly, btnFix, btnFixAll, btnFolder, btnXml, btnClips;
        private readonly ToolStripButton[] levelBtn = new ToolStripButton[4];
        private readonly ToolStripLabel summary;
        private readonly ListView list;
        private readonly Label detail;
        private readonly Label status;
        private readonly Timer delay = new Timer { Interval = 450 };

        //the frame grids come from the game files: read once per run of the program
        private static PtfxClipRegions clipsCache;
        private static bool clipsLoading;
        private static string clipsError;
        private static readonly object clipsSync = new object();

        private static readonly Color[] LevelColour =
        {
            Color.FromArgb(236, 90, 90), Color.FromArgb(240, 160, 70), Color.FromArgb(228, 205, 80), Color.FromArgb(130, 175, 225),
        };

        public PtfxProblemsPanel()
        {
            BackColor = Dark; ForeColor = Color.Gainsboro;
            Dock = DockStyle.Fill;

            bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, BackColor = Color.FromArgb(48, 48, 54), ForeColor = Color.Gainsboro, Dock = DockStyle.Top, Renderer = new ToolStripProfessionalRenderer(new DarkColors()) };
            btnCheck = Btn("Check", "Run the checks again on the open ypt", (s, e) => { mode = ""; RunCheck(); });
            btnSelOnly = new ToolStripButton("Selected effect only") { CheckOnClick = true, ToolTipText = "Only the problems of the effect that is open", ForeColor = Color.Gainsboro, DisplayStyle = ToolStripItemDisplayStyle.Text };
            btnSelOnly.CheckedChanged += (s, e) => Fill();
            bar.Items.AddRange(new ToolStripItem[] { btnCheck, btnSelOnly, new ToolStripSeparator() });
            string[] names = { "Crash", "Invisible", "Warn", "Info" };
            string[] tips = { "The game crashes", "The effect starts but nothing is visible", "Works differently than meant", "Unusual value" };
            for (int i = 0; i < 4; i++)
            {
                var b = new ToolStripButton(names[i]) { CheckOnClick = true, Checked = true, ToolTipText = tips[i], ForeColor = LevelColour[i], DisplayStyle = ToolStripItemDisplayStyle.Text };
                b.CheckedChanged += (s, e) => Fill();
                levelBtn[i] = b;
                bar.Items.Add(b);
            }
            btnFix = Btn("Fix", "Apply the fix of the selected problem", (s, e) => FixSelected());
            btnFixAll = Btn("Fix all", "Apply every available fix", (s, e) => FixAll());
            btnFolder = Btn("Check folder…", "Check every .ypt of a folder (and its subfolders), also for effect names used twice", (s, e) => CheckFolder());
            btnXml = Btn("Check .ypt.xml…", "Check an xml of a ypt (also: RandomIndex values that don't fit a byte)", (s, e) => CheckXml());
            btnClips = Btn("Clip regions…", "Load ptxclipregions.dat from a file (it is read from common.rpf by default)", (s, e) => PickClips());
            bar.Items.AddRange(new ToolStripItem[] { new ToolStripSeparator(), btnFix, btnFixAll, new ToolStripSeparator(), btnFolder, btnXml, btnClips });
            summary = new ToolStripLabel("") { Alignment = ToolStripItemAlignment.Right, ForeColor = Color.Silver };
            bar.Items.Add(summary);

            list = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, GridLines = false,
                BackColor = Darker, ForeColor = Color.Gainsboro, BorderStyle = BorderStyle.None, OwnerDraw = true,
            };
            list.Columns.Add("Level", 74);
            list.Columns.Add("#", 28);
            list.Columns.Add("Ypt", 100);
            list.Columns.Add("Effect", 150);
            list.Columns.Add("Event", 56);
            list.Columns.Add("Rule", 150);
            list.Columns.Add("Field", 150);
            list.Columns.Add("Problem", 560);
            list.Columns.Add("Vanilla", 300);
            list.DrawColumnHeader += DrawHeader;
            list.DrawItem += (s, e) => { };
            list.DrawSubItem += DrawCell;
            list.SelectedIndexChanged += (s, e) => OnSelected();
            list.DoubleClick += (s, e) => OpenSelected();
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) OpenSelected(); };

            detail = new Label { Dock = DockStyle.Bottom, Height = 56, BackColor = Color.FromArgb(32, 32, 36), ForeColor = Color.Gainsboro, Padding = new Padding(6, 4, 6, 2), AutoEllipsis = true };
            status = new Label { Dock = DockStyle.Bottom, Height = 18, BackColor = Color.FromArgb(48, 48, 54), ForeColor = Color.Silver, Padding = new Padding(6, 1, 0, 0), AutoEllipsis = true };

            Controls.Add(list);
            Controls.Add(detail);
            Controls.Add(status);
            Controls.Add(bar);

            delay.Tick += (s, e) => { delay.Stop(); RunCheck(); };
            Disposed += (s, e) => delay.Dispose();
            UpdateButtons();
        }

        private ToolStripButton Btn(string text, string tip, EventHandler click)
        {
            var b = new ToolStripButton(text) { ToolTipText = tip, ForeColor = Color.Gainsboro, DisplayStyle = ToolStripItemDisplayStyle.Text };
            b.Click += click;
            return b;
        }

        // ---------------------------------------------------------------- running the checks

        public void SetFile(YptFile y, string name)
        {
            ypt = y;
            dictName = string.IsNullOrEmpty(name) ? "" : name;
            if (dictName.EndsWith(".ypt", StringComparison.OrdinalIgnoreCase)) dictName = dictName.Substring(0, dictName.Length - 4);
            mode = "";
            EnsureClips();
            RunCheck();
        }

        /// <summary>The effect that is open changed: matters for "selected effect only".</summary>
        public void EffectChanged()
        {
            if (btnSelOnly.Checked) Fill();
        }

        /// <summary>Runs the checks a moment from now (several edits in a row are checked once).</summary>
        public void Schedule()
        {
            if (mode.Length > 0) return;
            delay.Stop(); delay.Start();
        }

        public void RunCheck()
        {
            delay.Stop();
            if (ypt == null) { all = new List<PtfxProblem>(); Fill(); return; }
            try
            {
                all = PtfxDiagnostics.Check(ypt, dictName, clipsCache);
                if (clipsCache == null)
                {
                    all.Add(new PtfxProblem
                    {
                        Level = PtfxLevel.Info, Check = 9, Dictionary = dictName,
                        Text = clipsLoading ? "ptxclipregions.dat is being read from the game files, check 9 (frame animation) runs when it is there."
                            : "ptxclipregions.dat isn't loaded, check 9 (frame animation) was skipped. " + (clipsError ?? "") + " Use \"Clip regions…\" to load it from a file.",
                    });
                }
            }
            catch (Exception ex)
            {
                all = new List<PtfxProblem> { new PtfxProblem { Level = PtfxLevel.Warn, Check = 0, Dictionary = dictName, Text = "The check failed: " + ex.Message } };
            }
            Fill();
        }

        private void EnsureClips()
        {
            lock (clipsSync)
            {
                if ((clipsCache != null) || clipsLoading || (clipsError != null)) return;
                clipsLoading = true;
            }
            Task.Run(() =>
            {
                string err;
                var c = PtfxClipRegions.LoadFromGame(out err);
                lock (clipsSync) { clipsCache = c; clipsError = (c == null) ? (err ?? "Not found.") : null; clipsLoading = false; }
                try { BeginInvoke(new Action(() => { if (mode.Length == 0) RunCheck(); else Fill(); })); }
                catch { }
            });
        }

        private void PickClips()
        {
            using (var dlg = new OpenFileDialog { Filter = "ptxclipregions.dat|*.dat|All files|*.*", Title = "ptxclipregions.dat" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var c = PtfxClipRegions.LoadFile(dlg.FileName);
                    lock (clipsSync) { clipsCache = c; clipsError = null; clipsLoading = false; }
                    if (mode.Length == 0) RunCheck(); else Fill();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not read the file: " + ex.Message, "Particle Viewer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void CheckFolder()
        {
            string folder;
            using (var dlg = new FolderBrowserDialog { Description = "A folder with .ypt files (subfolders are included)" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                folder = dlg.SelectedPath;
            }
            status.Text = "Reading " + folder + " ...";
            btnFolder.Enabled = false;
            var clips = clipsCache;
            Task.Run(() =>
            {
                var loaded = new List<KeyValuePair<string, YptFile>>();
                var errors = new List<string>();
                foreach (var f in Directory.GetFiles(folder, "*.ypt", SearchOption.AllDirectories))
                {
                    try
                    {
                        var y = new YptFile();
                        y.Load(File.ReadAllBytes(f));
                        loaded.Add(new KeyValuePair<string, YptFile>(Path.GetFileNameWithoutExtension(f), y));
                    }
                    catch (Exception ex) { errors.Add(Path.GetFileName(f) + ": " + ex.Message); }
                }
                var res = PtfxDiagnostics.CheckFolder(loaded, clips);
                foreach (var er in errors) res.Add(new PtfxProblem { Level = PtfxLevel.Warn, Check = 0, Text = "Could not read " + er });
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        btnFolder.Enabled = true;
                        mode = "folder " + folder + " (" + loaded.Count + " ypt)";
                        all = res;
                        Fill();
                    }));
                }
                catch { }
            });
        }

        private void CheckXml()
        {
            using (var dlg = new OpenFileDialog { Filter = "ypt xml|*.xml|All files|*.*", Title = "A .ypt.xml" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var xml = File.ReadAllText(dlg.FileName);
                    var name = Path.GetFileName(dlg.FileName);
                    if (name.EndsWith(".ypt.xml", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 8);
                    var res = PtfxDiagnostics.CheckXmlText(xml, name);
                    var y = XmlYpt.GetYpt(xml, Path.GetDirectoryName(dlg.FileName));
                    if (y != null) res.AddRange(PtfxDiagnostics.Check(y, name, clipsCache));
                    mode = "xml " + dlg.FileName;
                    all = res.OrderBy(p => (int)p.Level).ThenBy(p => p.Check).ToList();
                    Fill();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not read the xml: " + ex.Message, "Particle Viewer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        // ---------------------------------------------------------------- the list

        private bool Shown(PtfxProblem p)
        {
            if (!levelBtn[(int)p.Level].Checked) return false;
            if (btnSelOnly.Checked && (mode.Length == 0))
            {
                var cur = CurrentEffectName?.Invoke();
                if (!string.IsNullOrEmpty(cur) && (p.Effects.Count > 0) && !p.Effects.Contains(cur)) return false;
                if (!string.IsNullOrEmpty(cur) && (p.Effects.Count == 0) && (p.Check != 11)) return false;
            }
            return true;
        }

        private void Fill()
        {
            var sel = (list.SelectedItems.Count > 0) ? list.SelectedItems[0].Tag as PtfxProblem : null;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var p in all)
            {
                if (!Shown(p)) continue;
                var it = new ListViewItem(p.LevelName) { Tag = p, ForeColor = LevelColour[(int)p.Level] };
                it.SubItems.Add(p.Check > 0 ? p.Check.ToString() : "");
                it.SubItems.Add(p.Dictionary ?? "");
                it.SubItems.Add(p.Effect ?? "");
                it.SubItems.Add(p.Event ?? "");
                it.SubItems.Add(p.Rule ?? "");
                it.SubItems.Add(p.Field ?? "");
                it.SubItems.Add(p.Text ?? "");
                it.SubItems.Add(p.Vanilla ?? "");
                list.Items.Add(it);
                if (p == sel) it.Selected = true;
            }
            list.EndUpdate();

            var counts = new int[4];
            foreach (var p in all) counts[(int)p.Level]++;
            string[] nm = { "crash", "invisible", "warn", "info" };
            var parts = new List<string>();
            for (int i = 0; i < 4; i++) if (counts[i] > 0) parts.Add(counts[i] + " " + nm[i]);
            var sum = (parts.Count == 0) ? "no problems" : string.Join(", ", parts);
            summary.Text = sum;
            SummaryChanged?.Invoke(BuildTabSummary(counts));
            status.Text = (mode.Length > 0) ? ("Showing: " + mode + "     [Check] goes back to the open ypt")
                : ("Ypt: " + (string.IsNullOrEmpty(dictName) ? "-" : dictName) + "  (REQUEST_NAMED_PTFX_ASSET name)     Clip regions: "
                    + (clipsCache != null ? clipsCache.Source + " (" + clipsCache.Grids.Count + " textures)" : (clipsLoading ? "loading..." : "not loaded")));
            OnSelected();
        }

        private static string BuildTabSummary(int[] c)
        {
            if (c[0] > 0) return c[0] + " crash" + ((c[1] > 0) ? ", " + c[1] + " invisible" : "");
            if (c[1] > 0) return c[1] + " invisible";
            if (c[2] > 0) return c[2] + " warn";
            return "ok";
        }

        private PtfxProblem Selected { get { return (list.SelectedItems.Count > 0) ? list.SelectedItems[0].Tag as PtfxProblem : null; } }

        private void OnSelected()
        {
            var p = Selected;
            if (p == null) { detail.Text = ""; UpdateButtons(); return; }
            var t = p.Text;
            if (!string.IsNullOrEmpty(p.Vanilla)) t += "\n" + p.Vanilla;
            if (!string.IsNullOrEmpty(p.FixText)) t += "\nFix: " + p.FixText;
            detail.Text = t;
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            var p = Selected;
            btnFix.Enabled = (p != null) && p.CanFix;
            btnFix.Text = ((p != null) && p.CanFix) ? "Fix: " + p.FixText : "Fix";
            btnFixAll.Enabled = all.Any(x => x.CanFix) && (mode.Length == 0);
            btnFix.Enabled = btnFix.Enabled && (mode.Length == 0);
        }

        private void OpenSelected()
        {
            var p = Selected;
            if ((p == null) || (p.Target == null)) return;
            if ((mode.Length > 0) && !string.Equals(p.Dictionary, dictName, StringComparison.OrdinalIgnoreCase))
            {
                status.Text = "That problem is in " + p.Dictionary + ": open that ypt to see it in the tree.";
                return;
            }
            OpenProblem?.Invoke(p);
        }

        private void FixSelected()
        {
            var p = Selected;
            if ((p == null) || !p.CanFix) return;
            try { status.Text = p.Fix(); }
            catch (Exception ex) { status.Text = "The fix failed: " + ex.Message; return; }
            Fixed?.Invoke();
            RunCheck();
        }

        private void FixAll()
        {
            int n = 0;
            foreach (var p in all.Where(x => x.CanFix).ToList())
            {
                try { p.Fix(); n++; } catch { }
            }
            Fixed?.Invoke();
            RunCheck();
            status.Text = "Applied " + n + " fix(es).";
        }

        // ---------------------------------------------------------------- drawing

        private void DrawHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            using (var br = new SolidBrush(Color.FromArgb(48, 48, 54))) e.Graphics.FillRectangle(br, e.Bounds);
            using (var pen = new Pen(Line)) e.Graphics.DrawLine(pen, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, list.Font, Rectangle.Inflate(e.Bounds, -4, 0), Color.Silver, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private void DrawCell(object sender, DrawListViewSubItemEventArgs e)
        {
            bool sel = e.Item.Selected;
            using (var br = new SolidBrush(sel ? Color.FromArgb(60, 90, 140) : Darker)) e.Graphics.FillRectangle(br, e.Bounds);
            var p = e.Item.Tag as PtfxProblem;
            Color col = (e.ColumnIndex == 0) && (p != null) ? LevelColour[(int)p.Level] : (e.ColumnIndex == 8 ? Color.Gray : Color.Gainsboro);
            if (sel) col = Color.White;
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, list.Font, Rectangle.Inflate(e.Bounds, -4, 0), col, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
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
    }
}
