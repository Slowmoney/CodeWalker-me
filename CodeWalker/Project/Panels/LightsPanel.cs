using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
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

        private readonly NumericUpDown radiusBox;
        private readonly CheckBox selectedOnly;
        private readonly Button refreshButton;
        private readonly Label statusLabel;
        private readonly ListView list;
        private readonly Timer retryTimer;
        private int retries;
        private int sortColumn = 10;
        private bool sortAscending = true;
        private List<ProjectLightRow> rows = new List<ProjectLightRow>();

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
                if (collecting) return; //the last scan hasn't come back yet
                retries++;
                Collect(pending =>
                {
                    Fill();
                    if ((pending == 0) || (retries > 20)) retryTimer.Stop();
                });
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
            Collect(pending =>
            {
                Fill();
                if (pending > 0) retryTimer.Start(); //models still loading: ask again
            });
        }

        // ---- collecting -----------------------------------------------------------------------------------------------------

        //The scan walks every entity of the project and looks at the lights of their models: it runs on the data loop, the panel only asks
        //(a newer ask replaces one that hasn't started) and fills the list when the answer arrives. done gets the number of models that
        //weren't loaded yet.
        private bool collecting;
        private int collectSeq;
        private void Collect(Action<int> done)
        {
            rows = new List<ProjectLightRow>();
            var pf = ProjectForm;
            var world = pf?.WorldForm;
            var proj = pf?.CurrentProjectFile;
            var cache = pf?.GameFileCache;
            if ((world == null) || (proj == null) || (cache == null) || !cache.IsInited) { done(0); return; }
            var onlyEnt = selectedOnly.Checked ? world.CurrentMapSelection.EntityDef : null;
            var ymaps = proj.YmapFiles.ToList(); //a copy, taken here on the UI thread
            var centre = world.CameraPosition;
            float radius = (float)radiusBox.Value;
            int seq = ++collectSeq;
            Func<KeyValuePair<List<ProjectLightRow>, int>> scan = () =>
            {
                int pending;
                var found = ProjectLightScan.Collect(ymaps, cache, centre, radius, onlyEnt, out pending);
                return new KeyValuePair<List<ProjectLightRow>, int>(found, pending);
            };
            var loop = world.Data;
            if (loop == null)
            {
                var r = scan();
                rows = r.Key;
                done(r.Value);
                return;
            }
            collecting = true;
            statusLabel.Text = "Scanning the lights...";
            loop.Partition("lights").Query(scan, "lights-scan").ContinueWith(t =>
            {
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        collecting = false;
                        if (IsDisposed || (seq != collectSeq)) return;
                        if (t.IsFaulted || t.IsCanceled) { rows = new List<ProjectLightRow>(); done(0); return; }
                        rows = t.Result.Key;
                        done(t.Result.Value);
                    }));
                }
                catch { } //the panel is gone
            });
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
                return (!MathCompat.NearEqual(l.CullingPlaneNormal, Vector3.Zero)) ? "off (has data)" : "no";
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
            Func<ProjectLightRow, string> key = r =>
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
            var r = list.SelectedItems[0].Tag as ProjectLightRow;
            if (r == null) return;
            ProjectForm?.WorldForm?.SelectDrawableLight(r.Entity, r.Archetype, r.Drawable, r.Light, r.World);
        }
    }
}
