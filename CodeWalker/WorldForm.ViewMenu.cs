using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CodeWalker
{
    public partial class WorldForm
    {
        //Toolbar drop-down "View options": a list of check items that mirror the check boxes of the Options tabs.
        //Each item toggles its check box (so the existing handlers, settings and the side panel stay in sync) and vice versa.

        private ToolStripDropDownButton ToolbarViewOptionsButton;
        private readonly List<KeyValuePair<ToolStripMenuItem, CheckBox>> viewOptionItems = new List<KeyValuePair<ToolStripMenuItem, CheckBox>>();
        private bool viewOptionsSyncing = false;

        private void InitViewOptionsMenu()
        {
            var btn = new ToolStripDropDownButton();
            btn.Name = "ToolbarViewOptionsButton";
            btn.DisplayStyle = ToolStripItemDisplayStyle.Image;
            btn.Image = CreateViewOptionsIcon();
            btn.ImageTransparentColor = Color.Magenta;
            btn.Text = "View options";
            btn.ToolTipText = "View options: wireframe, ladders, doors, collisions...";
            btn.ShowDropDownArrow = true;
            ToolbarViewOptionsButton = btn;

            //keep the menu open while toggling several items; it closes when the mouse leaves or on Esc / click outside
            btn.DropDown.Closing += (s, e) =>
            {
                if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true;
            };

            AddViewOptionGroup(btn, null, new[]
            {
                new[] { "Wireframe", "WireframeCheckBox" },
                new[] { "Show entities", "RenderEntitiesCheckBox" },
                new[] { "Show grass", "GrassCheckBox" },
                new[] { "Show interiors", "InteriorsCheckBox" },
                new[] { "Show timed entities", "TimedEntitiesCheckBox" },
                new[] { "Show proxies", "ProxiesCheckBox" },
                new[] { "Show water quads", "WaterQuadsCheckBox" },
                new[] { "Show car generators", "CarGeneratorsCheckBox" },
            });
            AddViewOptionGroup(btn, "Object helpers", new[]
            {
                new[] { "Show ladders", "LaddersCheckBox" },
                new[] { "Show doors", "DoorsCheckBox" },
                new[] { "Show light culling planes (magenta: plane, green: lit side, yellow: to the light)", "LightCullPlanesCheckBox" },
                new[] { "Show collision meshes", "CollisionMeshesCheckBox" },
                new[] { "Show skeletons", "SkeletonsCheckBox" },
                new[] { "Show selection bounds", "SelectionBoundsCheckBox" },
            });
            AddViewOptionGroup(btn, "World helpers", new[]
            {
                new[] { "Show paths", "PathsCheckBox" },
                new[] { "Show train paths", "TrainPathsCheckBox" },
                new[] { "Show nav meshes", "NavMeshesCheckBox" },
                new[] { "Show nav mesh links (cyan: link, orange: other cell, red: no neighbour)", "NavMeshLinksCheckBox" },
                new[] { "Show population zones", "PopZonesCheckBox" },
                new[] { "Show audio outer bounds", "AudioOuterBoundsCheckBox" },
            });
            AddViewOptionGroup(btn, "Lighting", new[]
            {
                new[] { "Shadows", "ShadowsCheckBox" },
                new[] { "Skydome", "SkydomeCheckBox" },
                new[] { "HD textures", "HDTexturesCheckBox" },
            });

            //next to the "Select objects" button
            int idx = Toolbar.Items.IndexOf(ToolbarSelectButton);
            Toolbar.Items.Insert(idx >= 0 ? idx + 1 : Toolbar.Items.Count, btn);
        }

        private void AddViewOptionGroup(ToolStripDropDownButton btn, string title, string[][] items)
        {
            if (title != null)
            {
                btn.DropDownItems.Add(new ToolStripSeparator());
                var hdr = new ToolStripLabel(title);
                hdr.Font = new Font(hdr.Font, FontStyle.Bold);
                hdr.ForeColor = SystemColors.GrayText;
                btn.DropDownItems.Add(hdr);
            }
            foreach (var it in items)
            {
                var cb = FindCheckBox(it[1]);
                if (cb == null) continue; //option not present in this build

                var mi = new ToolStripMenuItem(it[0]);
                mi.CheckOnClick = true;
                mi.Checked = cb.Checked;
                mi.CheckedChanged += (s, e) =>
                {
                    if (viewOptionsSyncing) return;
                    viewOptionsSyncing = true;
                    try { cb.Checked = mi.Checked; } finally { viewOptionsSyncing = false; }
                };
                cb.CheckedChanged += (s, e) =>
                {
                    if (viewOptionsSyncing) return;
                    viewOptionsSyncing = true;
                    try { mi.Checked = cb.Checked; } finally { viewOptionsSyncing = false; }
                };
                btn.DropDownItems.Add(mi);
                viewOptionItems.Add(new KeyValuePair<ToolStripMenuItem, CheckBox>(mi, cb));
            }
        }

        private CheckBox FindCheckBox(string name)
        {
            var found = Controls.Find(name, true);
            return (found.Length > 0) ? found[0] as CheckBox : null;
        }

        private static Image CreateViewOptionsIcon()
        {
            //a simple eye: outline, iris and pupil
            var bmp = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(Color.FromArgb(40, 40, 40), 1.4f))
                {
                    g.DrawArc(pen, 1.0f, 3.0f, 14.0f, 10.0f, 200, 140);
                    g.DrawArc(pen, 1.0f, 3.0f, 14.0f, 10.0f, 20, 140);
                }
                using (var br = new SolidBrush(Color.FromArgb(60, 120, 200)))
                    g.FillEllipse(br, 5.0f, 4.5f, 6.0f, 6.0f);
                using (var br = new SolidBrush(Color.FromArgb(20, 20, 20)))
                    g.FillEllipse(br, 6.8f, 6.3f, 2.4f, 2.4f);
            }
            return bmp;
        }
    }
}
