using CodeWalker.GameFiles;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CodeWalker.Tools
{
    /// <summary>
    /// Front end for joaat-solver.exe (Tools\joaat-solver.exe next to CodeWalker.exe):
    /// finds strings that have a given JOAAT hash (meet in the middle), so unknown "hash_XXXXXXXX" names can be recovered.
    /// The solver runs as a separate process, so the UI stays responsive and "Stop" can simply kill it.
    /// </summary>
    public class JoaatSolverForm : Form
    {
        private TextBox HashTextBox;
        private Label KnownLabel;
        private TextBox PatternTextBox;
        private TextBox PrefixTextBox;
        private TextBox SuffixTextBox;
        private ComboBox CharsetComboBox;
        private NumericUpDown MinLenUpDown;
        private NumericUpDown MaxLenUpDown;
        private NumericUpDown LimitUpDown;
        private Button RunButton;
        private Button StopButton;
        private ListBox ResultsListBox;
        private Label StatusLabel;
        private Button CopyButton;
        private Button AddButton;
        private Timer FlushTimer;

        private Process proc;
        private ConcurrentQueue<string> outQueue = new ConcurrentQueue<string>();
        private volatile string lastStatus = "";
        private volatile bool procDone = false;
        private DateTime startTime;
        private int resultCount = 0;

        public static string SolverPath
        {
            get { return Path.Combine(Application.StartupPath, "Tools", "joaat-solver.exe"); }
        }


        public JoaatSolverForm(string hash = null)
        {
            BuildUI();
            if (!string.IsNullOrEmpty(hash)) HashTextBox.Text = hash;
            UpdateKnownLabel();
            UpdateButtons(false);
        }


        private void BuildUI()
        {
            Text = "JOAAT solver";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(560, 520);
            MinimumSize = new Size(480, 420);
            Font = new Font("Segoe UI", 9f);

            var top = new TableLayoutPanel();
            top.Dock = DockStyle.Top;
            top.AutoSize = true;
            top.ColumnCount = 4;
            top.Padding = new Padding(8, 8, 8, 0);
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            HashTextBox = new TextBox { Dock = DockStyle.Fill };
            HashTextBox.TextChanged += (s, e) => UpdateKnownLabel();
            KnownLabel = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Anchor = AnchorStyles.Left };
            PatternTextBox = new TextBox { Dock = DockStyle.Fill };
            PrefixTextBox = new TextBox { Dock = DockStyle.Fill };
            SuffixTextBox = new TextBox { Dock = DockStyle.Fill };
            CharsetComboBox = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
            CharsetComboBox.Items.AddRange(new object[] { "gta", "alpha", "alnum", "path", "digits", "hex" });
            CharsetComboBox.Text = "gta";
            MinLenUpDown = new NumericUpDown { Minimum = 1, Maximum = 16, Value = 1, Width = 60 };
            MaxLenUpDown = new NumericUpDown { Minimum = 1, Maximum = 16, Value = 8, Width = 60 };
            LimitUpDown = new NumericUpDown { Minimum = 1, Maximum = 1000000, Value = 200, Width = 80 };

            AddRow(top, "Hash:", HashTextBox, 3);
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            top.Controls.Add(KnownLabel, 1, top.RowCount);
            top.SetColumnSpan(KnownLabel, 3);
            top.RowCount++;
            AddRow(top, "Pattern:", PatternTextBox, 3);
            AddRow(top, "Prefix:", PrefixTextBox, 1, "Suffix:", SuffixTextBox);
            AddRow(top, "Charset:", CharsetComboBox, 1, "Limit:", LimitUpDown);
            var lenpanel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            lenpanel.Controls.Add(MinLenUpDown);
            lenpanel.Controls.Add(new Label { Text = "to", AutoSize = true, Margin = new Padding(6, 6, 6, 0) });
            lenpanel.Controls.Add(MaxLenUpDown);
            lenpanel.Controls.Add(new Label { Text = "chars (each * / unknown part)", AutoSize = true, Margin = new Padding(6, 6, 0, 0) });
            AddRow(top, "Length:", lenpanel, 3);

            var hint = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = false,
                Height = 76,
                Padding = new Padding(8, 4, 8, 0),
                ForeColor = SystemColors.GrayText,
                Text = "Hash: 0xB779A091, hash_B779A091 or a decimal number.\r\n" +
                       "Pattern: ? one char, * unknown part (length below), [abc] [a-f] set, {NNNN} digits, {0..4} / {00..15} range, {a,b} alternatives, \\ escape.\r\n" +
                       "e.g. mp?_char_team, mj_map_*, prop_{bench,chair}_{NN}. With a pattern, prefix/suffix are ignored."
            };

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 4, 8, 4) };
            RunButton = new Button { Text = "Solve", AutoSize = true };
            StopButton = new Button { Text = "Stop", AutoSize = true };
            CopyButton = new Button { Text = "Copy selected", AutoSize = true };
            AddButton = new Button { Text = "Add selected to strings.txt", AutoSize = true };
            RunButton.Click += (s, e) => StartSolve();
            StopButton.Click += (s, e) => StopSolve();
            CopyButton.Click += (s, e) => CopySelected();
            AddButton.Click += (s, e) => AddSelectedToStrings();
            buttons.Controls.AddRange(new Control[] { RunButton, StopButton, CopyButton, AddButton });
            AcceptButton = RunButton;

            StatusLabel = new Label { Dock = DockStyle.Bottom, Height = 22, Padding = new Padding(8, 3, 8, 0), AutoEllipsis = true };
            ResultsListBox = new ListBox
            {
                Dock = DockStyle.Fill,
                SelectionMode = SelectionMode.MultiExtended,
                IntegralHeight = false,
                Font = new Font("Consolas", 9.5f),
                HorizontalScrollbar = true
            };
            ResultsListBox.DoubleClick += (s, e) => CopySelected();

            Controls.Add(ResultsListBox);
            Controls.Add(StatusLabel);
            Controls.Add(buttons);
            Controls.Add(hint);
            Controls.Add(top);

            FlushTimer = new Timer { Interval = 100 };
            FlushTimer.Tick += (s, e) => FlushResults();
        }

        private static void AddRow(TableLayoutPanel t, string label1, Control c1, int span1, string label2 = null, Control c2 = null)
        {
            int row = t.RowCount;
            t.RowCount = row + 1;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.Controls.Add(new Label { Text = label1, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 6, 0) }, 0, row);
            t.Controls.Add(c1, 1, row);
            if (span1 > 1) t.SetColumnSpan(c1, span1);
            if (c2 != null)
            {
                t.Controls.Add(new Label { Text = label2, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(8, 6, 6, 0) }, 2, row);
                t.Controls.Add(c2, 3, row);
            }
        }


        // ---- hash parsing (same rules as the solver, only used to show the "already known" name) ----

        private static bool TryParseHash(string text, out uint hash)
        {
            hash = 0;
            var s = (text ?? "").Trim();
            if (s.Length == 0) return false;
            if (s.StartsWith("hash_", StringComparison.OrdinalIgnoreCase)) s = "0x" + s.Substring(5);
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                return uint.TryParse(s.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out hash);
            }
            long l;
            if (long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out l))
            {
                if ((l >= 0) && (l <= uint.MaxValue)) { hash = (uint)l; return true; }
                if ((l < 0) && (l >= int.MinValue)) { hash = unchecked((uint)(int)l); return true; }
            }
            return false;
        }

        private void UpdateKnownLabel()
        {
            uint h;
            if (!TryParseHash(HashTextBox.Text, out h))
            {
                KnownLabel.Text = (HashTextBox.Text.Trim().Length == 0) ? "" : "Not a valid hash";
                KnownLabel.ForeColor = SystemColors.GrayText;
                return;
            }
            var known = JenkIndex.TryGetString(h);
            if (string.IsNullOrEmpty(known))
            {
                known = GlobalText.TryGetString(h);
            }
            if (!string.IsNullOrEmpty(known))
            {
                KnownLabel.Text = "Already known: " + known;
                KnownLabel.ForeColor = Color.DarkGreen;
            }
            else
            {
                KnownLabel.Text = "0x" + h.ToString("X8") + " - not in the current string index";
                KnownLabel.ForeColor = SystemColors.GrayText;
            }
        }


        // ---- running the solver ----

        private static bool IsSimplePattern(string s)
        {
            if (s.EndsWith("\\")) return false; //a trailing backslash would escape the closing quote
            foreach (var c in s)
            {
                if (char.IsWhiteSpace(c) || (c == '"')) return false;
            }
            return true;
        }

        private static bool IsSimpleToken(string s)
        {
            foreach (var c in s)
            {
                if (char.IsWhiteSpace(c) || (c == '"') || (c == '\\')) return false;
            }
            return true;
        }

        private void StartSolve()
        {
            if ((proc != null) && !procDone) return;

            uint h;
            if (!TryParseHash(HashTextBox.Text, out h))
            {
                MessageBox.Show(this, "Enter a hash like 0xB779A091, hash_B779A091 or a decimal number.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var pattern = PatternTextBox.Text.Trim();
            var exe = SolverPath;
            if (!File.Exists(exe))
            {
                MessageBox.Show(this, "joaat-solver.exe was not found:\n" + exe, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var prefix = PrefixTextBox.Text.Trim();
            var suffix = SuffixTextBox.Text.Trim();
            var charset = CharsetComboBox.Text.Trim();
            if (!IsSimplePattern(pattern) || !IsSimpleToken(prefix) || !IsSimpleToken(suffix) || !IsSimpleToken(charset) || (charset.Length == 0))
            {
                MessageBox.Show(this, "Pattern, prefix, suffix and charset can't contain spaces or quotes.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            int min = (int)MinLenUpDown.Value;
            int max = (int)MaxLenUpDown.Value;
            if (min > max) { var t = min; min = max; max = t; MinLenUpDown.Value = min; MaxLenUpDown.Value = max; }

            var sb = new StringBuilder();
            sb.Append("solve 0x").Append(h.ToString("X8"));
            sb.Append(" --min ").Append(min).Append(" --max ").Append(max);
            sb.Append(" --charset ").Append(charset);
            sb.Append(" --limit ").Append((int)LimitUpDown.Value);
            if (pattern.Length > 0)
            {
                //the solver does not accept --pattern together with --prefix/--suffix
                sb.Append(" --pattern \"").Append(pattern).Append("\"");
            }
            else
            {
                if (prefix.Length > 0) sb.Append(" --prefix ").Append(prefix);
                if (suffix.Length > 0) sb.Append(" --suffix ").Append(suffix);
            }

            ResultsListBox.Items.Clear();
            string dummy;
            while (outQueue.TryDequeue(out dummy)) { }
            resultCount = 0;
            lastStatus = "";
            procDone = false;

            var psi = new ProcessStartInfo(exe, sb.ToString());
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            try
            {
                var p = new Process();
                p.StartInfo = psi;
                p.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) outQueue.Enqueue(e.Data.Trim()); };
                p.ErrorDataReceived += (s, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) lastStatus = e.Data.Trim(); };
                p.Start();
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { } //keep the machine usable while it crunches
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                proc = p;
                Task.Run(() => { try { p.WaitForExit(); } catch { } procDone = true; });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not start the solver:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                proc = null;
                return;
            }

            startTime = DateTime.Now;
            StatusLabel.Text = "Running...";
            UpdateButtons(true);
            FlushTimer.Start();
        }

        private void StopSolve()
        {
            var p = proc;
            if ((p != null) && !procDone)
            {
                try { p.Kill(); } catch { }
            }
        }

        private void FlushResults()
        {
            int n = 0;
            string line;
            ResultsListBox.BeginUpdate();
            while ((n < 2000) && outQueue.TryDequeue(out line))
            {
                ResultsListBox.Items.Add(line);
                resultCount++;
                n++;
            }
            ResultsListBox.EndUpdate();

            var secs = (DateTime.Now - startTime).TotalSeconds;
            if (procDone && outQueue.IsEmpty)
            {
                FlushTimer.Stop();
                var exit = "";
                try { exit = (proc != null) ? ((proc.ExitCode == 0) ? "" : " (stopped or failed, exit code " + proc.ExitCode + ")") : ""; } catch { }
                StatusLabel.Text = string.Format("Done in {0:0.0} s: {1} result(s){2}", secs, resultCount, exit);
                if (!string.IsNullOrEmpty(lastStatus)) StatusLabel.Text += "   " + lastStatus;
                try { proc.Dispose(); } catch { }
                proc = null;
                UpdateButtons(false);
            }
            else
            {
                StatusLabel.Text = string.Format("Running {0:0} s: {1} result(s)", secs, resultCount);
            }
        }

        private void UpdateButtons(bool running)
        {
            RunButton.Enabled = !running;
            StopButton.Enabled = running;
            HashTextBox.Enabled = !running;
        }


        // ---- results ----

        private List<string> SelectedStrings()
        {
            var res = new List<string>();
            foreach (var o in ResultsListBox.SelectedItems) res.Add(o.ToString());
            return res;
        }

        private void CopySelected()
        {
            var sel = SelectedStrings();
            if (sel.Count == 0) return;
            try { Clipboard.SetText(string.Join(Environment.NewLine, sel)); } catch { }
        }

        private void AddSelectedToStrings()
        {
            var sel = SelectedStrings();
            if (sel.Count == 0)
            {
                MessageBox.Show(this, "Select one or more results first.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var path = Path.Combine(Application.StartupPath, "strings.txt");
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string content = "";
            try
            {
                if (File.Exists(path))
                {
                    content = File.ReadAllText(path);
                    foreach (var l in content.Split('\n')) existing.Add(l.Trim());
                }
                var sb = new StringBuilder();
                if ((content.Length > 0) && !content.EndsWith("\n")) sb.Append("\r\n");
                int added = 0;
                foreach (var s in sel)
                {
                    JenkIndex.Ensure(s); //usable right away in this session
                    if (existing.Add(s))
                    {
                        sb.Append(s).Append("\r\n");
                        added++;
                    }
                }
                if (added > 0) File.AppendAllText(path, sb.ToString());
                UpdateKnownLabel();
                MessageBox.Show(this, string.Format("{0} string(s) added to\n{1}\n({2} were already there).\n\n" +
                    "To keep them in the repository also add them to CodeWalker.Core\\strings.txt.", added, path, sel.Count - added),
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not write strings.txt:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopSolve();
            FlushTimer.Stop();
            base.OnFormClosing(e);
        }
    }
}
