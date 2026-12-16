using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace CodeWalker.Project.Panels
{
    /// <summary>
    /// A strip of buttons along the bottom of a project panel with cross references for whatever the panel is showing:
    /// "Show in RPF explorer" (where the file lives in the game archives), "Go to YBN / ymap / ytyp..." (select it in the
    /// project explorer), "Go to archetype", "Open model" and so on. A panel only has to call
    /// <c>PanelLinkBar.Update(this, ProjectForm, item)</c> when its item changes.
    /// </summary>
    public class PanelLinkBar : FlowLayoutPanel
    {
        private PanelLinkBar()
        {
            Dock = DockStyle.Bottom;
            Height = 30;
            AutoSize = false;
            FlowDirection = FlowDirection.LeftToRight;
            WrapContents = true;
            Padding = new Padding(4, 2, 4, 2);
        }

        /// <summary>Shows the cross reference buttons of <paramref name="item"/> in the panel (creating the bar the first time)</summary>
        public static void Update(Control panel, ProjectForm pf, object item)
        {
            if ((panel == null) || (pf == null)) return;
            var bar = panel.Controls.OfType<PanelLinkBar>().FirstOrDefault();
            if (bar == null)
            {
                bar = new PanelLinkBar();
                panel.Controls.Add(bar);
                bar.SendToBack(); //docked controls are laid out back to front: this one takes its strip first, the rest fills what's left
            }
            bar.SetItem(pf, item);
        }

        private void SetItem(ProjectForm pf, object item)
        {
            SuspendLayout();
            foreach (Control c in Controls) c.Dispose();
            Controls.Clear();
            if (item != null)
            {
                foreach (var link in ProjectLinks.GetLinks(pf, item))
                {
                    var l = link;
                    var btn = new Button
                    {
                        Text = l.Text,
                        AutoSize = true,
                        AutoSizeMode = AutoSizeMode.GrowAndShrink,
                        Height = 24,
                        UseVisualStyleBackColor = true,
                        Margin = new Padding(0, 0, 4, 0),
                    };
                    btn.Click += (s, e) => { try { l.Action(); } catch (Exception ex) { MessageBox.Show(ex.Message); } };
                    Controls.Add(btn);
                }
            }
            Visible = (Controls.Count > 0);
            ResumeLayout();
        }
    }

    public class ProjectLink
    {
        public string Text;
        public Action Action;
    }

    public static class ProjectLinks
    {
        private static readonly string[] OwnerProps = { "Ymap", "Ynd", "Ynv", "Ytyp" };

        /// <summary>The file an item of the project belongs to (the item itself when it is a file)</summary>
        public static GameFile GetOwnerFile(object item)
        {
            if (item == null) return null;
            if ((item is YmapFile) || (item is YtypFile) || (item is YbnFile) || (item is YndFile) || (item is YnvFile)) return (GameFile)item;
            var b = item as Bounds;
            if (b != null) return b.GetRootFile();
            var poly = item as BoundPolygon;
            if (poly != null) return poly.Owner?.GetRootFile();
            var vert = item as BoundVertex;
            if (vert != null) return vert.Owner?.GetRootFile();

            var ent = item as MCEntityDef;
            if (ent != null) return ent.OwnerMlo?.Ytyp;

            //ymap / ytyp / ynd / ynv items all point back to their file with a property of that name
            var type = item.GetType();
            foreach (var pn in OwnerProps)
            {
                var pi = type.GetProperty(pn, BindingFlags.Public | BindingFlags.Instance);
                if ((pi != null) && typeof(GameFile).IsAssignableFrom(pi.PropertyType) && (pi.GetIndexParameters().Length == 0))
                {
                    var f = pi.GetValue(item, null) as GameFile;
                    if (f != null) return f;
                }
            }
            var ownerMlo = type.GetProperty("OwnerMlo", BindingFlags.Public | BindingFlags.Instance)?.GetValue(item, null) as MloArchetype;
            return ownerMlo?.Ytyp;
        }

        private static string FileTypeText(GameFile f)
        {
            if (f is YbnFile) return "YBN";
            if (f is YmapFile) return "ymap";
            if (f is YtypFile) return "ytyp";
            if (f is YndFile) return "ynd";
            if (f is YnvFile) return "ynv";
            if (f is YdrFile) return "YDR";
            if (f is YftFile) return "YFT";
            if (f is YddFile) return "YDD";
            return "file";
        }

        private static Archetype GetArchetype(ProjectForm pf, object item)
        {
            var a = item as Archetype;
            if (a != null) return a;
            var e = item as YmapEntityDef;
            if (e != null) return e.Archetype;
            var m = item as MCEntityDef;
            if ((m != null) && (pf.GameFileCache != null) && pf.GameFileCache.IsInited)
            {
                return pf.GameFileCache.GetArchetype(m._Data.archetypeName.Hash);
            }
            return null;
        }

        public static List<ProjectLink> GetLinks(ProjectForm pf, object item)
        {
            var links = new List<ProjectLink>();
            var file = GetOwnerFile(item);

            //where a bound lives decides what "go to" means for it (the ybn, or the ydr / yft it is embedded in)
            var bounds = (item as Bounds) ?? (item as BoundPolygon)?.Owner ?? (item as BoundVertex)?.Owner;
            if ((bounds != null) && (file != null) && !(file is YbnFile))
            {
                links.Add(new ProjectLink { Text = "Open " + FileTypeText(file) + " model", Action = () => pf.GoToCollisionOwner(bounds) });
            }

            //project explorer: the file the item is in
            if ((file != null) && (file != item) && IsInProject(pf, file))
            {
                var f = file;
                links.Add(new ProjectLink { Text = "Go to " + FileTypeText(f), Action = () => pf.GoToFile(f) });
            }
            else if ((file is YbnFile) && (file != item)) //a ybn from the game files: adds it to the project, then goes there
            {
                var f = (YbnFile)file;
                links.Add(new ProjectLink { Text = "Go to YBN", Action = () => pf.GoToYbn(f) });
            }

            //the archetype of an entity, and its model
            var arch = GetArchetype(pf, item);
            if (arch != null)
            {
                var ytyp = arch.Ytyp;
                if (!(item is Archetype))
                {
                    if ((ytyp != null) && IsInProject(pf, ytyp))
                        links.Add(new ProjectLink { Text = "Go to archetype", Action = () => pf.GoToArchetype(arch) });
                    else if (ytyp != null)
                        links.Add(new ProjectLink { Text = "Show archetype's ytyp in RPF", Action = () => pf.ShowInRpfExplorer(ytyp) });
                }
                links.Add(new ProjectLink { Text = "Open model", Action = () => pf.OpenArchetypeModel(arch) });
                links.Add(new ProjectLink { Text = "Textures", Action = () => pf.ShowTexturesPanel(arch, true) });
            }

            //the archive the file comes from
            if (file != null)
            {
                var f = file;
                if (!string.IsNullOrEmpty(f.RpfFileEntry?.Path))
                    links.Add(new ProjectLink { Text = "Show in RPF explorer", Action = () => pf.ShowInRpfExplorer(f) });
                else if (!string.IsNullOrEmpty(f.FilePath) && File.Exists(f.FilePath))
                    links.Add(new ProjectLink { Text = "Show in folder", Action = () => pf.ShowInRpfExplorer(f) });
            }
            return links;
        }

        private static bool IsInProject(ProjectForm pf, GameFile f)
        {
            var pe = pf.ProjectExplorer;
            if ((pe == null) || pe.IsDisposed) return false;
            return pe.IsFileInProject(f); //the project's own list (the tree only has what was opened)
        }
    }
}
