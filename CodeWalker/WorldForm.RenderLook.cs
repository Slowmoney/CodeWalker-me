using CodeWalker.Mcp;
using CodeWalker.Properties;
using CodeWalker.Rendering;
using CodeWalker.World;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CodeWalker
{
    // The render look (Обычный / Как в игре / Ray): the toolbar switch, the «Графика» window, the weather resource folder
    // and the timecycle modifier picker on the lighting tab.
    public partial class WorldForm
    {
        public RenderLookSettings Look { get; private set; }

        private ToolStripDropDownButton renderLookButton;
        private ToolStripMenuItem weatherFolderItem; //shows what the weather folder gave (a problem stays visible here)
        private ComboBox TimecycleModifierComboBox;
        private GraphicsForm graphicsForm;
        private bool updatingModifierCombo;
        private const string NoModifier = "(нет)";
        private bool? mouseSelectBeforeRay; //mouse selection is off while Ray is on; this is what to give back
        private ToolStripMenuItem rayCaptureItem;
        private CancellationTokenSource rayCaptureCts; //the capture in flight (menu or MCP); the menu item cancels it
        private System.Windows.Forms.Timer rayStatusTimer;

        private static string LookName(RenderLookMode m)
        {
            switch (m)
            {
                case RenderLookMode.Game: return "Как в игре";
                case RenderLookMode.Ray: return "Ray";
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
            rayCaptureItem = new ToolStripMenuItem("Снять кадр…", null, (s, e) => OnRayCaptureMenu());
            renderLookButton.DropDownItems.Add(rayCaptureItem);
            weatherFolderItem = new ToolStripMenuItem("Папка погоды…", null, (s, e) => PickWeatherResourceFolder());
            renderLookButton.DropDownItems.Add(weatherFolderItem);
            renderLookButton.DropDownOpening += (s, e) => UpdateRayMenuItem();

            InitTimecycleModifierPicker();
            ApplyRenderLookMode();
            Load += (s, e) => ApplyRenderLookMode(); //the renderer is made after the toolbar
            Load += (s, e) => Renderer.RayWaterSource = () => (RenderGtaMap && renderwaterquads) ? Rendering.Ray.RaySceneGatherer.ReadyWater(water) : null;
            //the Ray line in the status bar (passes and speed, loading, capture progress)
            rayStatusTimer = new System.Windows.Forms.Timer { Interval = 250 };
            rayStatusTimer.Tick += (s, e) =>
            {
                var ray = Renderer?.Ray;
                if ((Look.Mode == RenderLookMode.Ray) && (ray != null) && !string.IsNullOrEmpty(ray.Status) && (StatusLabel.Text != ray.Status)) StatusLabel.Text = ray.Status;
            };
            Load += (s, e) => rayStatusTimer.Start();
            FormClosed += (s, e) => { rayStatusTimer.Stop(); rayCaptureCts?.Cancel(); };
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
                    Renderer.Look = Look;
                    if (!force && (Renderer.shaders != null))
                    {
                        Renderer.shaders.deferred = DeferredShadingCheckBox.Checked;
                        Renderer.shaders.hdr = HDRRenderingCheckBox.Checked;
                    }
                }
            }
            DeferredShadingCheckBox.Enabled = !force;
            HDRRenderingCheckBox.Enabled = !force;

            //Ray is view only: no transform widget and no mouse selection while it is on (the selection itself stays)
            bool ray = Look.Mode == RenderLookMode.Ray;
            ShowWidget = !ray && SelectionWidgetCheckBox.Checked;
            SelectionWidgetCheckBox.Enabled = !ray;
            if (ray && !mouseSelectBeforeRay.HasValue)
            {
                mouseSelectBeforeRay = MouseSelectEnabled;
                SetMouseSelect(false);
            }
            else if (!ray && mouseSelectBeforeRay.HasValue)
            {
                SetMouseSelect(mouseSelectBeforeRay.Value);
                mouseSelectBeforeRay = null;
            }
            MouseSelectCheckBox.Enabled = !ray;
            ToolbarSelectButton.Enabled = !ray;
            if (renderLookButton != null)
            {
                renderLookButton.Text = LookName(Look.Mode);
                foreach (var it in renderLookButton.DropDownItems.OfType<ToolStripMenuItem>())
                {
                    if (it.Tag is RenderLookMode m) it.Checked = (m == Look.Mode);
                }
            }
        }

        /// <summary>The Ray item is greyed out, with the reason as its tooltip, on a machine without DXR 1.1.</summary>
        private void UpdateRayMenuItem()
        {
            var dev = Renderer?.Device;
            if (dev == null) return;
            string reason;
            bool ok = Rendering.Ray.RayRenderer.Probe(dev, out reason);
            foreach (var it in renderLookButton.DropDownItems.OfType<ToolStripMenuItem>())
            {
                if (!(it.Tag is RenderLookMode m) || (m != RenderLookMode.Ray)) continue;
                it.Enabled = ok || (Look.Mode == RenderLookMode.Ray); //can always leave it
                it.ToolTipText = ok ? "Трассировка лучей: физическое небо и солнце, накопление кадра (только просмотр)" : reason;
            }
            bool capturing = rayCaptureCts != null;
            rayCaptureItem.Text = capturing ? "Отменить снимок" : "Снять кадр…";
            rayCaptureItem.Enabled = capturing || ((Look.Mode == RenderLookMode.Ray) && (Renderer?.Ray?.Supported ?? false));
            rayCaptureItem.ToolTipText = rayCaptureItem.Enabled ? "PNG (как на экране) и EXR (линейный HDR) в выбранном разрешении" : "Доступно в режиме Ray";
        }

        //---------------------------------------------------------------- «Снять кадр»

        private static string DefaultRayCaptureFolder()
        {
            var f = Settings.Default.RayCaptureFolder;
            if (!string.IsNullOrWhiteSpace(f)) return f;
            return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "CodeWalker Ray");
        }

        private void OnRayCaptureMenu()
        {
            if (rayCaptureCts != null)
            {
                rayCaptureCts.Cancel();
                return;
            }
            var bb = Renderer?.DXMan?.backbuffer?.Description;
            using var f = new Rendering.Ray.RayCaptureForm((int)(bb?.Width ?? 1280), (int)(bb?.Height ?? 720), DefaultRayCaptureFolder());
            if (f.ShowDialog(this) != DialogResult.OK) return;
            Settings.Default.RayCaptureFolder = f.Request.Folder;
            Settings.Default.Save();
            Task<Rendering.Ray.RayCaptureResult> task;
            try { task = StartRayCapture(f.Request); }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Снять кадр", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            task.ContinueWith(t =>
            {
                if (IsDisposed) return;
                if (t.IsCanceled) { StatusLabel.Text = "Ray: снимок отменён"; return; }
                if (t.IsFaulted)
                {
                    MessageBox.Show(this, t.Exception?.InnerException?.Message ?? "?", "Снять кадр", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                var r = t.Result;
                StatusLabel.Text = "Ray: снимок сохранён — " + r.PngPath;
                MessageBox.Show(this, string.Format("Сохранено за {0:0.0} с ({1} проходов):\n{2}\n{3}", r.Time.TotalSeconds, r.Samples, r.PngPath, r.ExrPath),
                    "Снять кадр", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>Starts a capture on the Ray renderer (one at a time; the menu item cancels it); must be in the Ray mode.</summary>
        private Task<Rendering.Ray.RayCaptureResult> StartRayCapture(Rendering.Ray.RayCaptureRequest request)
        {
            var ray = Renderer?.Ray;
            if ((Look.Mode != RenderLookMode.Ray) || (ray == null) || !ray.Supported) throw new InvalidOperationException("Снять кадр можно только в режиме Ray");
            if (rayCaptureCts != null) throw new InvalidOperationException("Снимок уже идёт");
            var cts = new CancellationTokenSource();
            var task = ray.Capture(request, null, cts.Token);
            rayCaptureCts = cts;
            task.ContinueWith(t =>
            {
                if (rayCaptureCts == cts) rayCaptureCts = null;
                cts.Dispose();
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return task;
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
        public Task SetWeatherResourceFolder(string folder)
        {
            string err;
            Look.TrySet("resource", folder ?? "", out err);
            return ReloadWeather();
        }

        /// <summary>Reloads the weather files with the current resource folder; the task ends when the UI shows the result.</summary>
        private Task ReloadWeather()
        {
            var done = new TaskCompletionSource<bool>();
            if (!weather.Inited) { done.SetResult(false); return done.Task; } //the first load reads the setting itself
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
                        UpdateStatus(WeatherResource.StatusText(weather.Resource));
                        done.TrySetResult(true);
                    }));
                }
                catch (Exception ex)
                {
                    UpdateStatus("Weather reload failed: " + ex.Message);
                    done.TrySetException(ex);
                }
            }) { IsBackground = true, Name = "Weather reload" }.Start();
            return done.Task;
        }

        //---------------------------------------------------------------- MCP

        /// <summary>Hook: registers the render_look tool next to render_mode.</summary>
        private void RegisterRenderLookMcp(McpServer mcp)
        {
            Func<string, string, Dictionary<string, object>> S = McpSchema.Prop;
            mcp.AddTool("render_look",
                "The world view's render look (separate from render_mode, which is a debug view): mode default|game|ray ('game' = as in GTA: timecycle postfx, light, fog, SSAO; forces deferred + HDR; " +
                "'ray' = path tracing on D3D12/DXR, physical sky and sun, view only: no selection, widgets or overlays; needs DXR 1.1), " +
                "Ray settings bounces 2-16, radius 100-5000 m, exposure auto|EV100 number, lampscale, emissivescale (> 0), budget 2-50 ms per frame, bloom 0-1, haze auto|0-0.05, memory auto|MB, " +
                "the game-style graphics settings postfx normal|high|veryhigh|ultra, ao off|normal|high, brightness 0-1 (0.5 = game default), shadowsoftness 0-3 (x the timecycle's), " +
                "modifier (a timecycle modifier name, '' = none), resource (a resource folder whose stream.toml overrides w_*.xml and adds TIMECYCLEMOD_FILE; '' = vanilla; reloads the weather), " +
                "and weather, region (GLOBAL|URBAN), hour. All values are checked first: one bad value changes nothing. With no arguments it only reports the state.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "mode", S("string", "default | game | ray") },
                    { "bounces", S("number", "Ray: bounces after the first hit, 2-16") },
                    { "radius", S("number", "Ray: scene radius around the camera, 100-5000 m") },
                    { "exposure", S("string", "Ray: 'auto' or a fixed EV100 number") },
                    { "lampscale", S("number", "Ray: multiplier of lamp intensity (> 0)") },
                    { "emissivescale", S("number", "Ray: multiplier of emissive shaders (> 0)") },
                    { "budget", S("number", "Ray: GPU ms per window frame for new samples, 2-50") },
                    { "bloom", S("number", "Ray: glow 0-1 (0.04 default)") },
                    { "haze", S("string", "Ray: 'auto' (by weather) or an air density 0-0.05 per metre") },
                    { "memory", S("string", "Ray: 'auto' or MB 256-65536 for the scene") },
                    { "postfx", S("string", "normal | high | veryhigh | ultra (stored; no effect yet: no DOF / motion blur)") },
                    { "ao", S("string", "off | normal | high") },
                    { "brightness", S("number", "0-1, the game's brightness slider (0.5 = default)") },
                    { "shadowsoftness", S("number", "0-3, multiplier of the timecycle's shadow softness") },
                    { "modifier", S("string", "Timecycle modifier name, '' for none (see 'modifiers' in the answer)") },
                    { "resource", S("string", "Resource folder with stream.toml, '' for vanilla weather") },
                    { "weather", S("string", "Weather type name, e.g. EXTRASUNNY, OVERCAST") },
                    { "region", S("string", "Timecycle region: GLOBAL or URBAN") },
                    { "hour", S("number", "Time of day, 0-24") },
                }), a => McpRenderLook(a));

            mcp.AddTool("ray_capture",
                "Ray mode only: traces the current view (camera, time and weather as at the call) into a picture of its own size and saves " +
                "<folder>/<name>.png (tonemapped, as on screen) and .exr (linear HDR, half float). Waits for the scene to load fully, then " +
                "renders in GPU slices within the frame budget (the window stays responsive). Returns {png, exr, samples, seconds} when done; " +
                "the call blocks until then. One capture at a time; the «Снять кадр» menu item cancels it.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "width", S("number", "Picture width, 16-16384 (default: the window's)") },
                    { "height", S("number", "Picture height, 16-16384 (default: the window's)") },
                    { "samples", S("number", "Passes per pixel, 1-65536 (default 1024)") },
                    { "folder", S("string", "Output folder (made if missing; default: the last one used or Pictures/CodeWalker Ray)") },
                    { "name", S("string", "File name without extension (default ray_yyyyMMdd_HHmmss)") },
                }), a => McpRayCapture(a));
        }

        private McpToolResult McpRayCapture(McpArgs a)
        {
            var bb = Renderer?.DXMan?.backbuffer?.Description;
            var req = new Rendering.Ray.RayCaptureRequest
            {
                Width = a.GetInt("width", (int)(bb?.Width ?? 1280)),
                Height = a.GetInt("height", (int)(bb?.Height ?? 720)),
                Samples = a.GetInt("samples", 1024),
                Folder = a.GetString("folder") ?? DefaultRayCaptureFolder(),
                BaseName = a.GetString("name"),
            };
            var task = McpUi(() => StartRayCapture(req));
            Rendering.Ray.RayCaptureResult r;
            try { r = task.GetAwaiter().GetResult(); }
            catch (TaskCanceledException) { throw new InvalidOperationException("The capture was cancelled"); }
            return McpToolResult.FromJson(new Dictionary<string, object>
            {
                { "png", r.PngPath }, { "exr", r.ExrPath }, { "samples", r.Samples }, { "seconds", Math.Round(r.Time.TotalSeconds, 2) },
                { "width", req.Width }, { "height", req.Height }, { "maxSubmitMs", Math.Round(r.MaxSubmitMs, 1) }, { "submissions", r.Submissions },
            });
        }

        private McpToolResult McpRenderLook(McpArgs a)
        {
            //check every value on a copy first, so a bad one changes nothing
            var check = new RenderLookSettings();
            var cur = Look.ToDictionary();
            var errors = new List<string>();
            foreach (var key in RenderLookSettings.Keys)
            {
                string err;
                check.TrySet(key, Convert.ToString(cur[key], System.Globalization.CultureInfo.InvariantCulture), out err);
            }
            var sets = new List<KeyValuePair<string, string>>();
            foreach (var key in RenderLookSettings.Keys)
            {
                if (!a.Has(key)) continue;
                var v = a.GetString(key) ?? "";
                double? dv = a.GetDouble(key);
                bool text = (key == "mode") || (key == "postfx") || (key == "ao") || (key == "modifier") || (key == "resource");
                if (dv.HasValue && !text) v = dv.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string err;
                if (!check.TrySet(key, v, out err)) { errors.Add(key + ": " + err); continue; }
                if ((key == "mode") && (check.Mode == RenderLookMode.Ray) && (Look.Mode != RenderLookMode.Ray))
                {
                    var dev = Renderer?.Device;
                    string why = "no device";
                    if ((dev == null) || !Rendering.Ray.RayRenderer.Probe(dev, out why)) { errors.Add("mode: ray is not available here: " + why); continue; }
                }
                sets.Add(new KeyValuePair<string, string>(key, v));
            }
            string region = a.GetString("region");
            if (!string.IsNullOrEmpty(region) && McpUi(() => WeatherRegionComboBox.FindStringExact(region.ToUpperInvariant()) < 0 && WeatherRegionComboBox.FindString(region) < 0))
            {
                errors.Add("region: \"" + region + "\" is not GLOBAL or URBAN");
            }
            if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors));

            //the resource folder first (the weather reloads, off the UI thread), so a modifier from it can be picked
            var res = sets.FirstOrDefault(s => s.Key == "resource");
            if ((res.Key != null) && (res.Value != (Look.ResourceFolder ?? "")))
            {
                var t = McpUi(() => SetWeatherResourceFolder(res.Value));
                if (!t.Wait(120000)) throw new TimeoutException("The weather didn't reload in 2 minutes");
            }
            var info = McpUi(() =>
            {
                string err;
                foreach (var s in sets)
                {
                    if (s.Key == "resource") continue;
                    Look.TrySet(s.Key, s.Value, out err);
                }
                if (a.Has("modifier")) UpdateTimecycleModifierComboBox(); //apply now; a name the weather doesn't have is dropped
                if (!string.IsNullOrEmpty(region))
                {
                    var i = WeatherRegionComboBox.FindStringExact(region.ToUpperInvariant());
                    if (i < 0) i = WeatherRegionComboBox.FindString(region);
                    WeatherRegionComboBox.SelectedIndex = i;
                }
                if (a.Has("weather") || a.GetDouble("hour").HasValue) TimeOfDayApply(a);
                return RenderLookState();
            });
            return McpToolResult.FromJson(info);
        }

        private Dictionary<string, object> RenderLookState()
        {
            var d = Look.ToDictionary();
            d["activeModifier"] = weather?.ActiveModifier?.name;
            d["weather"] = WeatherComboBox.Text;
            d["region"] = WeatherRegionComboBox.Text;
            d["hour"] = Math.Round(Renderer.timeofday, 2);
            d["deferred"] = Renderer.shaders?.deferred;
            d["hdr"] = Renderer.shaders?.hdr;
            if (Renderer.Ray != null)
            {
                d["rayStatus"] = Renderer.Ray.Status;
                d["raySamples"] = Renderer.Ray.Samples;
                d["rayScene"] = Renderer.Ray.Details;
                d["rayCapturing"] = Renderer.Ray.Capturing;
            }
            var pp = Renderer.shaders?.HDR;
            if ((pp != null) && pp.GameLook.HasValue)
            {
                d["averageLuminance"] = Math.Round(pp.AverageLuminance, 4);
                d["exposureEV"] = Math.Round(pp.GameLook.Value.Misc.Z, 3);
            }
            var r = weather?.Resource;
            d["resourceWeatherFiles"] = r?.TimecycleOverrides.Keys.OrderBy(k => k).ToList();
            d["resourceError"] = r?.Error;
            var mods = TimecycleModifierComboBox.Items.Cast<object>().Skip(1).Select(o => o.ToString()).ToList();
            d["modifierCount"] = mods.Count;
            d["modifiers"] = (mods.Count <= 60) ? mods : mods.Where(m => m.StartsWith("stalker", StringComparison.OrdinalIgnoreCase)).Concat(new[] { "… " + mods.Count + " in all" }).ToList();
            return d;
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
            ShowWeatherResourceState();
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

        /// <summary>After a weather load (UI thread): a problem with the weather folder goes to the status bar and stays on its menu item.</summary>
        private void ShowWeatherResourceState()
        {
            var r = weather?.Resource;
            bool bad = (r != null) && ((r.Error != null) || (r.Warnings.Count > 0));
            if (weatherFolderItem != null)
            {
                weatherFolderItem.Text = bad ? "Папка погоды… (есть проблемы)" : "Папка погоды…";
                weatherFolderItem.ToolTipText = WeatherResource.StatusText(r);
            }
            if (bad) UpdateStatus(WeatherResource.StatusText(r));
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
