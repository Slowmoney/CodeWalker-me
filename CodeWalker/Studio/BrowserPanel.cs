using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace CodeWalker.Studio
{
    /// <summary>
    /// The vehicle browser: search box, class filter and a list with a thumbnail slot per row. Filtering runs on the data loop; the UI only
    /// swaps in the finished list. Choosing a row calls <c>onSelect(modelName)</c>.
    /// </summary>
    public class BrowserPanel : StudioPanel
    {
        private readonly VehicleCatalog catalog;
        private readonly DataLoop loop;
        private readonly Action<string> onSelect;
        private readonly TextBox searchBox = new TextBox { Dock = DockStyle.Fill };
        private readonly ComboBox classBox = new ComboBox { Dock = DockStyle.Right, Width = 130, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 48, IntegralHeight = false, BorderStyle = BorderStyle.None };
        private readonly Label info = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = SystemColors.GrayText };
        private readonly System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer { Interval = 150 };
        private List<VehicleEntry> visible = new List<VehicleEntry>();
        private int filterSeq;
        private bool suppress;
        private volatile bool closed;
        private double lastFilterMs;
        private readonly Action catalogUpdated;
        private const string AllClasses = "(все классы)";

        /// <summary>
        /// Gives a row its picture, or null (a grey placeholder is drawn). It is called only for rows on screen, and must not block: a provider
        /// that has no picture yet should queue the work and return null, then <see cref="InvalidateRows"/> is called when it is ready.
        /// </summary>
        public Func<string, Image> ThumbnailProvider { get; set; }

        /// <summary>Redraws the list (a picture arrived).</summary>
        public void InvalidateRows() { if (!closed && !IsDisposed) list.Invalidate(); }

        public BrowserPanel(VehicleCatalog catalog, DataLoop loop, Action<string> onSelect) : base("browser", "Vehicles")
        {
            this.catalog = catalog;
            this.loop = loop;
            this.onSelect = onSelect;

            var top = new Panel { Dock = DockStyle.Top, Height = 26, Padding = new Padding(2) };
            top.Controls.Add(searchBox);
            top.Controls.Add(classBox);
            classBox.Items.Add(AllClasses);
            classBox.SelectedIndex = 0;

            Controls.Add(list);
            Controls.Add(info);
            Controls.Add(top);
            info.BringToFront();
            list.BringToFront();

            searchBox.TextChanged += (s, e) => { debounce.Stop(); debounce.Start(); };
            debounce.Tick += (s, e) => { debounce.Stop(); ApplyFilter(); };
            classBox.SelectedIndexChanged += (s, e) => ApplyFilter();
            list.DrawItem += DrawRow;
            list.SelectedIndexChanged += (s, e) =>
            {
                if (suppress || list.SelectedIndex < 0 || list.SelectedIndex >= visible.Count) return;
                if (onSelect != null) onSelect(visible[list.SelectedIndex].Name);
            };

            catalogUpdated = () => { if (!closed && IsHandleCreated) BeginInvoke(new Action(() => { RebuildClasses(); ApplyFilter(); })); };
            catalog.Updated += catalogUpdated;
            ShowInfo(catalog.Ready ? "" : "Загрузка списка машин…");
            HandleCreated += (s, e) => { if (catalog.Ready) { RebuildClasses(); ApplyFilter(); } };
        }

        //------------------------------------------------------------------ state

        public int VisibleCount { get { return visible.Count; } }

        /// <summary>Puts the keyboard in the search box.</summary>
        public void FocusSearch() { searchBox.Select(); searchBox.Focus(); }
        public string StatusMessage { get { return info.Visible ? info.Text : ""; } }
        public double LastFilterMs { get { return lastFilterMs; } }
        public string SelectedName { get { var i = list.SelectedIndex; return (i >= 0 && i < visible.Count) ? visible[i].Name : null; } }

        public string SearchText { get { return searchBox.Text; } set { searchBox.Text = value ?? ""; } }

        /// <summary>A vehicle class such as "VC_SPORT", or null for all.</summary>
        public string ClassFilter
        {
            get { return (classBox.SelectedIndex <= 0) ? null : (string)classBox.SelectedItem; }
            set
            {
                int i = string.IsNullOrEmpty(value) ? 0 : classBox.Items.IndexOf(value);
                classBox.SelectedIndex = Math.Max(0, i);
            }
        }

        public void SelectIndex(int index)
        {
            if (index >= 0 && index < list.Items.Count) list.SelectedIndex = index;
        }

        //------------------------------------------------------------------ filtering

        private void RebuildClasses()
        {
            var keep = ClassFilter;
            var classes = catalog.Entries.Select(e => e.VehicleClass).Where(c => !string.IsNullOrEmpty(c)).Distinct().OrderBy(c => c).ToList();
            suppress = true;
            try
            {
                classBox.Items.Clear();
                classBox.Items.Add(AllClasses);
                foreach (var c in classes) classBox.Items.Add(c);
                classBox.SelectedIndex = Math.Max(0, string.IsNullOrEmpty(keep) ? 0 : classBox.Items.IndexOf(keep));
            }
            finally { suppress = false; }
        }

        private void ApplyFilter()
        {
            if (closed) return;
            if (!catalog.Ready) { ShowInfo("Загрузка списка машин…"); return; }
            int seq = Interlocked.Increment(ref filterSeq);
            string text = searchBox.Text;
            string cls = ClassFilter;
            loop.Partition("studio-browser").Query(() =>
            {
                var sw = Stopwatch.StartNew();
                var rows = VehicleCatalog.Filter(catalog.Entries, text, cls).ToList();
                lastFilterMs = sw.Elapsed.TotalMilliseconds;
                return rows;
            }, "studio-browser-filter").ContinueWith(t =>
            {
                if (t.IsFaulted || closed || !IsHandleCreated) return;
                var rows = t.Result;
                try { BeginInvoke(new Action(() => { if (seq == filterSeq && !closed) ShowRows(rows); })); } catch { }
            });
        }

        private void ShowRows(List<VehicleEntry> rows)
        {
            var keep = SelectedName;
            suppress = true;
            try
            {
                visible = rows;
                list.BeginUpdate();
                list.Items.Clear();
                list.Items.AddRange(rows.Cast<object>().ToArray());
                if (keep != null)
                {
                    int i = rows.FindIndex(r => r.Name == keep);
                    if (i >= 0) list.SelectedIndex = i;
                }
                list.EndUpdate();
            }
            finally { suppress = false; }
            ShowInfo(rows.Count == 0 ? "Ничего не найдено" : "");
        }

        private void ShowInfo(string text)
        {
            info.Text = text;
            info.Visible = text.Length > 0;
            list.Visible = text.Length == 0;
        }

        //------------------------------------------------------------------ drawing

        private void DrawRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= visible.Count) return;
            var v = visible[e.Index];
            e.DrawBackground();
            var g = e.Graphics;
            if (e.Index == list.TopIndex) PrefetchVisible();
            var thumb = new Rectangle(e.Bounds.X + 4, e.Bounds.Y + 4, 64, e.Bounds.Height - 8);
            Image img = Thumb(v.Name);
            if (img != null) g.DrawImage(img, thumb);
            else using (var b = new SolidBrush(Color.FromArgb(235, 235, 238))) g.FillRectangle(b, thumb);

            var fore = ((e.State & DrawItemState.Selected) != 0) ? SystemBrushes.HighlightText : SystemBrushes.ControlText;
            var sub = ((e.State & DrawItemState.Selected) != 0) ? SystemBrushes.HighlightText : SystemBrushes.GrayText;
            using (var bold = new Font(e.Font, FontStyle.Bold))
            {
                g.DrawString(string.IsNullOrEmpty(v.DisplayName) ? v.Name : v.DisplayName, bold, fore, e.Bounds.X + 74, e.Bounds.Y + 6);
            }
            g.DrawString((string.IsNullOrEmpty(v.Make) ? "" : v.Make + " · ") + v.Name, e.Font, sub, e.Bounds.X + 74, e.Bounds.Y + 26);
            e.DrawFocusRectangle();
        }

        private Image Thumb(string name)
        {
            try { return ThumbnailProvider?.Invoke(name); } catch { return null; }
        }

        /// <summary>Asks for the pictures of all rows on screen, bottom first: the provider works newest-first, so the top row ends up first.</summary>
        private void PrefetchVisible()
        {
            if (ThumbnailProvider == null) return;
            int first = list.TopIndex;
            int last = Math.Min(visible.Count - 1, first + list.ClientSize.Height / Math.Max(1, list.ItemHeight));
            for (int i = last; i >= first; i--) Thumb(visible[i].Name);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closed = true;
            debounce.Stop();
            catalog.Updated -= catalogUpdated;
            base.OnFormClosed(e);
        }
    }
}
