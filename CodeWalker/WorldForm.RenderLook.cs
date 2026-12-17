using CodeWalker.Properties;
using CodeWalker.Rendering;
using CodeWalker.World;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace CodeWalker
{
    // The render look (Обычный / Как в игре): the toolbar switch, the «Графика» window, the weather resource folder
    // and the timecycle modifier picker on the lighting tab.
    public partial class WorldForm
    {
        public RenderLookSettings Look { get; private set; }

        private ToolStripDropDownButton renderLookButton;
        private ComboBox TimecycleModifierComboBox;
        private GraphicsForm graphicsForm;
        private bool updatingModifierCombo;
        private const string NoModifier = "(нет)";

        private static string LookName(RenderLookMode m)
        {
            switch (m)
            {
                case RenderLookMode.Game: return "Как в игре";
                default: return "Обычный";
            }
        }

        /// <summary>Called once while the toolbar is built (before the renderer exists): loads the saved look and makes its UI.</summary>
        private ToolStripItem BuildRenderLookButton()
        {
            Look = RenderLookSettings.FromSettings();
            Look.Changed += OnLookChanged;

            renderLookButton = new ToolStripDropDownButton();
            renderLookButton.Name = "ToolbarRenderLookButton";
            renderLookButton.Alignment = ToolStripItemAlignment.Right;
            renderLookButton.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            renderLookButton.ToolTipText = "Render look: how the world is drawn";
            SetIcon(renderLookButton, "eye");
            foreach (RenderLookMode m in Enum.GetValues(typeof(RenderLookMode)))
            {
                var mode = m;
                var item = new ToolStripMenuItem(LookName(mode)) { Tag = mode };
                item.Click += (s, e) => SetRenderLook(mode);
                renderLookButton.DropDownItems.Add(item);
            }
            renderLookButton.DropDownItems.Add(new ToolStripSeparator());
            renderLookButton.DropDownItems.Add(new ToolStripMenuItem("Графика…", null, (s, e) => ShowGraphicsForm()));
            renderLookButton.DropDownItems.Add(new ToolStripMenuItem("Папка погоды…", null, (s, e) => PickWeatherResourceFolder()));

            InitTimecycleModifierPicker();
            ApplyRenderLookMode();
            Load += (s, e) => ApplyRenderLookMode(); //the renderer is made after the toolbar
            return renderLookButton;
        }

        /// <summary>
        /// Switches the look. The game look needs deferred shading and HDR: while it is on they are forced on and their
        /// checkboxes are locked; leaving it gives back what the checkboxes say (the user's own choice, never changed).
        /// </summary>
        public void SetRenderLook(RenderLookMode mode)
        {
            string err;
            Look.TrySet("mode", mode.ToString(), out err);
        }

        private void OnLookChanged()
        {
            if (InvokeRequired) { BeginInvoke(new Action(OnLookChanged)); return; }
            ApplyRenderLookMode();
            ApplyTimecycleModifier();
            Look.Save();
        }

        private void ApplyRenderLookMode()
        {
            bool force = Look.ForcesDeferredHdr;
            if (Renderer != null)
            {
                lock (Renderer.RenderSyncRoot)
                {
                    Renderer.ForceDeferredHdr = force;
                    if (!force && (Renderer.shaders != null))
                    {
                        Renderer.shaders.deferred = DeferredShadingCheckBox.Checked;
                        Renderer.shaders.hdr = HDRRenderingCheckBox.Checked;
                    }
                }
            }
            DeferredShadingCheckBox.Enabled = !force;
            HDRRenderingCheckBox.Enabled = !force;
            if (renderLookButton != null)
            {
                renderLookButton.Text = LookName(Look.Mode);
                foreach (var it in renderLookButton.DropDownItems.OfType<ToolStripMenuItem>())
                {
                    if (it.Tag is RenderLookMode m) it.Checked = (m == Look.Mode);
                }
            }
        }

        private void ShowGraphicsForm()
        {
            if ((graphicsForm == null) || graphicsForm.IsDisposed)
            {
                graphicsForm = new GraphicsForm(Look);
                graphicsForm.Show(this);
            }
            else
            {
                graphicsForm.Activate();
            }
        }

        /// <summary>Hook: right before weather.Init. Points the weather at the saved resource folder (or none); a bad folder is reported, never thrown.</summary>
        private void ApplyWeatherResourceSetting()
        {
            var folder = Look?.ResourceFolder;
            if (string.IsNullOrWhiteSpace(folder))
            {
                weather.Resource = null;
                return;
            }
            var res = WeatherResource.Load(folder);
            weather.Resource = res;
            if (res.Error != null) UpdateStatus("Weather folder: " + res.Error);
        }

        private void PickWeatherResourceFolder()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Папка ресурса с погодой (stream.toml с [overrides] w_*.xml и TIMECYCLEMOD_FILE). Отмена — без изменений.";
                dlg.UseDescriptionForTitle = true;
                if (!string.IsNullOrEmpty(Look.ResourceFolder)) dlg.SelectedPath = Look.ResourceFolder;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                SetWeatherResourceFolder(dlg.SelectedPath);
            }
        }

        /// <summary>Sets the resource folder ("" = vanilla only) and reloads the weather with it, off the UI thread.</summary>
        public void SetWeatherResourceFolder(string folder)
        {
            string err;
            Look.TrySet("resource", folder ?? "", out err);
            ReloadWeather();
        }

        private void ReloadWeather()
        {
            if (!weather.Inited) return; //the first load reads the setting itself
            var current = WeatherComboBox.Text;
            new Thread(() =>
            {
                try
                {
                    UpdateStatus("Loading weather...");
                    lock (Renderer.RenderSyncRoot)
                    {
                        ApplyWeatherResourceSetting();
                        weather.Init(gameFileCache, UpdateStatus, timecycle);
                    }
                    BeginInvoke(new Action(() =>
                    {
                        UpdateWeatherTypesComboBox(weather);
                        var i = WeatherComboBox.FindStringExact(current);
                        if (i >= 0) WeatherComboBox.SelectedIndex = i;
                        UpdateTimecycleModifierComboBox();
                        var r = weather.Resource;
                        UpdateStatus((r == null) ? "Weather: vanilla" : (r.Error != null) ? "Weather folder: " + r.Error
                            : "Weather: " + r.TimecycleOverrides.Count + " weather files and " + r.TimecycleModFiles.Count + " modifier files from " + r.Folder);
                    }));
                }
                catch (Exception ex)
                {
                    UpdateStatus("Weather reload failed: " + ex.Message);
                }
            }) { IsBackground = true, Name = "Weather reload" }.Start();
        }

        /// <summary>The modifier picker goes under the region picker on the lighting tab; the rows below move down one row.</summary>
        private void InitTimecycleModifierPicker()
        {
            var page = WeatherRegionComboBox.Parent;
            int rowY = WeatherRegionComboBox.Bottom + 6;
            int step = WeatherRegionComboBox.Height + 6;
            foreach (Control c in page.Controls)
            {
                if (c.Top >= rowY - 2) c.Top += step;
            }
            var label = new Label { Text = "Modifier:", AutoSize = true, Location = new Point(4, rowY + 3) };
            TimecycleModifierComboBox = new ComboBox
            {
                Name = "TimecycleModifierComboBox",
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(WeatherRegionComboBox.Left, rowY),
                Size = WeatherRegionComboBox.Size,
                Anchor = WeatherRegionComboBox.Anchor,
            };
            TimecycleModifierComboBox.Items.Add(NoModifier);
            TimecycleModifierComboBox.SelectedIndex = 0;
            TimecycleModifierComboBox.SelectedIndexChanged += (s, e) =>
            {
                if (updatingModifierCombo) return;
                var t = TimecycleModifierComboBox.Text;
                string err;
                Look.TrySet("modifier", (t == NoModifier) ? "" : t, out err);
            };
            new ToolTip().SetToolTip(TimecycleModifierComboBox, "Timecycle modifier over the weather (the game look only)");
            page.Controls.Add(label);
            page.Controls.Add(TimecycleModifierComboBox);
        }

        /// <summary>Hook: after the weather is loaded. Lists the loaded modifiers and re-applies the saved one (dropped if it's gone).</summary>
        private void UpdateTimecycleModifierComboBox()
        {
            if (InvokeRequired) { BeginInvoke(new Action(UpdateTimecycleModifierComboBox)); return; }
            var names = (weather?.TimecycleMods?.Dict?.Values.Select(m => m.name) ?? Enumerable.Empty<string>())
                .Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            Look.ValidateModifier(names);
            updatingModifierCombo = true;
            TimecycleModifierComboBox.BeginUpdate();
            TimecycleModifierComboBox.Items.Clear();
            TimecycleModifierComboBox.Items.Add(NoModifier);
            foreach (var n in names) TimecycleModifierComboBox.Items.Add(n);
            var i = string.IsNullOrEmpty(Look.Modifier) ? 0 : TimecycleModifierComboBox.FindStringExact(Look.Modifier);
            TimecycleModifierComboBox.SelectedIndex = Math.Max(i, 0);
            TimecycleModifierComboBox.EndUpdate();
            updatingModifierCombo = false;
            ApplyTimecycleModifier();
        }

        private void ApplyTimecycleModifier()
        {
            if (weather?.TimecycleMods?.Dict == null) return;
            TimecycleMod mod = null;
            if (!string.IsNullOrEmpty(Look.Modifier))
            {
                mod = weather.TimecycleMods.Dict.Values.FirstOrDefault(m => string.Equals(m.name, Look.Modifier, StringComparison.OrdinalIgnoreCase));
            }
            weather.ActiveModifier = mod;
            if ((TimecycleModifierComboBox != null) && !updatingModifierCombo)
            {
                var want = (mod == null) ? NoModifier : mod.name;
                if (TimecycleModifierComboBox.Text != want)
                {
                    updatingModifierCombo = true;
                    var i = TimecycleModifierComboBox.FindStringExact(want);
                    TimecycleModifierComboBox.SelectedIndex = Math.Max(i, 0);
                    updatingModifierCombo = false;
                }
            }
        }
    }
}
