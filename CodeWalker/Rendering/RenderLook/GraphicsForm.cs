using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace CodeWalker.Rendering
{
    /// <summary>
    /// «Графика»: the game look's settings, like the game's own graphics menu, and in the Ray mode the path tracer's. Edits go
    /// straight into the shared RenderLookSettings (so the view changes at once); changes made elsewhere (the MCP tool) show up
    /// here too.
    /// </summary>
    public class GraphicsForm : Form
    {
        private readonly RenderLookSettings look;
        private readonly Panel gamePanel = new Panel();
        private readonly Panel rayPanel = new Panel();
        private readonly ComboBox postFxCombo = new ComboBox();
        private readonly ComboBox aoCombo = new ComboBox();
        private readonly TrackBar brightnessBar = new TrackBar();
        private readonly TrackBar shadowBar = new TrackBar();
        private readonly Label brightnessValue = new Label();
        private readonly Label shadowValue = new Label();
        private readonly Label modeNote = new Label();

        private readonly NumericUpDown rayBounces = Num("rayBounces", 2, 16, 1, 0);
        private readonly NumericUpDown rayRadius = Num("rayRadius", 100, 5000, 100, 0);
        private readonly CheckBox rayAutoExposure = new CheckBox { Name = "rayAutoExposure", Text = "авто", AutoSize = true };
        private readonly NumericUpDown rayEV = Num("rayEV", -10, 25, 0.5m, 1);
        private readonly NumericUpDown rayLampScale = Num("rayLampScale", 0.01m, 1000, 0.1m, 2);
        private readonly NumericUpDown rayEmissiveScale = Num("rayEmissiveScale", 0.01m, 1000, 0.1m, 2);
        private readonly NumericUpDown rayBudget = Num("rayBudget", 2, 50, 1, 0);
        private readonly TrackBar rayBloom = new TrackBar { Name = "rayBloom" };
        private readonly Label rayBloomValue = new Label();
        private readonly CheckBox rayHazeAuto = new CheckBox { Name = "rayHazeAuto", Text = "по погоде", AutoSize = true };
        private readonly NumericUpDown rayHaze = Num("rayHaze", 0, 0.05m, 0.0001m, 5);
        private readonly NumericUpDown rayMemory = Num("rayMemory", 0, 65536, 256, 0);
        private bool updating;

        private static readonly string[] PostFxNames = { "Обычное", "Высокое", "Очень высокое", "Ультра" };
        public static readonly string PostFxLabel = "Пост-обработка " + RenderLookSettings.PostFxNote;
        private static readonly string[] AoNames = { "Выкл.", "Обычное", "Высокое" };

        /// <summary>The Ray section is the one shown (the mode is Ray).</summary>
        public bool ShowsRay { get; private set; }

        public GraphicsForm(RenderLookSettings look)
        {
            this.look = look;
            Text = "Графика";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            Font = SystemFonts.MessageBoxFont;

            modeNote.SetBounds(12, 12, 316, 32);
            Controls.Add(modeNote);

            BuildGamePanel();
            BuildRayPanel();
            gamePanel.Location = new Point(0, 50);
            rayPanel.Location = new Point(0, 50);
            Controls.Add(gamePanel);
            Controls.Add(rayPanel);

            look.Changed += OnLookChanged;
            FormClosed += (s, e) => look.Changed -= OnLookChanged;
            UpdateFromLook();
        }

        private static NumericUpDown Num(string name, decimal min, decimal max, decimal step, int decimals)
        {
            return new NumericUpDown { Name = name, Minimum = min, Maximum = max, Increment = step, DecimalPlaces = decimals };
        }

        private void BuildGamePanel()
        {
            int y = 0;
            AddRow(gamePanel, PostFxLabel, postFxCombo, ref y);
            postFxCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            postFxCombo.Items.AddRange(PostFxNames);
            postFxCombo.SelectedIndexChanged += (s, e) => Set("postfx", ((PostFxQuality)postFxCombo.SelectedIndex).ToString());

            AddRow(gamePanel, "Затенение (AO)", aoCombo, ref y);
            aoCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            aoCombo.Items.AddRange(AoNames);
            aoCombo.SelectedIndexChanged += (s, e) => Set("ao", ((AoQuality)aoCombo.SelectedIndex).ToString());

            AddSlider(gamePanel, "Яркость", brightnessBar, brightnessValue, 100, ref y);
            brightnessBar.ValueChanged += (s, e) => Set("brightness", Inv(brightnessBar.Value / 100.0f));

            AddSlider(gamePanel, "Мягкость теней", shadowBar, shadowValue, 300, ref y);
            shadowBar.ValueChanged += (s, e) => Set("shadowsoftness", Inv(shadowBar.Value / 100.0f));

            var reset = new Button { Text = "Сбросить на максимум", AutoSize = true };
            reset.Location = new Point(12, y + 4);
            reset.Click += (s, e) =>
            {
                string err;
                look.TrySet("postfx", PostFxQuality.Ultra.ToString(), out err);
                look.TrySet("ao", AoQuality.High.ToString(), out err);
                look.TrySet("brightness", "0.5", out err);
                look.TrySet("shadowsoftness", "1", out err);
            };
            gamePanel.Controls.Add(reset);
            gamePanel.Size = new Size(340, y + 40);
        }

        private void BuildRayPanel()
        {
            int y = 0;
            AddRow(rayPanel, "Отскоки", rayBounces, ref y);
            rayBounces.ValueChanged += (s, e) => Set("bounces", Inv(rayBounces.Value));
            AddRow(rayPanel, "Радиус сцены, м", rayRadius, ref y);
            rayRadius.ValueChanged += (s, e) => Set("radius", Inv(rayRadius.Value));

            rayPanel.Controls.Add(new Label { Text = "Экспозиция, EV", AutoSize = true, Location = new Point(12, y + 4) });
            rayAutoExposure.Location = new Point(150, y + 2);
            rayEV.SetBounds(220, y, 108, 23);
            rayPanel.Controls.Add(rayAutoExposure);
            rayPanel.Controls.Add(rayEV);
            y += 32;
            rayAutoExposure.CheckedChanged += (s, e) => Set("exposure", rayAutoExposure.Checked ? "auto" : Inv(rayEV.Value));
            rayEV.ValueChanged += (s, e) => { if (!rayAutoExposure.Checked) Set("exposure", Inv(rayEV.Value)); };

            AddRow(rayPanel, "Сила ламп", rayLampScale, ref y);
            rayLampScale.ValueChanged += (s, e) => Set("lampscale", Inv(rayLampScale.Value));
            AddRow(rayPanel, "Свечение материалов", rayEmissiveScale, ref y);
            rayEmissiveScale.ValueChanged += (s, e) => Set("emissivescale", Inv(rayEmissiveScale.Value));
            AddRow(rayPanel, "Бюджет кадра, мс", rayBudget, ref y);
            rayBudget.ValueChanged += (s, e) => Set("budget", Inv(rayBudget.Value));

            AddSlider(rayPanel, "Ореол (bloom)", rayBloom, rayBloomValue, 100, ref y);
            rayBloom.ValueChanged += (s, e) => Set("bloom", Inv(rayBloom.Value / 100.0f));

            rayPanel.Controls.Add(new Label { Text = "Дымка, 1/м", AutoSize = true, Location = new Point(12, y + 4) });
            rayHazeAuto.Location = new Point(150, y + 2);
            rayHaze.SetBounds(240, y, 88, 23);
            rayPanel.Controls.Add(rayHazeAuto);
            rayPanel.Controls.Add(rayHaze);
            y += 32;
            rayHazeAuto.CheckedChanged += (s, e) => Set("haze", rayHazeAuto.Checked ? "auto" : Inv(rayHaze.Value));
            rayHaze.ValueChanged += (s, e) => { if (!rayHazeAuto.Checked) Set("haze", Inv(rayHaze.Value)); };

            AddRow(rayPanel, "Память, МБ (0 = авто)", rayMemory, ref y);
            rayMemory.ValueChanged += (s, e) =>
            {
                //0 is auto; between 1 and 255 snaps to the 256 MB minimum
                if ((rayMemory.Value > 0) && (rayMemory.Value < 256)) { rayMemory.Value = 256; return; }
                Set("memory", Inv(rayMemory.Value));
            };
            rayPanel.Size = new Size(340, y + 8);
        }

        private static string Inv(decimal v) => v.ToString(CultureInfo.InvariantCulture);
        private static string Inv(float v) => v.ToString(CultureInfo.InvariantCulture);

        private static void AddRow(Panel p, string text, Control c, ref int y)
        {
            p.Controls.Add(new Label { Text = text, AutoSize = true, Location = new Point(12, y + 4) });
            c.SetBounds(150, y, 178, 23);
            p.Controls.Add(c);
            y += 32;
        }

        private static void AddSlider(Panel p, string text, TrackBar bar, Label value, int max, ref int y)
        {
            p.Controls.Add(new Label { Text = text, AutoSize = true, Location = new Point(12, y + 6) });
            bar.Minimum = 0; bar.Maximum = max; bar.TickStyle = TickStyle.None;
            bar.SmallChange = 1; bar.LargeChange = 10;
            bar.SetBounds(124, y, 160, 30);
            value.SetBounds(288, y + 6, 44, 20);
            p.Controls.Add(bar);
            p.Controls.Add(value);
            y += 36;
        }

        private void Set(string key, string value)
        {
            if (updating) return;
            string err;
            look.TrySet(key, value, out err);
        }

        private void OnLookChanged()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action(OnLookChanged)); return; }
            UpdateFromLook();
        }

        private static decimal Clamp(NumericUpDown n, decimal v) => Math.Min(Math.Max(v, n.Minimum), n.Maximum);

        private void UpdateFromLook()
        {
            updating = true;
            postFxCombo.SelectedIndex = (int)look.PostFx;
            aoCombo.SelectedIndex = (int)look.Ao;
            brightnessBar.Value = (int)Math.Round(look.Brightness * 100);
            shadowBar.Value = (int)Math.Round(look.ShadowSoftness * 100);
            brightnessValue.Text = look.Brightness.ToString("0.00");
            shadowValue.Text = look.ShadowSoftness.ToString("0.00");

            var r = look.Ray;
            rayBounces.Value = Clamp(rayBounces, r.Bounces);
            rayRadius.Value = Clamp(rayRadius, (decimal)r.Radius);
            rayAutoExposure.Checked = r.AutoExposure;
            rayEV.Value = Clamp(rayEV, (decimal)r.ExposureEV);
            rayEV.Enabled = !r.AutoExposure;
            rayLampScale.Value = Clamp(rayLampScale, (decimal)r.LampScale);
            rayEmissiveScale.Value = Clamp(rayEmissiveScale, (decimal)r.EmissiveScale);
            rayBudget.Value = Clamp(rayBudget, (decimal)r.BudgetMs);
            rayBloom.Value = (int)Math.Round(Math.Clamp(r.Bloom, 0, 1) * 100);
            rayBloomValue.Text = r.Bloom.ToString("0.00");
            rayHazeAuto.Checked = r.Haze < 0;
            rayHaze.Value = Clamp(rayHaze, (decimal)Math.Max(r.Haze, 0));
            rayHaze.Enabled = r.Haze >= 0;
            rayMemory.Value = Clamp(rayMemory, r.MemoryMB);

            ShowsRay = look.Mode == RenderLookMode.Ray;
            gamePanel.Visible = !ShowsRay;
            rayPanel.Visible = ShowsRay;
            ClientSize = new Size(340, 50 + (ShowsRay ? rayPanel.Height : gamePanel.Height));
            switch (look.Mode)
            {
                case RenderLookMode.Game: modeNote.Text = "Режим «Как в игре»: настройки действуют сразу."; break;
                case RenderLookMode.Ray: modeNote.Text = "Режим Ray: любая правка начинает кадр заново."; break;
                default: modeNote.Text = "Сейчас режим «Обычный»: настройки начнут действовать в режиме «Как в игре»."; break;
            }
            updating = false;
        }
    }
}
