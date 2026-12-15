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
    public partial class EditYbnPanel : ProjectPanel
    {
        public ProjectForm ProjectForm;
        public YbnFile Ybn { get; set; }

        //private bool populatingui = false;
        private bool waschanged = false;

        public EditYbnPanel(ProjectForm projectForm)
        {
            ProjectForm = projectForm;
            InitializeComponent();
        }

        public void SetYbn(YbnFile ybn)
        {
            PanelLinkBar.Update(this, ProjectForm, ybn);
            Ybn = ybn;
            Tag = ybn;
            UpdateFormTitle();
            UpdateUI();
            waschanged = ybn?.HasChanged ?? false;
        }

        public void UpdateFormTitleYbnChanged()
        {
            bool changed = Ybn?.HasChanged ?? false;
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
            string fn = Ybn?.RpfFileEntry?.Name ?? Ybn?.Name;
            if (string.IsNullOrEmpty(fn)) fn = "untitled.ybn";
            Text = fn + ((Ybn?.HasChanged??false) ? "*" : "");
        }


        private TextBox infoBox;

        public void UpdateUI()
        {
            //the panel has no editable fields; show a summary of the file (it used to be a blank page)
            if (infoBox == null)
            {
                infoBox = new TextBox
                {
                    Multiline = true,
                    ReadOnly = true,
                    Dock = DockStyle.Fill,
                    ScrollBars = ScrollBars.Vertical,
                    BorderStyle = BorderStyle.None,
                    Font = new Font("Consolas", 9f),
                    TabStop = false,
                };
                Controls.Add(infoBox);
            }

            var root = Ybn?.Bounds;
            if (root == null)
            {
                infoBox.Text = string.Empty;
                return;
            }

            int children = 0, geoms = 0, verts = 0, polys = 0;
            var polytypes = new SortedDictionary<string, int>();
            var mats = new Dictionary<string, int>();
            var list = new List<Bounds>();
            var composite = root as BoundComposite;
            if ((composite != null) && (composite.Children?.data_items != null))
            {
                list.AddRange(composite.Children.data_items.Where(c => c != null));
            }
            else list.Add(root);
            children = list.Count;
            foreach (var c in list)
            {
                var g = c as BoundGeometry;
                if (g == null) continue;
                geoms++;
                verts += g.Vertices?.Length ?? 0;
                if (g.Polygons == null) continue;
                foreach (var poly in g.Polygons)
                {
                    if (poly == null) continue;
                    polys++;
                    var pt = poly.Type.ToString();
                    int n; polytypes.TryGetValue(pt, out n); polytypes[pt] = n + 1;
                    var mt = poly.Material.Type;
                    var mn = mt.ToString();
                    if (string.IsNullOrEmpty(mn)) mn = "type " + mt.Index; //names come from the game files (not loaded yet)
                    mats.TryGetValue(mn, out n); mats[mn] = n + 1;
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine("File:           " + (Ybn.RpfFileEntry?.Path ?? Ybn.FilePath ?? Ybn.Name ?? "(unsaved)"));
            sb.AppendLine("Root bound:     " + root.Type);
            sb.AppendLine("Changed:        " + (Ybn.HasChanged ? "yes" : "no"));
            sb.AppendLine();
            sb.AppendLine("Box min:        " + FloatUtil.GetVector3String(root.BoxMin));
            sb.AppendLine("Box max:        " + FloatUtil.GetVector3String(root.BoxMax));
            sb.AppendLine("Box center:     " + FloatUtil.GetVector3String(root.BoxCenter));
            sb.AppendLine("Sphere center:  " + FloatUtil.GetVector3String(root.SphereCenter));
            sb.AppendLine("Sphere radius:  " + FloatUtil.ToString(root.SphereRadius));
            sb.AppendLine("Margin:         " + FloatUtil.ToString(root.Margin));
            sb.AppendLine("Volume:         " + FloatUtil.ToString(root.Volume));
            sb.AppendLine();
            sb.AppendLine("Child bounds:   " + children + " (" + geoms + " geometry)");
            sb.AppendLine("Vertices:       " + verts);
            sb.AppendLine("Polygons:       " + polys);
            foreach (var kv in polytypes) sb.AppendLine("  " + kv.Key.PadRight(12) + kv.Value);
            if (mats.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Materials used: " + mats.Count);
                foreach (var kv in mats.OrderByDescending(m => m.Value)) sb.AppendLine("  " + kv.Key.PadRight(28) + kv.Value);
            }
            sb.AppendLine();
            sb.AppendLine("Select a bound, polygon or vertex in the project explorer to edit it.");
            infoBox.Text = sb.ToString();
            infoBox.Select(0, 0);
        }

    }
}
