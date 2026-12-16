using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using CodeWalker.GameFiles;
using CodeWalker.World;

namespace CodeWalker.Studio
{
    public class ColorCombo { public byte[] Indices; }

    /// <summary>
    /// Colour combinations (carvariations) and livery names (the vehicle's mod kit) of the current vehicle. A combination sets the
    /// paint ids in StudioState. Liveries are recorded in StudioState but the viewer can't draw them yet, and the panel says so.
    /// A model without carvariations (a bare .yft) shows «нет меты для этой модели» and is disabled.
    /// </summary>
    public class LiveryPanel : StudioPanel
    {
        private readonly StudioForm form;
        private readonly Label status = new Label { Dock = DockStyle.Top, Height = 34, ForeColor = SystemColors.GrayText };
        private readonly Panel content = new Panel { Dock = DockStyle.Fill };
        private readonly ListBox comboList = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 26, IntegralHeight = false };
        private readonly ListBox liveryList = new ListBox { Dock = DockStyle.Bottom, Height = 130, IntegralHeight = false };
        private readonly Label liveryNote = new Label { Dock = DockStyle.Bottom, Height = 30, ForeColor = SystemColors.GrayText, Text = "Ливреи: выбор запоминается, но в превью пока не отображается." };
        //The data is computed whenever a vehicle loads, even if this tab was never shown (its window handle may not exist yet);
        //the controls are filled from it when they can be.
        private volatile List<ColorCombo> combos = new List<ColorCombo>();
        private volatile List<string> liveries = new List<string>();
        private volatile string statusText = "";
        private volatile bool enabled;
        private readonly Action<Vehicle> onLoaded;

        public LiveryPanel(StudioForm form) : base("livery", "Livery")
        {
            this.form = form;
            content.Controls.Add(comboList);
            content.Controls.Add(liveryNote);
            content.Controls.Add(liveryList);
            comboList.BringToFront();
            Controls.Add(content);
            Controls.Add(status);
            comboList.DrawItem += DrawCombo;
            comboList.SelectedIndexChanged += (s, e) => { if (comboList.SelectedIndex >= 0) ApplyCombo(comboList.SelectedIndex); };
            liveryList.SelectedIndexChanged += (s, e) => { if (liveryList.SelectedIndex >= 0) SelectLivery(liveryList.SelectedIndex); };

            onLoaded = v => { Compute(v); if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(SyncUi)); };
            form.VehicleLoaded += onLoaded;
            HandleCreated += (sd, ev) => SyncUi();   //a vehicle may have loaded before this panel had a window handle
            Compute(form.CurrentVehicle);
            SyncUi();
        }

        public IReadOnlyList<ColorCombo> Combos { get { return combos; } }
        public IReadOnlyList<string> LiveryNames { get { return liveries; } }
        public string StatusMessage { get { return statusText; } }
        public bool ContentEnabled { get { return enabled; } }

        public void ApplyCombo(int index)
        {
            if (index < 0 || index >= combos.Count) return;
            var ix = combos[index].Indices;
            var st = form.State;
            Func<int, int?> at = i => (i < ix.Length) ? (int?)ix[i] : null;
            st.PrimaryColorId = at(0);
            st.SecondaryColorId = at(1);
            st.PearlColorId = at(2);
            st.WheelColorId = at(3);
            st.InteriorColorId = at(4);
            st.DashColorId = at(5);
        }

        public void SelectLivery(int index)
        {
            if (index >= 0 && index < liveries.Count) form.State.LiveryIndex = index;
        }

        private void Compute(Vehicle v)
        {
            var newCombos = new List<ColorCombo>();
            var newLiveries = new List<string>();
            CVehicleModelInfoVariation_418053801 vd = null;
            var gfc = form.Gfc;
            string message;
            if (v == null) message = "Выберите машину.";
            else if ((v.InitData == null) || (gfc.CarVariationsDict == null) || !gfc.CarVariationsDict.TryGetValue(v.NameHash, out vd) || (vd == null))
                message = "нет меты для этой модели";
            else
            {
                if (vd.colors != null)
                    foreach (var c in vd.colors)
                        if (c?.indices != null && c.indices.Length > 0) newCombos.Add(new ColorCombo { Indices = c.indices });

                if (vd.kits != null && gfc.VehicleKitsDict != null)
                {
                    foreach (var kh in vd.kits)
                    {
                        CVehicleKit kit;
                        if (!gfc.VehicleKitsDict.TryGetValue(kh, out kit) || kit == null) continue;
                        foreach (var arr in new[] { kit.liveryNames, kit.livery2Names })
                        {
                            if (arr == null) continue;
                            foreach (var h in arr) newLiveries.Add(LabelOf(h, newLiveries.Count));
                        }
                    }
                }
                message = newCombos.Count + " комбинаций цвета, " + newLiveries.Count + " ливрей";
            }
            combos = newCombos;
            liveries = newLiveries;
            statusText = message;
            enabled = newCombos.Count > 0 || newLiveries.Count > 0;
        }

        private void SyncUi()
        {
            if (IsDisposed) return;
            status.Text = statusText;
            content.Enabled = enabled;
            comboList.BeginUpdate(); liveryList.BeginUpdate();
            comboList.Items.Clear(); liveryList.Items.Clear();
            foreach (var c in combos) comboList.Items.Add(c);
            foreach (var l in liveries) liveryList.Items.Add(l);
            comboList.EndUpdate(); liveryList.EndUpdate();
        }

        private string LabelOf(MetaHash h, int n)
        {
            var s = GlobalText.TryGetString(h);
            if (string.IsNullOrEmpty(s) || s == "NULL") s = JenkIndex.TryGetString(h);
            return "Ливрея " + (n + 1) + (string.IsNullOrEmpty(s) ? "" : "  —  " + s);
        }

        private void DrawCombo(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= combos.Count) return;
            e.DrawBackground();
            var pal = form.Palette;
            var ix = combos[e.Index].Indices;
            int x = e.Bounds.X + 30;
            using (var f = new Font(e.Font, FontStyle.Regular))
                e.Graphics.DrawString((e.Index + 1).ToString(), f, SystemBrushes.GrayText, e.Bounds.X + 4, e.Bounds.Y + 5);
            for (int i = 0; i < Math.Min(ix.Length, 6); i++)
            {
                var pc = pal?.ById(ix[i]);
                using (var b = new SolidBrush(pc != null ? pc.Rgb : Color.LightGray))
                    e.Graphics.FillRectangle(b, x, e.Bounds.Y + 3, 28, e.Bounds.Height - 7);
                e.Graphics.DrawRectangle(Pens.Gray, x, e.Bounds.Y + 3, 28, e.Bounds.Height - 7);
                x += 32;
            }
            e.DrawFocusRectangle();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            form.VehicleLoaded -= onLoaded;
            base.OnFormClosed(e);
        }
    }
}
