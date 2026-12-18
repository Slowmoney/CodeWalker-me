using CodeWalker.GameFiles;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CodeWalker.Project.Panels
{
    /// <summary>The problems found in the project's map files (LOD hierarchy, missing assets...). Selecting one goes to the place in the world.</summary>
    public class ProblemsPanel : ProjectPanel
    {
        public ProjectForm ProjectForm;

        private readonly Button runButton;
        private readonly CheckBox lodCheck;
        private readonly CheckBox assetsCheck;
        private readonly CheckBox errorsCheck;
        private readonly CheckBox warningsCheck;
        private readonly CheckBox infoCheck;
        private readonly Label statusLabel;
        private readonly ListView list;
        private List<ProjectProblem> problems = new List<ProjectProblem>();
        private CheckBox dupCheck, texCheck, collCheck, lightsCheck, boundsCheck, mloCheck, yddCheck, lodMeshCheck;
        private int runId;
        private string lastTimings = "";
        private readonly Button exportButton;
        private int sortColumn = 0;
        private bool sortAscending = false;

        public ProblemsPanel(ProjectForm projectForm)
        {
            ProjectForm = projectForm;
            Text = "Problems";
            ClientSize = new Size(900, 420);

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 84, Padding = new Padding(4, 3, 4, 0), WrapContents = true };
            runButton = new Button { Text = "Check the project", AutoSize = true };
            runButton.Click += (s, e) => Run();
            exportButton = new Button { Text = "Export CSV...", AutoSize = true };
            exportButton.Click += (s, e) => ExportCsv();
            lodCheck = new CheckBox { Text = "LOD hierarchy", Checked = true, AutoSize = true, Margin = new Padding(12, 6, 3, 3) };
            assetsCheck = new CheckBox { Text = "Missing assets", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            errorsCheck = new CheckBox { Text = "Errors", Checked = true, AutoSize = true, Margin = new Padding(16, 6, 3, 3) };
            warningsCheck = new CheckBox { Text = "Warnings", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            infoCheck = new CheckBox { Text = "Info", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            errorsCheck.CheckedChanged += (s, e) => Fill();
            warningsCheck.CheckedChanged += (s, e) => Fill();
            infoCheck.CheckedChanged += (s, e) => Fill();
            dupCheck = new CheckBox { Text = "Duplicates / z-fighting", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            texCheck = new CheckBox { Text = "Textures", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            collCheck = new CheckBox { Text = "Collision", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            lightsCheck = new CheckBox { Text = "Lights", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            boundsCheck = new CheckBox { Text = "Bounds", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            mloCheck = new CheckBox { Text = "Interiors (MLO)", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            yddCheck = new CheckBox { Text = "Drawable dictionaries", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            lodMeshCheck = new CheckBox { Text = "LOD geometry (slow)", Checked = false, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            top.Controls.AddRange(new Control[] { runButton, exportButton, lodCheck, assetsCheck, dupCheck, texCheck, collCheck, lightsCheck, boundsCheck, mloCheck, yddCheck, lodMeshCheck, errorsCheck, warningsCheck, infoCheck });

            statusLabel = new Label { Dock = DockStyle.Bottom, Height = 20, Padding = new Padding(6, 3, 6, 0), AutoEllipsis = true, Text = "Tick what to check, then press \"Check the project\". Nothing runs until then." };

            list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, GridLines = true };
            list.Columns.Add("Severity", 70);
            list.Columns.Add("Check", 120);
            list.Columns.Add("File", 170);
            list.Columns.Add("Name", 190);
            list.Columns.Add("Position", 150);
            list.Columns.Add("Problem", 700);
            list.SelectedIndexChanged += (s, e) => GoToSelected();
            list.ColumnClick += (s, e) =>
            {
                if (e.Column == sortColumn) sortAscending = !sortAscending;
                else { sortColumn = e.Column; sortAscending = true; }
                Fill();
            };
            list.KeyDown += (s, e) =>
            {
                if ((e.Control && (e.KeyCode == Keys.C)) && (list.SelectedItems.Count > 0))
                {
                    var p = list.SelectedItems[0].Tag as ProjectProblem;
                    if (p != null) Clipboard.SetText(p.ToString());
                }
            };

            Controls.Add(list);
            Controls.Add(top);
            Controls.Add(statusLabel);
        }

        private IEnumerable<string> SelectedChecks()
        {
            if (lodCheck.Checked) yield return "lod";
            if (assetsCheck.Checked) yield return "assets";
            if (dupCheck.Checked) yield return "duplicates";
            if (texCheck.Checked) yield return "textures";
            if (collCheck.Checked) yield return "collision";
            if (lightsCheck.Checked) yield return "lights";
            if (boundsCheck.Checked) yield return "bounds";
            if (mloCheck.Checked) yield return "mlo";
            if (yddCheck.Checked) yield return "ydd";
            if (lodMeshCheck.Checked) yield return "lodmesh";
        }

        public void Run()
        {
            var pf = ProjectForm;
            var proj = pf?.CurrentProjectFile;
            if (proj == null)
            {
                statusLabel.Text = "No project is open";
                return;
            }
            var checks = SelectedChecks().ToList();
            var ymaps = proj.YmapFiles.ToList();
            var ytyps = proj.YtypFiles.ToList();
            var cache = pf.GameFileCache;
            var files = ProjectFileSet.From(proj);
            int id = ++runId;
            runButton.Enabled = false;
            statusLabel.Text = "Checking...";
            //the checks report progress thousands of times; only the newest text is shown, posted at most every 150 ms
            string latest = null;
            long lastPost = 0;
            int posted = 0;
            Action<string> progress = text =>
            {
                System.Threading.Volatile.Write(ref latest, text);
                long now = Environment.TickCount;
                if ((now - System.Threading.Interlocked.Read(ref lastPost) < 150) || (System.Threading.Interlocked.Exchange(ref posted, 1) != 0)) return;
                System.Threading.Interlocked.Exchange(ref lastPost, now);
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        System.Threading.Interlocked.Exchange(ref posted, 0);
                        var t = System.Threading.Volatile.Read(ref latest);
                        if ((id == runId) && (t != null) && (statusLabel.Text != t)) statusLabel.Text = t;
                    }));
                }
                catch (Exception) { System.Threading.Interlocked.Exchange(ref posted, 0); }
            };
            //its own thread at a low priority: the check reads the same caches the renderer does, and it must never get in the way of the map view
            var worker = new System.Threading.Thread(() =>
            {
                List<ProjectProblem> res;
                try
                {
                    res = ProjectDiagnostics.Run(ymaps, ytyps, cache, checks, progress, () => (id != runId) || IsDisposed, files);
                }
                catch (Exception ex)
                {
                    try { BeginInvoke(new Action(() => { statusLabel.Text = "The check failed: " + ex.Message; runButton.Enabled = true; })); } catch (Exception) { }
                    return;
                }
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        runButton.Enabled = true;
                        if (id != runId) return;
                        problems = res;
                        lastTimings = ProjectDiagnostics.LastTimings;
                        Fill();
                    }));
                }
                catch (Exception) { }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "Problems check" };
            worker.Start();
        }

        /// <summary>The problems as CSV text with the list separator of the culture. Coordinates stay numbers; only text that looks like a formula gets an apostrophe.</summary>
        public static string BuildCsv(IEnumerable<ProjectProblem> rows, System.Globalization.CultureInfo ci)
        {
            char sep = CodeWalker.Minimap.CsvTable.Separator(ci);
            var sb = new System.Text.StringBuilder();
            sb.Append(CodeWalker.Minimap.CsvTable.Line(sep, new[] { "Severity", "Check", "File", "Name", "X", "Y", "Z", "Problem" }));
            foreach (var p in rows)
            {
                string x = "", y = "", z = "";
                if (p.Position.HasValue)
                {
                    x = CodeWalker.Minimap.CsvTable.Number(p.Position.Value.X, ci);
                    y = CodeWalker.Minimap.CsvTable.Number(p.Position.Value.Y, ci);
                    z = CodeWalker.Minimap.CsvTable.Number(p.Position.Value.Z, ci);
                }
                sb.Append(CodeWalker.Minimap.CsvTable.Line(sep, new[]
                {
                    CodeWalker.Minimap.CsvTable.Raw(p.Severity.ToString(), sep), CodeWalker.Minimap.CsvTable.Text(p.Check, sep), CodeWalker.Minimap.CsvTable.Text(p.File, sep),
                    CodeWalker.Minimap.CsvTable.Text(p.Name, sep), CodeWalker.Minimap.CsvTable.Raw(x, sep), CodeWalker.Minimap.CsvTable.Raw(y, sep), CodeWalker.Minimap.CsvTable.Raw(z, sep),
                    CodeWalker.Minimap.CsvTable.Text(p.Text, sep),
                }));
            }
            return sb.ToString();
        }

        /// <summary>Writes the problems in the list (what the severity filters show, in the order of the list) to a CSV file that Excel opens</summary>
        private void ExportCsv()
        {
            var rows = list.Items.Cast<ListViewItem>().Select(i => i.Tag as ProjectProblem).Where(p => p != null).ToList();
            if (rows.Count == 0)
            {
                statusLabel.Text = "Nothing to export: run the check first";
                return;
            }
            using (var dlg = new SaveFileDialog { Filter = "CSV file (*.csv)|*.csv", FileName = "problems.csv", DefaultExt = "csv", Title = "Export the problems" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string err;
                if (CodeWalker.Minimap.CsvTable.TryWrite(dlg.FileName, BuildCsv(rows, System.Globalization.CultureInfo.CurrentCulture), out err))
                {
                    statusLabel.Text = "Exported " + rows.Count + " problem" + (rows.Count == 1 ? "" : "s") + " to " + dlg.FileName;
                }
                else
                {
                    statusLabel.Text = err;
                    MessageBox.Show(this, err, "Export the problems", MessageBoxButtons.OK, MessageBoxIcon.Warning); //not only the status line: a file Excel holds open must not look like a silent success
                }
            }
        }

        private void Fill()
        {
            Func<ProblemSeverity, bool> show = s =>
                (s == ProblemSeverity.Error) ? errorsCheck.Checked : (s == ProblemSeverity.Warning) ? warningsCheck.Checked : infoCheck.Checked;
            var shown = problems.Where(p => show(p.Severity));
            Func<ProjectProblem, string> key = p =>
            {
                switch (sortColumn)
                {
                    case 0: return ((int)(2 - (int)p.Severity)).ToString();
                    case 1: return p.Check;
                    case 2: return p.File;
                    case 3: return p.Name;
                    case 4: return p.Position.HasValue ? p.Position.Value.X.ToString("00000.0") : "";
                    default: return p.Text;
                }
            };
            var sorted = sortAscending ? shown.OrderBy(key, StringComparer.OrdinalIgnoreCase) : shown.OrderByDescending(key, StringComparer.OrdinalIgnoreCase);
            if (sortColumn == 0) sorted = sortAscending ? shown.OrderBy(p => (int)p.Severity).ThenBy(p => p.Check) : shown.OrderByDescending(p => (int)p.Severity).ThenBy(p => p.Check);

            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                var items = new List<ListViewItem>();
                foreach (var p in sorted)
                {
                    var it = new ListViewItem(p.Severity.ToString());
                    it.SubItems.Add(p.Check ?? "");
                    it.SubItems.Add(p.File ?? "");
                    it.SubItems.Add(p.Name ?? "");
                    it.SubItems.Add(p.Position.HasValue ? p.Position.Value.X.ToString("0.0") + ", " + p.Position.Value.Y.ToString("0.0") + ", " + p.Position.Value.Z.ToString("0.0") : "");
                    it.SubItems.Add(p.Text ?? "");
                    it.Tag = p;
                    it.ForeColor = (p.Severity == ProblemSeverity.Error) ? Color.Firebrick : (p.Severity == ProblemSeverity.Warning) ? Color.DarkGoldenrod : Color.DimGray;
                    items.Add(it);
                }
                list.Items.AddRange(items.ToArray());
            }
            finally
            {
                list.EndUpdate();
            }
            int errs = problems.Count(p => p.Severity == ProblemSeverity.Error);
            int warns = problems.Count(p => p.Severity == ProblemSeverity.Warning);
            statusLabel.Text = problems.Count + " problem" + (problems.Count == 1 ? "" : "s") + ": " + errs + " error" + (errs == 1 ? "" : "s") + ", " + warns + " warning" + (warns == 1 ? "" : "s")
                + ", " + (problems.Count - errs - warns) + " info" + ((lastTimings.Length > 0) ? " (checked in " + lastTimings + ")" : "") + ".   Click a row to go there, Ctrl+C copies it.";
        }

        private void GoToSelected()
        {
            if (list.SelectedItems.Count == 0) return;
            var p = list.SelectedItems[0].Tag as ProjectProblem;
            if (p != null) ProjectForm?.GoToProblem(p);
        }
    }
}
