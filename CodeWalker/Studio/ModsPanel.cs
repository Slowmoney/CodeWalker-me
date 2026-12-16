using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using CodeWalker.World;

namespace CodeWalker.Studio
{
    /// <summary>
    /// Mod shop: one group per slot of the vehicle's kit, "Stock" first, then the options. A click only writes StudioState; the form
    /// applies it to the renderer. Also lists the stock parts the chosen options take off, and the problems found while resolving the kit.
    /// </summary>
    public class ModsPanel : StudioPanel
    {
        private class Item
        {
            public int Index;      // -1 = stock
            public string Text;
            public override string ToString() { return Text; }
        }

        private readonly StudioForm form;
        private readonly StudioState state;
        private readonly FlowLayoutPanel slots = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        private readonly Label empty = new Label { Dock = DockStyle.Top, Height = 40, ForeColor = SystemColors.GrayText, Padding = new Padding(6) };
        private readonly CheckBox hideStock = new CheckBox { Text = "Скрыть кузов целиком", AutoSize = true, Margin = new Padding(6, 4, 0, 0) };
        private readonly Button reset = new Button { Text = "Сбросить", AutoSize = true };
        private readonly ListBox hiddenList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        private readonly GroupBox hiddenBox = new GroupBox { Text = "Скрытые стоковые части", Dock = DockStyle.Bottom, Height = 90 };
        private readonly Button warnToggle = new Button { Text = "Предупреждения", Dock = DockStyle.Bottom, FlatStyle = FlatStyle.Flat, Height = 24, TextAlign = ContentAlignment.MiddleLeft };
        private readonly ListBox warnList = new ListBox { Dock = DockStyle.Bottom, Height = 90, IntegralHeight = false, Visible = false };
        private readonly Dictionary<int, ListBox> lists = new Dictionary<int, ListBox>();
        private readonly List<string> warnings = new List<string>();
        private readonly List<string> hiddenLines = new List<string>();
        private readonly Action<Vehicle> onLoaded;
        private readonly Action onApplied;
        private readonly Action<StudioState, string> onState;
        private bool suppress;

        public ModsPanel(StudioForm form) : base("mods", "Mods")
        {
            this.form = form;
            state = form.State;

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(2) };
            top.Controls.Add(reset);
            top.Controls.Add(hideStock);
            hiddenBox.Controls.Add(hiddenList);

            Controls.Add(slots);
            Controls.Add(warnList);
            Controls.Add(warnToggle);
            Controls.Add(hiddenBox);
            Controls.Add(empty);
            Controls.Add(top);
            slots.BringToFront();

            reset.Click += (s, e) => ResetAll();
            hideStock.CheckedChanged += (s, e) => { if (!suppress) state.HideStockBody = hideStock.Checked; };
            warnToggle.Click += (s, e) => { warnList.Visible = !warnList.Visible; UpdateWarnToggle(); };

            onLoaded = v => form.PostUi(Rebuild);
            onApplied = () => form.PostUi(RefreshApplied);
            onState = (st, name) =>
            {
                if (name == "ModSelection" || name == "HideStockBody") form.PostUi(RefreshSelection);
            };
            form.VehicleLoaded += onLoaded;
            form.ModsApplied += onApplied;
            state.Changed += onState;
            HandleCreated += (s, e) => Rebuild();
            Rebuild();
        }

        //------------------------------------------------------------------ what tests and scripts can read

        public int SlotCount { get { return lists.Count; } }
        public IReadOnlyList<string> WarningLines { get { return warnings; } }
        public IReadOnlyList<string> HiddenStockLines { get { return hiddenLines; } }

        public IList<string> OptionLabels(int slotType)
        {
            ListBox lb;
            return lists.TryGetValue(slotType, out lb) ? lb.Items.Cast<Item>().Select(i => i.Text).ToList() : new List<string>();
        }

        public bool StockFirst(int slotType)
        {
            ListBox lb;
            return lists.TryGetValue(slotType, out lb) && lb.Items.Count > 0 && ((Item)lb.Items[0]).Index < 0;
        }

        /// <summary>Picks an option of a slot (-1 = stock). Same as clicking it in the list.</summary>
        public void SelectOption(int slotType, int optionIndex)
        {
            ListBox lb;
            if (!lists.TryGetValue(slotType, out lb)) return;
            for (int i = 0; i < lb.Items.Count; i++)
                if (((Item)lb.Items[i]).Index == optionIndex) { lb.SelectedIndex = i; return; }
            lb.SelectedIndex = 0;   //no such option: stock
        }

