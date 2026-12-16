using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using CodeWalker.World;

namespace CodeWalker.Studio
{
    /// <summary>
    /// The stock parts of the vehicle (fragment children, named after their bones) with a checkbox each: unchecked parts are hidden.
    /// "Isolate" (context menu, double-click) shows one part alone. Writes StudioState only; the form applies it.
    /// </summary>
    public class PartsPanel : StudioPanel
    {
        private readonly StudioForm form;
        private readonly StudioState state;
        private readonly TreeView tree = new TreeView { Dock = DockStyle.Fill, CheckBoxes = true, HideSelection = false };
        private readonly Label empty = new Label { Dock = DockStyle.Top, Height = 28, ForeColor = System.Drawing.SystemColors.GrayText, Padding = new Padding(6, 6, 0, 0) };
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly List<string> names = new List<string>();
        private readonly Action<Vehicle> onLoaded;
        private readonly Action<StudioState, string> onState;
        private bool suppress;

        public PartsPanel(StudioForm form) : base("parts", "Parts")
        {
            this.form = form;
            state = form.State;
            Controls.Add(tree);
            Controls.Add(empty);
            tree.BringToFront();

            var isolate = new ToolStripMenuItem("Изолировать");
            isolate.Click += (s, e) => { var n = tree.SelectedNode; if (n != null && n.Tag is string) Isolate((string)n.Tag); };
            var showAll = new ToolStripMenuItem("Показать все");
            showAll.Click += (s, e) => ShowAll();
            menu.Items.AddRange(new ToolStripItem[] { isolate, showAll });
            tree.ContextMenuStrip = menu;
            tree.NodeMouseClick += (s, e) => tree.SelectedNode = e.Node;
            tree.NodeMouseDoubleClick += (s, e) =>
            {
                var part = e.Node.Tag as string;
                if (part != null) Isolate(string.Equals(state.IsolatedPart, part, StringComparison.OrdinalIgnoreCase) ? null : part);
            };
            tree.AfterCheck += (s, e) =>
            {
                if (suppress) return;
                var part = e.Node.Tag as string;
                if (part == null) { SetAll(e.Node.Checked); return; }
                WriteVisible(part, e.Node.Checked);
            };

            onLoaded = v => form.PostUi(Rebuild);
            onState = (st, name) => { if (name == "HiddenParts" || name == "IsolatedPart") form.PostUi(RefreshChecks); };
            form.VehicleLoaded += onLoaded;
            state.Changed += onState;
            HandleCreated += (s, e) => Rebuild();
            Rebuild();
        }

        public IReadOnlyList<string> PartNames { get { return names; } }

        public bool IsVisible(string part)
        {
            if (state.IsolatedPart != null) return string.Equals(state.IsolatedPart, part, StringComparison.OrdinalIgnoreCase);
            return !state.HiddenParts.Contains(part);
        }

        public void SetVisible(string part, bool visible)
        {
            WriteVisible(part, visible);
            RefreshChecks();
        }

        /// <summary>Shows one part alone; null shows every part that isn't unchecked again.</summary>
        public void Isolate(string part)
        {
            state.IsolatedPart = string.IsNullOrEmpty(part) ? null : part;
            RefreshChecks();
        }

        public void ShowAll()
        {
            state.HiddenParts.Clear();
            state.IsolatedPart = null;
            state.Touch("HiddenParts");
            RefreshChecks();
        }

        private void SetAll(bool visible)
        {
            foreach (var n in names) if (visible) state.HiddenParts.Remove(n); else state.HiddenParts.Add(n);
            state.Touch("HiddenParts");
            RefreshChecks();
        }

        private void WriteVisible(string part, bool visible)
        {
            if (visible) state.HiddenParts.Remove(part); else state.HiddenParts.Add(part);
            if (state.IsolatedPart != null && visible) state.IsolatedPart = null;   //ticking a part while another is isolated ends the isolation
            state.Touch("HiddenParts");
        }

        public void Rebuild()
        {
            if (IsDisposed) return;
            var parts = VehicleParts.List(form.CurrentVehicle);
            names.Clear();
            suppress = true;
            try
            {
                tree.BeginUpdate();
                tree.Nodes.Clear();
                if (parts.Count == 0)
                {
                    empty.Text = form.CurrentVehicle == null ? "Выберите машину." : "У этой модели нет отдельных частей.";
                    empty.Visible = true;
                }
                else
                {
                    empty.Visible = false;
                    var root = tree.Nodes.Add("Части (" + parts.Count + ")");
                    foreach (var p in parts)
                    {
                        names.Add(p.Name);
                        root.Nodes.Add(new TreeNode(p.Name) { Tag = p.Name, Checked = true });
                    }
                    root.Expand();
                }
                tree.EndUpdate();
            }
            finally { suppress = false; }
            RefreshChecks();
        }

        private void RefreshChecks()
        {
            if (IsDisposed || tree.Nodes.Count == 0) return;
            suppress = true;
            try
            {
                var root = tree.Nodes[0];
                bool all = true;
                foreach (TreeNode n in root.Nodes)
                {
                    bool vis = IsVisible((string)n.Tag);
                    if (n.Checked != vis) n.Checked = vis;
                    n.NodeFont = string.Equals(state.IsolatedPart, (string)n.Tag, StringComparison.OrdinalIgnoreCase) ? new System.Drawing.Font(tree.Font, System.Drawing.FontStyle.Bold) : null;
                    all &= vis;
                }
                if (root.Checked != all) root.Checked = all;
            }
            finally { suppress = false; }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            form.VehicleLoaded -= onLoaded;
            state.Changed -= onState;
            base.OnFormClosed(e);
        }
    }
}
