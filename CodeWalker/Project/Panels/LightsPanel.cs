using CodeWalker.GameFiles;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Color = System.Drawing.Color;

namespace CodeWalker.Project.Panels
{
    /// <summary>
    /// The lights of the project's models (ydr / yft) that are placed near the camera, or of the selected entity: what each light is,
    /// its flags and culling plane, and when it is on. Selecting a row selects the light in the world and goes there.
    /// </summary>
    public class LightsPanel : ProjectPanel
    {
        public ProjectForm ProjectForm;

        private static readonly string[] FlagNames =
        {
            "InteriorOnly", "ExteriorOnly", "DontUseInCutscene", "Vehicle", "Fx", "TextureProjection", "CastShadows", "CastStaticGeomShadows",
            "CastDynamicGeomShadows", "CalcFromSun", "EnableBuzzing", "ForceBuzzing", "DrawVolume", "NoSpecular", "BothInteriorAndExterior", "CoronaOnly",
            "NotInReflection", "OnlyInReflection", "UseCullPlane", "UseVolumeOuterColour", "CastHigherResShadows", "CastOnlyLowresShadows", "FarLodLight",
            "DontLightAlpha", "CastShadowsIfPossible", "Cutscene", "MovingLightSource", "UseVehicleTwin", "ForceMediumLodLight", "CoronaOnlyLodLight",
            "DelayRender", "AlreadyTestedForOcclusion",
        };

        private sealed class Row
        {
            public YmapEntityDef Entity;
            public Archetype Archetype;
            public DrawableBase Drawable;
            public LightAttributes Light;
            public int Index;
            public Vector3 World;
            public float Distance;
        }

        private readonly NumericUpDown radiusBox;
        private readonly CheckBox selectedOnly;
        private readonly Button refreshButton;
        private readonly Label statusLabel;
        private readonly ListView list;
        private readonly Timer retryTimer;
        private int retries;
        private int sortColumn = 10;
        private bool sortAscending = true;
        private List<Row> rows = new List<Row>();

        public LightsPanel(ProjectForm projectForm)
        {
            ProjectForm = projectForm;
            Text = "Lights";
            ClientSize = new Size(1000, 380);

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(4, 3, 4, 0), WrapContents = false };
            top.Controls.Add(new Label { Text = "Within", AutoSize = true, Margin = new Padding(3, 7, 0, 0) });
            radiusBox = new NumericUpDown { Minimum = 5, Maximum = 5000, Value = 80, Width = 60 };
            top.Controls.Add(radiusBox);
            top.Controls.Add(new Label { Text = "m of the camera", AutoSize = true, Margin = new Padding(0, 7, 8, 0) });
            selectedOnly = new CheckBox { Text = "Selected entity only", AutoSize = true, Margin = new Padding(3, 6, 8, 0) };
            top.Controls.Add(selectedOnly);
            refreshButton = new Button { Text = "Refresh", AutoSize = true };
            refreshButton.Click += (s, e) => Refresh_();
            top.Controls.Add(refreshButton);

            statusLabel = new Label { Dock = DockStyle.Bottom, Height = 20, Padding = new Padding(6, 3, 6, 0), AutoEllipsis = true, Text = "Press Refresh" };

            list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, GridLines = true, OwnerDraw = false };
            string[] cols = { "Model", "#", "Type", "Colour", "Intensity", "Falloff", "Exponent", "Flags", "Culling plane", "On at (hours)", "Distance", "Fade / shadow fade" };
            int[] widths = { 200, 30, 60, 100, 60, 55, 60, 260, 230, 110, 65, 110 };
            for (int i = 0; i < cols.Length; i++) list.Columns.Add(cols[i], widths[i]);
            list.SelectedIndexChanged += (s, e) => GoToSelected();
            list.ColumnClick += (s, e) =>
            {
                if (e.Column == sortColumn) sortAscending = !sortAscending;
                else { sortColumn = e.Column; sortAscending = true; }
                Fill();
            };

            Controls.Add(list);
            Controls.Add(top);
            Controls.Add(statusLabel);

