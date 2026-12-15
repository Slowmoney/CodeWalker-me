using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CodeWalker.Project.Panels
{
    public partial class EditYtypPanel : ProjectPanel
    {
        public ProjectForm ProjectForm;
        public YtypFile Ytyp { get; set; }

        //private bool populatingui = false;
        private bool waschanged = false;

        public EditYtypPanel(ProjectForm projectForm)
        {
            ProjectForm = projectForm;
            InitializeComponent();
        }

        public void SetYtyp(YtypFile ytyp)
        {
            PanelLinkBar.Update(this, ProjectForm, ytyp);
            Ytyp = ytyp;
            Tag = ytyp;
            UpdateFormTitle();
            UpdateYtypUI();
            waschanged = ytyp?.HasChanged ?? false;
        }

        public void UpdateFormTitleYtypChanged()
        {
            bool changed = Ytyp.HasChanged;
            if (!waschanged && changed)
            {
                UpdateFormTitle();
                waschanged = true;
            }
            else if (waschanged && !changed)
            {
                UpdateFormTitle();
                waschanged = false;
            }
        }
        private void UpdateFormTitle()
        {
            string fn = Ytyp.RpfFileEntry?.Name ?? Ytyp.Name;
            if (string.IsNullOrEmpty(fn)) fn = "untitled.ytyp";
            Text = fn + (Ytyp.HasChanged ? "*" : "");
        }


        private TextBox nameBox;
        private TextBox depsBox;
        private TextBox infoBox;
        private ExtensionsEditorControl extEditor;
        private bool populatingui;

        private void BuildUI()
        {
            //the panel has no designer controls: build the CMapTypes fields in code
            var top = new Panel { Dock = DockStyle.Top, Height = 215 };

            top.Controls.Add(new Label { Text = "Name:", Location = new Point(8, 11), AutoSize = true });
            nameBox = new TextBox { Location = new Point(90, 8), Width = 260 };
            nameBox.TextChanged += NameBox_TextChanged;
            top.Controls.Add(nameBox);

            top.Controls.Add(new Label { Text = "Dependencies:", Location = new Point(8, 37), AutoSize = true });
            top.Controls.Add(new Label { Text = "(other ytyp, one per line)", Location = new Point(8, 52), AutoSize = true, ForeColor = SystemColors.GrayText });
            depsBox = new TextBox { Location = new Point(90, 34), Size = new Size(260, 70), Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
            depsBox.TextChanged += DepsBox_TextChanged;
            top.Controls.Add(depsBox);

            infoBox = new TextBox
            {
                Location = new Point(8, 112),
                Size = new Size(560, 100),
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = SystemColors.Control,
                Font = new Font("Consolas", 9f),
            };
            top.Controls.Add(infoBox);

            //the extensions that belong to the whole ytyp file (as opposed to a single archetype)
            extEditor = new ExtensionsEditorControl { Dock = DockStyle.Fill, SyncRoot = ProjectForm.ProjectSyncRoot };
            extEditor.GetExtensions = () => Ytyp?.Extensions;
            extEditor.SetExtensions = (exts) => { if (Ytyp != null) Ytyp.Extensions = exts; };
            extEditor.Changed = () => YtypEdited();
            var extGroup = new GroupBox { Text = "Extensions", Dock = DockStyle.Fill };
            extGroup.Controls.Add(extEditor);

            Controls.Add(extGroup); //the fill control goes first, then the ones docked to the edges
            Controls.Add(top);
        }

        private void YtypEdited()
        {
            ProjectForm.SetYtypHasChanged(true);
            UpdateFormTitleYtypChanged();
        }

        //text -> hash: a name is hashed, "hash_XXXXXXXX" / "0xXXXXXXXX" / a plain number is already a hash
        private static uint ParseHash(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return 0;
            uint h;
            if (text.StartsWith("hash_", StringComparison.OrdinalIgnoreCase) && uint.TryParse(text.Substring(5), System.Globalization.NumberStyles.HexNumber, null, out h)) return h;
            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && uint.TryParse(text.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out h)) return h;
            if (uint.TryParse(text, out h)) return h;
            JenkIndex.Ensure(text);
            return JenkHash.GenHash(text);
        }

        private void NameBox_TextChanged(object sender, EventArgs e)
        {
            if (populatingui || (Ytyp == null)) return;
            lock (ProjectForm.ProjectSyncRoot)
            {
                uint h = ParseHash(nameBox.Text);
                if (Ytyp.NameHash == h) return;
                Ytyp.NameHash = h;
                var mt = Ytyp._CMapTypes; mt.name = new MetaHash(h); Ytyp._CMapTypes = mt;
            }
            YtypEdited();
        }

        private void DepsBox_TextChanged(object sender, EventArgs e)
        {
            if (populatingui || (Ytyp == null)) return;
            var list = new List<MetaHash>();
            foreach (var line in depsBox.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Trim().Length == 0) continue;
                list.Add(new MetaHash(ParseHash(line)));
            }
            lock (ProjectForm.ProjectSyncRoot)
            {
                Ytyp.Dependencies = (list.Count > 0) ? list.ToArray() : null;
            }
            YtypEdited();
        }

        public void UpdateYtypUI()
        {
            if (nameBox == null) BuildUI();

            var y = Ytyp;
            populatingui = true;
            if (y == null)
            {
                nameBox.Text = ""; depsBox.Text = ""; infoBox.Text = "";
                populatingui = false;
                extEditor.Bind(null);
                return;
            }

            nameBox.Text = new MetaHash(y.NameHash).ToCleanString();
            depsBox.Text = (y.Dependencies != null) ? string.Join("\r\n", y.Dependencies.Select(d => d.ToCleanString())) : "";

            var sb = new StringBuilder();
            sb.AppendLine("File:         " + (y.RpfFileEntry?.Path ?? y.Name ?? "(unsaved)"));
            var archs = y.AllArchetypes;
            if (archs != null)
            {
                int mlo = 0, time = 0, extcount = 0;
                foreach (var a in archs)
                {
                    if (a is MloArchetype) mlo++;
                    else if (a is TimeArchetype) time++;
                    extcount += a.Extensions?.Length ?? 0;
                }
                sb.AppendLine("Archetypes:   " + archs.Length + " (" + mlo + " MLO, " + time + " time, " + (archs.Length - mlo - time) + " base)");
                sb.AppendLine("Archetype extensions: " + extcount);
            }
            sb.AppendLine("Composite entity types: " + (y.CompositeEntityTypes?.Length ?? 0) + " (kept as is)");
            sb.AppendLine("Changed:      " + (y.HasChanged ? "yes" : "no"));
            sb.AppendLine("Select an archetype in the project explorer to edit it (incl. its extensions).");
            infoBox.Text = sb.ToString();
            populatingui = false;

            extEditor.Bind(y);
        }
    }
}
