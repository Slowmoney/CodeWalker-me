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
            nestedButton.CheckedChanged += (s, e) => { Renderer.AnimateNested = nestedButton.Checked; canvas.Invalidate(); };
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
            frameBar.ValueChanged += (s, e) => { Frame = frameBar.Value; UpdateFrameLabel(); canvas.Invalidate(); };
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
            var tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(charsPage);
            tabs.TabPages.Add(infoPage);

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
                if (frameBar.Maximum <= 0) return;
                frameBar.Value = (frameBar.Value >= frameBar.Maximum) ? 0 : frameBar.Value + 1;
            };
            Load += (s, e) => { try { split.SplitterDistance = Math.Min(430, Math.Max(100, ClientSize.Width / 3)); } catch { } };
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
            sb.AppendLine("Scripts:     " + File.ScriptCount + " action block(s) - not executed by this viewer");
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
                var row = new[] { id.ToString(), ch.Type.ToString(), ch.Name ?? "", IsScriptPackage(ch) ? "ActionScript class (nothing to draw)" : (ch.Details ?? "") };
                if (namedOnlyCheck.Checked && string.IsNullOrEmpty(ch.Name)) continue;
                if (filter.Length > 0)
                {
                    var hit = false;
                    foreach (var c in row) if (c.ToLowerInvariant().Contains(filter)) { hit = true; break; }
                    if (!hit) continue;
                }
                var it = new ListViewItem(row);
                it.Tag = ch;
                if (ch.Type == GfxCharType.Font || ch.Type == GfxCharType.Sound || IsScriptPackage(ch)) it.ForeColor = SystemColors.GrayText;
                list.Items.Add(it);
            }
            list.EndUpdate();
        }

        private void List_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (list.SelectedItems.Count == 0) return;
            Target = list.SelectedItems[0].Tag as GfxCharacter;
            int frames = 1;
            var sp = Target as GfxSprite;
            if (Target == null) frames = File.Root.FrameCount;
            else if (sp != null) frames = sp.Timeline.FrameCount;
            frameBar.Maximum = Math.Max(0, frames - 1);
            frameBar.Value = Math.Min(frameBar.Value, frameBar.Maximum);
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
            if (Target == null)
            {
                var st = File.Stage;
                var fill = File.HasBackground ? Color.FromArgb(File.Background.R, File.Background.G, File.Background.B) : Color.White;
                using (var br = new SolidBrush(fill)) g.FillRectangle(br, st.XMin, st.YMin, st.Width, st.Height);
                var state = g.Save();
                g.SetClip(new RectangleF(st.XMin, st.YMin, st.Width, st.Height));
                Renderer.DrawStage(g, Frame);
                g.Restore(state);
                using (var pen = new Pen(Color.FromArgb(120, 128, 128, 128), 1f / Renderer.PixelScale))
                    g.DrawRectangle(pen, st.XMin, st.YMin, st.Width, st.Height);
            }
            else
            {
                Renderer.DrawCharacter(g, Target.Id, Frame);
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