            retryTimer = new Timer { Interval = 600 };
            retryTimer.Tick += (s, e) =>
            {
                retries++;
                int pending = Collect();
                Fill();
                if ((pending == 0) || (retries > 20)) retryTimer.Stop();
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) retryTimer.Dispose();
            base.Dispose(disposing);
        }

        public void Refresh_()
        {
            retryTimer.Stop();
            retries = 0;
            int pending = Collect();
            Fill();
            if (pending > 0) retryTimer.Start(); //models still loading: ask again
        }

        // ---- collecting -----------------------------------------------------------------------------------------------------

        //returns the number of models that weren't loaded yet
        private int Collect()
        {
            rows = new List<Row>();
            var pf = ProjectForm;
            var world = pf?.WorldForm;
            var proj = pf?.CurrentProjectFile;
            var cache = pf?.GameFileCache;
            if ((world == null) || (proj == null) || (cache == null) || !cache.IsInited) return 0;

            var cam = world.CameraPosition;
            float radius = (float)radiusBox.Value;
            var onlyEnt = selectedOnly.Checked ? world.CurrentMapSelection.EntityDef : null;
            int pending = 0;
            var drawableOf = new Dictionary<Archetype, DrawableBase>();

            foreach (var ymap in proj.YmapFiles)
            {
                var ents = ymap.AllEntities;
                if (ents == null) continue;
                foreach (var ent in ents)
                {
                    if ((ent == null) || (ent.Archetype == null)) continue;
                    if (onlyEnt != null) { if (ent != onlyEnt) continue; }
                    else if ((ent.Position - cam).Length() > radius + 10f) continue;
                    var arch = ent.Archetype;
                    DrawableBase d;
                    if (!drawableOf.TryGetValue(arch, out d))
                    {
                        d = cache.TryGetDrawable(arch);
                        drawableOf[arch] = d;
                        if (d == null) pending++;
                    }
                    var lights = (d != null) ? Rendering.Renderer.GetDrawableLightAttributes(d) : null;
                    if (lights == null) continue;
                    var scale = ent.Scale;
                    if ((scale.X == 0) || (scale.Y == 0) || (scale.Z == 0)) scale = Vector3.One;
                    for (int i = 0; i < lights.Length; i++)
                    {
                        var l = lights[i];
                        if (l == null) continue;
                        var wp = ent.Position + ent.Orientation.Multiply(l.Position * scale);
                        float dist = (wp - cam).Length();
                        if ((onlyEnt == null) && (dist > radius)) continue;
                        rows.Add(new Row { Entity = ent, Archetype = arch, Drawable = d, Light = l, Index = i, World = wp, Distance = dist });
                        if (rows.Count >= 4000) return pending;
                    }
                }
            }
            return pending;
        }

        // ---- text of the columns --------------------------------------------------------------------------------------------

        public static string FlagsText(uint f)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < FlagNames.Length; i++)
            {
                if ((f & (1u << i)) == 0) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(FlagNames[i]);
            }
            return sb.Length == 0 ? "-" : sb.ToString();
        }

        /// <summary>The hours a light is on: 24 bits, bit i = the hour i (0 AM bits first, then the PM ones)</summary>
        public static string HoursText(uint timeFlags)
        {
            uint bits = timeFlags & 0xFFFFFF;
            if (bits == 0xFFFFFF) return "always";
            if (bits == 0) return "never";
            var parts = new List<string>();
            int start = -1;
            for (int h = 0; h <= 24; h++)
            {
                bool on = (h < 24) && ((bits & (1u << h)) != 0);
                if (on && (start < 0)) start = h;
                else if (!on && (start >= 0))
                {
                    int end = h - 1;
                    parts.Add((start == end) ? start.ToString() : start + "-" + end);
                    start = -1;
                }
            }
            //a run that goes through midnight (20-23 and 0-5) reads better as one
            if ((parts.Count >= 2) && parts[0].StartsWith("0") && parts[parts.Count - 1].EndsWith("23"))
            {
                string first = parts[0];
                string last = parts[parts.Count - 1];
                string lastStart = last.Contains("-") ? last.Substring(0, last.IndexOf('-')) : last;
                string firstEnd = first.Contains("-") ? first.Substring(first.IndexOf('-') + 1) : first;
                parts.RemoveAt(parts.Count - 1);
                parts[0] = lastStart + "-" + firstEnd;
            }
            return string.Join(", ", parts);
        }

        private static string PlaneText(LightAttributes l)
        {
            if ((l.Flags & Rendering.Renderer.LightFlagUseCullPlane) == 0)
                return (l.CullingPlaneNormal != Vector3.Zero) ? "off (has data)" : "no";
            var n = l.CullingPlaneNormal;
            return "n " + n.X.ToString("0.##") + ", " + n.Y.ToString("0.##") + ", " + n.Z.ToString("0.##") + "  off " + l.CullingPlaneOffset.ToString("0.##");
        }

        private static string ModelName(Archetype a)
        {
            return a?.Name ?? "";
        }

        // ---- list -----------------------------------------------------------------------------------------------------------

        private void Fill()
        {
            Func<Row, string> key = r =>
            {
                switch (sortColumn)
                {
                    case 0: return ModelName(r.Archetype);
                    case 1: return r.Index.ToString("0000");
                    case 2: return r.Light.Type.ToString();
                    case 3: return ((r.Light.ColorR << 16) | (r.Light.ColorG << 8) | r.Light.ColorB).ToString("X6");
                    case 4: return r.Light.Intensity.ToString("00000.00");
                    case 5: return r.Light.Falloff.ToString("00000.00");
                    case 6: return r.Light.FalloffExponent.ToString("00000.00");
                    case 7: return FlagsText(r.Light.Flags);
                    case 8: return PlaneText(r.Light);
                    case 9: return HoursText(r.Light.TimeFlags);
                    case 10: return r.Distance.ToString("00000.0");
                    default: return r.Light.LightFadeDistance.ToString("000") + r.Light.ShadowFadeDistance.ToString("000");
                }
            };
            var sorted = sortAscending ? rows.OrderBy(key, StringComparer.OrdinalIgnoreCase) : rows.OrderByDescending(key, StringComparer.OrdinalIgnoreCase);

            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach (var r in sorted)
                {
                    var l = r.Light;
                    var it = new ListViewItem(ModelName(r.Archetype)) { UseItemStyleForSubItems = false, Tag = r };
                    it.SubItems.Add(r.Index.ToString());
                    it.SubItems.Add(l.Type.ToString());
                    var colour = Color.FromArgb(l.ColorR, l.ColorG, l.ColorB);
                    var csub = it.SubItems.Add(l.ColorR + ", " + l.ColorG + ", " + l.ColorB);
                    csub.BackColor = colour;
                    csub.ForeColor = (colour.GetBrightness() > 0.55f) ? Color.Black : Color.White;
                    it.SubItems.Add(l.Intensity.ToString("0.##"));
                    it.SubItems.Add(l.Falloff.ToString("0.#"));
                    it.SubItems.Add(l.FalloffExponent.ToString("0.##"));
                    it.SubItems.Add(FlagsText(l.Flags));
                    var psub = it.SubItems.Add(PlaneText(l));
                    if ((l.Flags & Rendering.Renderer.LightFlagUseCullPlane) != 0) psub.ForeColor = Color.Purple;
                    var hsub = it.SubItems.Add(HoursText(l.TimeFlags));
                    if ((l.TimeFlags & 0xFFFFFF) == 0) hsub.ForeColor = Color.Firebrick;
                    it.SubItems.Add(r.Distance.ToString("0.0") + " m");
                    it.SubItems.Add(l.LightFadeDistance + " / " + l.ShadowFadeDistance);
                    list.Items.Add(it);
                }
            }
            finally
            {
                list.EndUpdate();
            }
            statusLabel.Text = rows.Count + " light" + (rows.Count == 1 ? "" : "s") + ((retryTimer.Enabled) ? " (some models are still loading...)" : "") + ".  Click a row to select the light and go there (selection mode: Drawable Light).";
        }

        private void GoToSelected()
        {
            if (list.SelectedItems.Count == 0) return;
            var r = list.SelectedItems[0].Tag as Row;
            if (r == null) return;
            ProjectForm?.WorldForm?.SelectDrawableLight(r.Entity, r.Archetype, r.Drawable, r.Light, r.World);
        }
    }
}
