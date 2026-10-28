using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace CodeWalker.World
{
    /// <summary>
    /// A folder picker for ped clothing packs, with an editable path box.
    ///
    /// The stock FolderBrowserDialog has no address bar, so navigating to a deep path like
    /// "C:\...\streams\clothes\yahsamods\stream" means a lot of clicking. This lets the path
    /// simply be pasted, with a Browse button as the fallback, and shows what was found in
    /// the folder so it's obvious whether the right one was picked.
    /// </summary>
    public class SelectPackFolderForm : Form
    {
        public string SelectedFolder { get; private set; }
        public DialogResult Result { get; private set; } = DialogResult.Cancel;

        private TextBox PathTextBox;
        private Button BrowseButton;
        private Button OkButton;
        private Button CancelBtn; //not "CancelButton": that name is taken by Form.CancelButton
        private Label InfoLabel;
        private Label CountLabel;
        private FolderBrowserDialog FolderBrowserDialog;
        private Timer CheckTimer;

        public SelectPackFolderForm(string initialPath = null)
        {
            InitializeComponent();
            SelectedFolder = initialPath;
        }

        private void InitializeComponent()
        {
            this.Text = "Select clothing pack folder";
            this.FormBorderStyle = FormBorderStyle.SizableToolWindow;
            this.StartPosition = FormStartPosition.CenterParent;
            this.ClientSize = new Size(560, 172);
            this.MinimumSize = new Size(420, 172);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.ShowInTaskbar = false;

            var prompt = new Label
            {
                Text = "Folder containing the pack's .ydd / .ytd files:",
                Location = new Point(12, 12),
                AutoSize = true,
            };

            PathTextBox = new TextBox
            {
                Location = new Point(12, 34),
                Width = ClientSize.Width - 24 - 32,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            PathTextBox.TextChanged += PathTextBox_TextChanged;

            BrowseButton = new Button
            {
                Text = "...",
                Location = new Point(ClientSize.Width - 12 - 28, 33),
                Size = new Size(28, 23),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
            };
            BrowseButton.Click += BrowseButton_Click;

            InfoLabel = new Label
            {
                Location = new Point(12, 62),
                Size = new Size(ClientSize.Width - 24, 16),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                ForeColor = SystemColors.GrayText,
                AutoEllipsis = true,
            };

            CountLabel = new Label
            {
                Location = new Point(12, 82),
                Size = new Size(ClientSize.Width - 24, 16),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                ForeColor = SystemColors.GrayText,
                AutoEllipsis = true,
            };

            OkButton = new Button
            {
                Text = "OK",
                Size = new Size(85, 26),
                Location = new Point(ClientSize.Width - 12 - 85, ClientSize.Height - 12 - 26),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            };
            OkButton.Click += OkButton_Click;

            CancelBtn = new Button
            {
                Text = "Cancel",
                Size = new Size(85, 26),
                Location = new Point(ClientSize.Width - 12 - 85 - 6 - 85, ClientSize.Height - 12 - 26),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                DialogResult = DialogResult.Cancel,
            };
            CancelBtn.Click += (s, e) => { Result = DialogResult.Cancel; Close(); };

            this.AcceptButton = OkButton;
            this.CancelButton = CancelBtn; //Esc closes the dialog

            FolderBrowserDialog = new FolderBrowserDialog();

            //debounce the folder inspection so typing a long path doesn't hammer the disk.
            CheckTimer = new Timer { Interval = 350 };
            CheckTimer.Tick += (s, e) => { CheckTimer.Stop(); UpdateInfo(); };

            this.Controls.Add(prompt);
            this.Controls.Add(PathTextBox);
            this.Controls.Add(BrowseButton);
            this.Controls.Add(InfoLabel);
            this.Controls.Add(CountLabel);
            this.Controls.Add(OkButton);
            this.Controls.Add(CancelBtn);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);

            if (!string.IsNullOrEmpty(SelectedFolder) && Directory.Exists(SelectedFolder))
            {
                PathTextBox.Text = SelectedFolder;
            }
            else
            {
                //start from the clipboard if it holds a path - that's the common workflow here.
                TryPasteFromClipboard();
            }

            PathTextBox.SelectAll();
            PathTextBox.Focus();
            UpdateInfo();
        }

        private void TryPasteFromClipboard()
        {
            try
            {
                if (!Clipboard.ContainsText()) return;

                var text = Clipboard.GetText()?.Trim().Trim('"');
                if (string.IsNullOrEmpty(text)) return;
                if (!Directory.Exists(text)) return;

                PathTextBox.Text = text;
            }
            catch { } //clipboard can be locked by another process
        }

        private void PathTextBox_TextChanged(object sender, EventArgs e)
        {
            CheckTimer.Stop();
            CheckTimer.Start();
        }

        private void BrowseButton_Click(object sender, EventArgs e)
        {
            var current = PathTextBox.Text?.Trim().Trim('"');
            if (!string.IsNullOrEmpty(current) && Directory.Exists(current))
            {
                FolderBrowserDialog.SelectedPath = current;
            }

            if (FolderBrowserDialog.ShowDialogNew() == DialogResult.OK)
            {
                PathTextBox.Text = FolderBrowserDialog.SelectedPath;
                UpdateInfo();
            }
        }

        /// <summary>
        /// Reports whether the typed folder exists and how many pack files it holds, so the
        /// user can tell immediately if they picked the right folder.
        /// </summary>
        private void UpdateInfo()
        {
            var path = PathTextBox.Text?.Trim().Trim('"');

            if (string.IsNullOrEmpty(path))
            {
                InfoLabel.Text = "";
                CountLabel.Text = "";
                OkButton.Enabled = false;
                return;
            }

            if (!Directory.Exists(path))
            {
                InfoLabel.Text = "Folder not found.";
                InfoLabel.ForeColor = Color.Firebrick;
                CountLabel.Text = "";
                OkButton.Enabled = false;
                return;
            }

            InfoLabel.Text = "Folder found.";
            InfoLabel.ForeColor = Color.ForestGreen;

            int ydd, ytd;
            try
            {
                ydd = Directory.GetFiles(path, "*.ydd", SearchOption.AllDirectories).Length;
                ytd = Directory.GetFiles(path, "*.ytd", SearchOption.AllDirectories).Length;
            }
            catch (Exception ex)
            {
                InfoLabel.Text = "Folder could not be read: " + ex.Message;
                InfoLabel.ForeColor = Color.Firebrick;
                CountLabel.Text = "";
                OkButton.Enabled = false;
                return;
            }

            if ((ydd == 0) && (ytd == 0))
            {
                CountLabel.Text = "No .ydd or .ytd files found here (searched subfolders too).";
                CountLabel.ForeColor = Color.DarkOrange;
                OkButton.Enabled = false;
            }
            else
            {
                var comps = ydd == 0 ? "no components" : (ydd + (ydd == 1 ? " component" : " components"));
                CountLabel.Text = "Found " + comps + ", " + ytd + (ytd == 1 ? " texture" : " textures") + ".";
                CountLabel.ForeColor = SystemColors.GrayText;
                OkButton.Enabled = true;
            }
        }

        private void OkButton_Click(object sender, EventArgs e)
        {
            var path = PathTextBox.Text?.Trim().Trim('"');
            if (string.IsNullOrEmpty(path)) return;
            if (!Directory.Exists(path))
            {
                MessageBox.Show("That folder does not exist:\n\n" + path, "Folder not found",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SelectedFolder = path;
            Result = DialogResult.OK;
            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && (CheckTimer != null))
            {
                CheckTimer.Dispose();
                CheckTimer = null;
            }
            base.Dispose(disposing);
        }
    }
}
