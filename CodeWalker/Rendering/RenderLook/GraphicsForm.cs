using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace CodeWalker.Rendering
{
    /// <summary>
    /// «Графика»: the game look's settings, like the game's own graphics menu. Edits go straight into the shared
    /// RenderLookSettings (so the view changes at once); changes made elsewhere (the MCP tool) show up here too.
    /// </summary>
    public class GraphicsForm : Form
    {
        private readonly RenderLookSettings look;
        private readonly ComboBox postFxCombo = new ComboBox();
        private readonly ComboBox aoCombo = new ComboBox();
        private readonly TrackBar brightnessBar = new TrackBar();
        private readonly TrackBar shadowBar = new TrackBar();
        private readonly Label brightnessValue = new Label();
        private readonly Label shadowValue = new Label();
        private readonly Label modeNote = new Label();
        private bool updating;

        private static readonly string[] PostFxNames = { "Обычное", "Высокое", "Очень высокое", "Ультра" };
        public static readonly string PostFxLabel = "Пост-обработка " + RenderLookSettings.PostFxNote;
        private static readonly string[] AoNames = { "Выкл.", "Обычное", "Высокое" };

        public GraphicsForm(RenderLookSettings look)
        {
            this.look = look;
            Text = "Графика";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            ClientSize = new Size(340, 250);
            Font = SystemFonts.MessageBoxFont;

            int y = 12;
            modeNote.SetBounds(12, y, 316, 32);
            Controls.Add(modeNote);
            y += 38;

            AddRow(PostFxLabel, postFxCombo, ref y);
            postFxCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            postFxCombo.Items.AddRange(PostFxNames);
            postFxCombo.SelectedIndexChanged += (s, e) => Set("postfx", ((PostFxQuality)postFxCombo.SelectedIndex).ToString());

            AddRow("Затенение (AO)", aoCombo, ref y);
            aoCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            aoCombo.Items.AddRange(AoNames);
            aoCombo.SelectedIndexChanged += (s, e) => Set("ao", ((AoQuality)aoCombo.SelectedIndex).ToString());

            AddSlider("Яркость", brightnessBar, brightnessValue, 100, ref y);
            brightnessBar.ValueChanged += (s, e) => Set("brightness", (brightnessBar.Value / 100.0f).ToString(CultureInfo.InvariantCulture));

            AddSlider("Мягкость теней", shadowBar, shadowValue, 300, ref y);
            shadowBar.ValueChanged += (s, e) => Set("shadowsoftness", (shadowBar.Value / 100.0f).ToString(CultureInfo.InvariantCulture));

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
            Controls.Add(reset);

            look.Changed += OnLookChanged;
            FormClosed += (s, e) => look.Changed -= OnLookChanged;
            UpdateFromLook();
        }

        private void AddRow(string text, Control c, ref int y)
        {
            Controls.Add(new Label { Text = text, AutoSize = true, Location = new Point(12, y + 4) });
            c.SetBounds(130, y, 198, 23);
            Controls.Add(c);
            y += 32;
        }

        private void AddSlider(string text, TrackBar bar, Label value, int max, ref int y)
        {
            Controls.Add(new Label { Text = text, AutoSize = true, Location = new Point(12, y + 6) });
            bar.Minimum = 0; bar.Maximum = max; bar.TickStyle = TickStyle.None;
            bar.SmallChange = 1; bar.LargeChange = 10;
            bar.SetBounds(124, y, 160, 30);
            value.SetBounds(288, y + 6, 44, 20);
            Controls.Add(bar);
            Controls.Add(value);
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

        private void UpdateFromLook()
        {
            updating = true;
            postFxCombo.SelectedIndex = (int)look.PostFx;
            aoCombo.SelectedIndex = (int)look.Ao;
            brightnessBar.Value = (int)Math.Round(look.Brightness * 100);
            shadowBar.Value = (int)Math.Round(look.ShadowSoftness * 100);
            brightnessValue.Text = look.Brightness.ToString("0.00");
            shadowValue.Text = look.ShadowSoftness.ToString("0.00");
            modeNote.Text = (look.Mode == RenderLookMode.Game)
                ? "Режим «Как в игре»: настройки действуют сразу."
                : "Сейчас режим «Обычный»: настройки начнут действовать в режиме «Как в игре».";
            updating = false;
        }
    }
}
