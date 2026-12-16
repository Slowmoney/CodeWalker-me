using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CodeWalker.Studio
{
    public enum PaintTarget { Primary, Secondary, Pearl, Wheel, Interior, Dash }

    /// <summary>
    /// Paint: pick a target (body, secondary, pearl, wheels, interior, dashboard) and click a colour of the game's palette.
    /// Exact colour and id come from carcols; the finish is only an approximation in the preview and says so. Writes StudioState only.
    /// </summary>
    public class PaintPanel : StudioPanel
    {
        private readonly StudioForm form;
        private readonly StudioState state;
        private readonly Panel content = new Panel { Dock = DockStyle.Fill };
        private readonly FlowLayoutPanel grid = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true };
        private readonly Dictionary<PaintTarget, RadioButton> rows = new Dictionary<PaintTarget, RadioButton>();
        private readonly Dictionary<PaintTarget, Label> swatches = new Dictionary<PaintTarget, Label>();
        private readonly ComboBox finishBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        private readonly Label finishLabel = new Label { Text = "Отделка основного цвета (приближённо):", AutoSize = true };
        private readonly Label notShown = new Label { AutoSize = false, Dock = DockStyle.Bottom, Height = 48, ForeColor = SystemColors.GrayText, Text = "Основной красит кузов, дополнительный — вторую краску (полосы, рамы, отделку), перламутр даёт блик по краю, колёса красят диски модовых колёс (диски стоковых колёс — часть кузова), салон и панель — свои детали." };
        private readonly System.Windows.Forms.Timer waitForPalette = new System.Windows.Forms.Timer { Interval = 400 };
        private readonly ToolTip tip = new ToolTip();
        private PaintTarget current = PaintTarget.Primary;
        private bool building;

        private static readonly Dictionary<PaintTarget, string> Names = new Dictionary<PaintTarget, string>
        {
            { PaintTarget.Primary, "Основной" }, { PaintTarget.Secondary, "Дополнительный" }, { PaintTarget.Pearl, "Перламутр" },
            { PaintTarget.Wheel, "Колёса" }, { PaintTarget.Interior, "Салон" }, { PaintTarget.Dash, "Приборная панель" },
        };

        public PaintPanel(StudioForm form) : base("paint", "Paint")
        {
            this.form = form;
            state = form.State;

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(4) };
            foreach (PaintTarget t in Enum.GetValues(typeof(PaintTarget)))
            {
                var row = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
                var rb = new RadioButton { Text = Names[t], AutoSize = false, Width = 220, Height = 22, Checked = (t == current) };
                var sw = new Label { Width = 38, Height = 18, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.Transparent, Margin = new Padding(0, 2, 0, 0) };
                var target = t;
                rb.CheckedChanged += (s, e) => { if (rb.Checked) current = target; };
                var clear = new LinkLabel { Text = "сброс", AutoSize = true, Margin = new Padding(6, 4, 0, 0) };
                clear.Click += (s, e) => SetColor(target, null);
                row.Controls.AddRange(new Control[] { rb, sw, clear });
                top.Controls.Add(row);
                rows[t] = rb; swatches[t] = sw;
            }
            var finishRow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
            foreach (var n in Enum.GetNames(typeof(PaintFinish))) finishBox.Items.Add(n);
            finishBox.SelectedIndex = 0;
            finishBox.SelectedIndexChanged += (s, e) => { if (!building) state.PrimaryFinish = (PaintFinish)finishBox.SelectedIndex; };
            finishRow.Controls.Add(finishLabel);
            finishRow.Controls.Add(finishBox);
            top.Controls.Add(finishRow);

            content.Controls.Add(grid);
            content.Controls.Add(notShown);
            content.Controls.Add(top);
            top.BringToFront();
            Controls.Add(content);
            content.Enabled = false;      //until the palette exists

            state.Changed += OnStateChanged;
            waitForPalette.Tick += (s, e) => { if (form.Palette != null && form.Palette.Colors.Count > 0) { waitForPalette.Stop(); BuildGrid(); } };
            waitForPalette.Start();
            RefreshSwatches();
        }

        public string FinishLabel { get { return finishLabel.Text; } }
        public bool ContentEnabled { get { return content.Enabled; } }

        public void SelectColor(PaintTarget target, int id) { SetColor(target, id); }

        public void SetFinish(PaintFinish finish) { state.PrimaryFinish = finish; }

        private void SetColor(PaintTarget t, int? id)
        {
            switch (t)
            {
                case PaintTarget.Primary: state.PrimaryColorId = id; break;
                case PaintTarget.Secondary: state.SecondaryColorId = id; break;
                case PaintTarget.Pearl: state.PearlColorId = id; break;
                case PaintTarget.Wheel: state.WheelColorId = id; break;
                case PaintTarget.Interior: state.InteriorColorId = id; break;
                case PaintTarget.Dash: state.DashColorId = id; break;
            }
        }

        private int? ColorOf(PaintTarget t)
        {
            switch (t)
            {
                case PaintTarget.Primary: return state.PrimaryColorId;
                case PaintTarget.Secondary: return state.SecondaryColorId;
                case PaintTarget.Pearl: return state.PearlColorId;
                case PaintTarget.Wheel: return state.WheelColorId;
                case PaintTarget.Interior: return state.InteriorColorId;
                default: return state.DashColorId;
            }
        }

        private void BuildGrid()
        {
            var pal = form.Palette;
            grid.SuspendLayout();
            grid.Controls.Clear();
            foreach (var c in pal.Colors)
            {
                var color = c;
                var b = new Button { Width = 22, Height = 22, Margin = new Padding(1), BackColor = c.Rgb, FlatStyle = FlatStyle.Flat };
                b.FlatAppearance.BorderSize = 1;
                b.Click += (s, e) => SetColor(current, color.Id);
                tip.SetToolTip(b, color.Name + "  (id " + color.Id + ")");
                grid.Controls.Add(b);
            }
            grid.ResumeLayout();
            content.Enabled = true;
            RefreshSwatches();
        }

        private void OnStateChanged(StudioState s, string name)
        {
            form.PostUi(RefreshSwatches);
        }

        private void RefreshSwatches()
        {
            if (IsDisposed) return;
            var pal = form.Palette;
            building = true;
            try
            {
                foreach (PaintTarget t in Enum.GetValues(typeof(PaintTarget)))
                {
                    var id = ColorOf(t);
                    var pc = (id != null && pal != null) ? pal.ById(id.Value) : null;
                    swatches[t].BackColor = pc != null ? pc.Rgb : SystemColors.Control;
                    rows[t].Text = Names[t] + (pc != null ? "  —  " + pc.Name + " (" + pc.Id + ")" : (id != null ? "  —  id " + id : ""));
                }
                finishBox.SelectedIndex = (int)state.PrimaryFinish;
            }
            finally { building = false; }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            waitForPalette.Stop();
            state.Changed -= OnStateChanged;
            base.OnFormClosed(e);
        }
    }
}
