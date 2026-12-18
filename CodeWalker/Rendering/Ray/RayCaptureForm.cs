using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>«Снять кадр…»: picture size (window, 2K, 4K, 8K or own), passes (256, 1024, 4096 or own) and the folder.</summary>
    public class RayCaptureForm : Form
    {
        private readonly int windowW, windowH;
        private readonly ComboBox sizeCombo = new ComboBox { Name = "rayCaptureSize", DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox customSize = new TextBox { Name = "rayCaptureCustom", Text = "1920x1080" };
        private readonly ComboBox passesCombo = new ComboBox { Name = "rayCapturePasses", DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly NumericUpDown customPasses = new NumericUpDown { Name = "rayCapturePassesCustom", Minimum = 1, Maximum = RayCapture.MaxSamples, Value = 512 };
        private readonly TextBox folderBox = new TextBox { Name = "rayCaptureFolder" };
        private readonly Label note = new Label();

        private static readonly int[,] Sizes = { { 2560, 1440 }, { 3840, 2160 }, { 7680, 4320 } };
        private static readonly int[] PassPresets = { 256, 1024, 4096 };

        /// <summary>The request made when «Снять» was pressed.</summary>
        public RayCaptureRequest Request { get; private set; }

        public RayCaptureForm(int windowWidth, int windowHeight, string folder)
        {
            windowW = Math.Max(windowWidth, RayCapture.MinSize);
            windowH = Math.Max(windowHeight, RayCapture.MinSize);
            Text = "Снять кадр";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            Font = SystemFonts.MessageBoxFont;
            ClientSize = new Size(420, 214);

            int y = 12;
            Row("Разрешение", ref y, sizeCombo, customSize);
            sizeCombo.Items.Add("Окно (" + windowW + "×" + windowH + ")");
            sizeCombo.Items.Add("2K (2560×1440)");
            sizeCombo.Items.Add("4K (3840×2160)");
            sizeCombo.Items.Add("8K (7680×4320)");
            sizeCombo.Items.Add("Своё");
            sizeCombo.SelectedIndex = 2;
            sizeCombo.SelectedIndexChanged += (s, e) => UpdateState();
            customSize.TextChanged += (s, e) => UpdateState();

            Row("Проходы", ref y, passesCombo, customPasses);
            foreach (var p in PassPresets) passesCombo.Items.Add(p.ToString(CultureInfo.InvariantCulture));
            passesCombo.Items.Add("Своё");
            passesCombo.SelectedIndex = 1;
            passesCombo.SelectedIndexChanged += (s, e) => UpdateState();

            Controls.Add(new Label { Text = "Папка", AutoSize = true, Location = new Point(12, y + 4) });
            folderBox.SetBounds(110, y, 260, 23);
            folderBox.Text = folder ?? "";
            var browse = new Button { Text = "…", Bounds = new Rectangle(376, y - 1, 32, 25) };
            browse.Click += (s, e) =>
            {
                using var d = new FolderBrowserDialog { SelectedPath = folderBox.Text, Description = "Куда сохранить PNG и EXR" };
                if (d.ShowDialog(this) == DialogResult.OK) folderBox.Text = d.SelectedPath;
            };
            Controls.Add(folderBox);
            Controls.Add(browse);
            y += 34;

            note.SetBounds(12, y, 396, 40);
            Controls.Add(note);
            y += 46;

            var ok = new Button { Text = "Снять", Bounds = new Rectangle(232, y, 84, 27) };
            var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(324, y, 84, 27) };
            ok.Click += (s, e) =>
            {
                try
                {
                    var r = BuildRequest();
                    RayCapture.Validate(r);
                    Request = r;
                    DialogResult = DialogResult.OK;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "Снять кадр", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            Controls.Add(ok);
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
            UpdateState();
        }

        private void Row(string text, ref int y, Control left, Control right)
        {
            Controls.Add(new Label { Text = text, AutoSize = true, Location = new Point(12, y + 4) });
            left.SetBounds(110, y, 160, 23);
            right.SetBounds(278, y, 130, 23);
            Controls.Add(left);
            Controls.Add(right);
            y += 34;
        }

        /// <summary>Video memory a capture of w×h takes while it runs: accumulation and glow (float4 each), the glow pyramid, the 8-bit picture.</summary>
        public static int VideoMemoryMB(int w, int h)
        {
            double perPixel = 16 + 16 + 16.0 / 3 + 4;
            return (int)Math.Round((double)w * h * perPixel / 1048576);
        }

        /// <summary>The request the controls describe (the folder is not checked here); a bad own size throws ArgumentException.</summary>
        public RayCaptureRequest BuildRequest()
        {
            int w, h;
            int i = sizeCombo.SelectedIndex;
            if (i == 0) { w = windowW; h = windowH; }
            else if ((i >= 1) && (i <= 3)) { w = Sizes[i - 1, 0]; h = Sizes[i - 1, 1]; }
            else
            {
                var parts = (customSize.Text ?? "").ToLowerInvariant().Replace('×', 'x').Split(new[] { 'x', '*', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if ((parts.Length != 2) || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out w) ||
                    !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out h))
                {
                    throw new ArgumentException("Своё разрешение пишется как 1920x1080");
                }
            }
            int j = passesCombo.SelectedIndex;
            int samples = ((j >= 0) && (j < PassPresets.Length)) ? PassPresets[j] : (int)customPasses.Value;
            return new RayCaptureRequest { Width = w, Height = h, Samples = samples, Folder = folderBox.Text.Trim() };
        }

        private void UpdateState()
        {
            customSize.Enabled = sizeCombo.SelectedIndex == 4;
            customPasses.Enabled = passesCombo.SelectedIndex == PassPresets.Length;
            try
            {
                var r = BuildRequest();
                note.Text = string.Format("Видеопамяти на время снимка: ~{0} МБ. Сцена ждёт полной подгрузки; камера, время и погода берутся на момент нажатия. Отмена — тем же пунктом меню.",
                    VideoMemoryMB(r.Width, r.Height));
            }
            catch (ArgumentException ex)
            {
                note.Text = ex.Message;
            }
        }
    }
}
