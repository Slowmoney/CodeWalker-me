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
        private int runId;
        private int sortColumn = 0;
        private bool sortAscending = false;

        public ProblemsPanel(ProjectForm projectForm)
        {
            ProjectForm = projectForm;
            Text = "Problems";
            ClientSize = new Size(900, 420);

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(4, 3, 4, 0), WrapContents = false };
            runButton = new Button { Text = "Check the project", AutoSize = true };
            runButton.Click += (s, e) => Run();
            lodCheck = new CheckBox { Text = "LOD hierarchy", Checked = true, AutoSize = true, Margin = new Padding(12, 6, 3, 3) };
            assetsCheck = new CheckBox { Text = "Missing assets", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            errorsCheck = new CheckBox { Text = "Errors", Checked = true, AutoSize = true, Margin = new Padding(16, 6, 3, 3) };
            warningsCheck = new CheckBox { Text = "Warnings", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            infoCheck = new CheckBox { Text = "Info", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            errorsCheck.CheckedChanged += (s, e) => Fill();
            warningsCheck.CheckedChanged += (s, e) => Fill();
            infoCheck.CheckedChanged += (s, e) => Fill();
            top.Controls.AddRange(new Control[] { runButton, lodCheck, assetsCheck, errorsCheck, warningsCheck, infoCheck });

            statusLabel = new Label { Dock = DockStyle.Bottom, Height = 20, Padding = new Padding(6, 3, 6, 0), AutoEllipsis = true, Text = "Press \"Check the project\"" };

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
            int id = ++runId;
            runButton.Enabled = false;
            statusLabel.Text = "Checking...";
            Action<string> progress = text =>
            {
                try { BeginInvoke(new Action(() => { if (id == runId) statusLabel.Text = text; })); } catch (Exception) { }
            };
            Task.Run(() =>
            {
                List<ProjectProblem> res;
                try
                {
                    res = ProjectDiagnostics.Run(ymaps, ytyps, cache, checks, progress, () => (id != runId) || IsDisposed);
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
                        Fill();
                    }));
                }
                catch (Exception) { }
            });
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
                    list.Items.Add(it);
                }
            }
            finally
            {
                list.EndUpdate();
            }
            int errs = problems.Count(p => p.Severity == ProblemSeverity.Error);
            int warns = problems.Count(p => p.Severity == ProblemSeverity.Warning);
            statusLabel.Text = problems.Count + " problem" + (problems.Count == 1 ? "" : "s") + ": " + errs + " error" + (errs == 1 ? "" : "s") + ", " + warns + " warning" + (warns == 1 ? "" : "s")
                + ", " + (problems.Count - errs - warns) + " info.   Click a row to go there, Ctrl+C copies it.";
        }

        private void GoToSelected()
        {
            if (list.SelectedItems.Count == 0) return;
            var p = list.SelectedItems[0].Tag as ProjectProblem;
            if (p != null) ProjectForm?.GoToProblem(p);
        }
    }
}
