using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace CodeWalker.Studio
{
    /// <summary>The game's wheel models grouped by wheel type, plus "Stock". Choosing one writes StudioState.WheelIndex (position in the flattened list).</summary>
    public class WheelsPanel : StudioPanel
    {
        private readonly StudioForm form;
        private readonly StudioState state;
        private readonly TreeView tree = new TreeView { Dock = DockStyle.Fill, HideSelection = false };
        private readonly Label note = new Label { Dock = DockStyle.Bottom, Height = 34, ForeColor = System.Drawing.SystemColors.GrayText, Text = "Размер колеса подгоняется приближённо: показывается модель из игры на месте стоковых колёс." };
        private readonly System.Windows.Forms.Timer waitForCache = new System.Windows.Forms.Timer { Interval = 400 };
        private readonly Action<StudioState, string> onState;
        private readonly Dictionary<int, TreeNode> nodes = new Dictionary<int, TreeNode>();
        private TreeNode stockNode;
        private bool suppress;
        private int entryCount, typeCount;

        public WheelsPanel(StudioForm form) : base("wheels", "Wheels")
        {
            this.form = form;
            state = form.State;
            Controls.Add(tree);
            Controls.Add(note);
            tree.BringToFront();
            tree.AfterSelect += (s, e) =>
            {
                if (suppress) return;
                if (e.Node == stockNode) state.WheelIndex = null;
                else if (e.Node.Tag is int) state.WheelIndex = (int)e.Node.Tag;
            };
            onState = (st, name) => { if (name == "WheelIndex") form.PostUi(RefreshSelection); };
            state.Changed += onState;
            waitForCache.Tick += (s, e) => { if (form.Wheels.Count > 0) { waitForCache.Stop(); Build(); } };
            waitForCache.Start();
            Build();
        }

        public int EntryCount { get { return entryCount; } }
        public int TypeCount { get { return typeCount; } }

        /// <summary>Picks a wheel by its position in the flattened list; null = stock.</summary>
        public void SelectFlat(int? flat)
        {
            state.WheelIndex = flat;
            RefreshSelection();
        }

        private void Build()
        {
            var wheels = form.Wheels;
            suppress = true;
            try
            {
                tree.BeginUpdate();
                tree.Nodes.Clear();
                nodes.Clear();
                stockNode = tree.Nodes.Add("Stock");
                entryCount = 0; typeCount = 0;
                foreach (var group in wheels.GroupBy(w => w.Type))
                {
                    var typeNode = tree.Nodes.Add(group.First().TypeName + " (" + group.Count() + ")");
                    typeCount++;
                    foreach (var w in group)
                    {
                        var n = typeNode.Nodes.Add(w.ToString());
                        n.Tag = w.Flat;
                        nodes[w.Flat] = n;
                        entryCount++;
                    }
                }
                tree.EndUpdate();
            }
            finally { suppress = false; }
            RefreshSelection();
        }

        private void RefreshSelection()
        {
            if (IsDisposed || stockNode == null) return;
            suppress = true;
            try
            {
                var want = state.WheelIndex;
                TreeNode node;
                if (want.HasValue && nodes.TryGetValue(want.Value, out node)) { tree.SelectedNode = node; node.EnsureVisible(); }
                else tree.SelectedNode = stockNode;
            }
            finally { suppress = false; }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            waitForCache.Stop();
            state.Changed -= onState;
            base.OnFormClosed(e);
        }
    }
}