        /// <summary>Puts every slot back to stock and shows the stock body.</summary>
        public void ResetAll()
        {
            state.ModSelection.Clear();
            state.HideStockBody = false;
            state.Touch("ModSelection");
            RefreshSelection();
        }

        //------------------------------------------------------------------ building

        public void Rebuild()
        {
            if (IsDisposed) return;
            var mods = form.Mods.Current;
            slots.SuspendLayout();
            foreach (Control c in slots.Controls) c.Dispose();
            slots.Controls.Clear();
            lists.Clear();
            warnings.Clear();

            if (mods == null || mods.Slots.Count == 0)
            {
                empty.Text = form.CurrentVehicle == null ? "Выберите машину." : "У этой модели нет комплекта модов.";
                empty.Visible = true;
            }
            else
            {
                empty.Visible = false;
                foreach (var slot in mods.Slots) slots.Controls.Add(BuildSlot(slot));
                warnings.AddRange(mods.Warnings);
            }
            slots.ResumeLayout();

            warnList.Items.Clear();
            foreach (var w in warnings) warnList.Items.Add(w);
            warnToggle.Visible = warnings.Count > 0;
            warnList.Visible = warnList.Visible && warnings.Count > 0;
            UpdateWarnToggle();
            RefreshSelection();
            RefreshApplied();
        }

        private Control BuildSlot(VehicleModSlot slot)
        {
            var items = new List<Item> { new Item { Index = -1, Text = "Stock" } };
            foreach (var o in slot.Options.Where(o => !o.IsStock))
                items.Add(new Item { Index = o.Index, Text = (string.IsNullOrEmpty(o.Label) ? o.ModelName : o.Label) + (o.Drawable == null ? "  (нет модели)" : "") });

            var lb = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Height = Math.Min(items.Count, 6) * 16 + 6 };
            lb.Items.AddRange(items.Cast<object>().ToArray());
            lb.SelectedIndex = 0;
            int type = (int)slot.Type;
            lb.SelectedIndexChanged += (s, e) =>
            {
                if (suppress || lb.SelectedIndex < 0) return;
                var it = (Item)lb.SelectedItem;
                if (it.Index < 0) state.ModSelection.Remove(type); else state.ModSelection[type] = it.Index;
                state.Touch("ModSelection");
            };
            lists[type] = lb;

            var box = new GroupBox { Text = slot.Name + "  (" + (items.Count - 1) + ")", Width = 300, Height = lb.Height + 24, Padding = new Padding(4, 2, 4, 4) };
            box.Controls.Add(lb);
            return box;
        }

        //------------------------------------------------------------------ keeping the display in step

        private void RefreshSelection()
        {
            if (IsDisposed) return;
            suppress = true;
            try
            {
                foreach (var kv in lists)
                {
                    int idx;
                    int want = state.ModSelection.TryGetValue(kv.Key, out idx) ? idx : -1;
                    var lb = kv.Value;
                    int pos = 0;
                    for (int i = 0; i < lb.Items.Count; i++) if (((Item)lb.Items[i]).Index == want) { pos = i; break; }
                    if (lb.SelectedIndex != pos) lb.SelectedIndex = pos;
                }
                if (hideStock.Checked != state.HideStockBody) hideStock.Checked = state.HideStockBody;
            }
            finally { suppress = false; }
        }

        private void RefreshApplied()
        {
            if (IsDisposed) return;
            hiddenLines.Clear();
            hiddenLines.AddRange(form.Mods.HiddenStockParts.Select(n => n + VehicleParts.StockPartNote(form.CurrentVehicle, n)));
            hiddenList.Items.Clear();
            foreach (var l in hiddenLines) hiddenList.Items.Add(l);
        }

        private void UpdateWarnToggle()
        {
            warnToggle.Text = (warnList.Visible ? "▾ " : "▸ ") + "Предупреждения (" + warnings.Count + ")";
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            form.VehicleLoaded -= onLoaded;
            form.ModsApplied -= onApplied;
            state.Changed -= onState;
            base.OnFormClosed(e);
        }
    }
}
