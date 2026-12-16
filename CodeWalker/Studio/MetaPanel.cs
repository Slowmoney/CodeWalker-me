using System;
using System.Drawing;
using System.Windows.Forms;
using CodeWalker.World;

namespace CodeWalker.Studio
{
    /// <summary>Read-only text of the meta records behind the current vehicle and the chosen mods. Selectable and copyable, not editable.</summary>
    public class MetaPanel : StudioPanel
    {
        private readonly StudioForm form;
        private readonly TextBox box = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font(FontFamily.GenericMonospace, 9f), BackColor = SystemColors.Window };
        private readonly Action<Vehicle> onLoaded;
        private readonly Action onApplied;

        public MetaPanel(StudioForm form) : base("meta", "Meta")
        {
            this.form = form;
            Controls.Add(box);
            onLoaded = v => Later();
            onApplied = () => Later();
            form.VehicleLoaded += onLoaded;
            form.ModsApplied += onApplied;
            HandleCreated += (s, e) => Rebuild();
            Rebuild();
        }

        public new string Text { get { return box.Text; } }

        private void Later()
        {
            form.PostUi(Rebuild);
        }

        public void Rebuild()
        {
            if (IsDisposed) return;
            box.Text = VehicleMetaText.Build(form.CurrentVehicle, form.Mods.Current, form.Mods.HiddenStockParts).Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            form.VehicleLoaded -= onLoaded;
            form.ModsApplied -= onApplied;
            base.OnFormClosed(e);
        }
    }
}
