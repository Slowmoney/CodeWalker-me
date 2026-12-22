using CodeWalker.Forms;
using CodeWalker.GameFiles;
using CodeWalker.Mcp;
using CodeWalker.Properties;
using CodeWalker.Rendering;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace CodeWalker
{
    //MCP server integration: lets Claude connect to this running CodeWalker (see docs/superpowers/specs/*-codewalker-mcp-design.md)
    public partial class WorldForm
    {
        private McpServer mcp;
        private CheckBox mcpCheckBox;
        private bool mcpToolsRegistered = false;

        private void McpSetup()
        {
            Shown += (s, e) => McpStart();
            FormClosed += (s, e) => { try { mcp?.Stop(); } catch { } };
        }

        private void McpStart()
        {
            try
            {
                McpAddCheckBox();
                if (Settings.Default.McpEnabled) McpEnable();
            }
            catch (Exception ex)
            {
                UpdateStatus("MCP: " + ex.Message);
            }
        }

        private void McpAddCheckBox()
        {
            if (mcpCheckBox != null) return;
            var page = OptionsGeneralTabPage;
            //the tab is full down to the Reset/Save buttons, so use the gap above them (below "Save time of day on exit")
            int y = SaveTimeOfDayCheckBox.Bottom + 1;
            mcpCheckBox = new CheckBox();
            mcpCheckBox.AutoSize = true;
            mcpCheckBox.Location = new System.Drawing.Point(10, y);
            mcpCheckBox.Name = "McpCheckBox";
            mcpCheckBox.Text = "MCP server (port " + Settings.Default.McpPort + ")";
            mcpCheckBox.Checked = Settings.Default.McpEnabled;
            mcpCheckBox.UseVisualStyleBackColor = true;
            mcpCheckBox.CheckedChanged += (s, e) =>
            {
                Settings.Default.McpEnabled = mcpCheckBox.Checked;
                try { Settings.Default.Save(); } catch { }
                if (mcpCheckBox.Checked) McpEnable();
                else McpDisable();
            };
            page.Controls.Add(mcpCheckBox);
        }

        private void McpEnable()
        {
            if (mcp == null)
            {
                mcp = new McpServer();
                mcp.ServerName = "codewalker";
                mcp.Instructions =
                    "CodeWalker is a GTA V map/model viewer. This server controls the running CodeWalker window: screenshot (3D view or whole window) of the World view or a model window, " +
                    "set_camera, get_state (status bar, camera, selection, project), set_option, open_model, project_open / project_reload (re-read project files from disk), and read-only file tools " +
                    "(read_xml, list_archetypes, list_entities, ytd_info, ydr_info, find_archetype, txd_chain, resolve_textures). " +
                    "Camera: the camera orbits a pivot point; heading is compass degrees (0 = +Y north, 90 = +X east), pitch negative looks down.";
                McpRegisterTools();
                CodeWalker.Studio.StudioMcp.Register(mcp, () => StudioWindow, () => { ShowStudio(); return StudioWindow; }, f => McpUi<object>(f));
            }
            string err;
            if (mcp.IsRunning) return;
            if (mcp.Start(Settings.Default.McpPort, out err))
            {
                UpdateStatus("MCP server listening on http://127.0.0.1:" + mcp.Port + "/mcp");
            }
            else
            {
                UpdateStatus("MCP server couldn't start on port " + Settings.Default.McpPort + ": " + err);
            }
        }

        private void McpDisable()
        {
            try { mcp?.Stop(); } catch { }
            mcp = null;
            mcpToolsRegistered = false;
            UpdateStatus("MCP server stopped");
        }


        //---------------------------------------------------------------- UI thread marshalling

        /// <summary>
        /// Runs a read-only query on the data loop instead of the UI thread, so a heavy request (ray casts, scans) doesn't freeze the editor.
        /// The partition name keeps unrelated queries from waiting for each other; one partition runs its queries one at a time.
        /// </summary>
        private T McpData<T>(Func<T> f, int timeoutMs = 60000, string partition = "mcp")
        {
            var d = Data;
            if (d == null) return McpUi(f, timeoutMs);
            return d.Partition(partition).QueryWait(f, timeoutMs);
        }

        //What get_state / list_windows report is a snapshot the UI thread publishes: after every request that went through the UI thread, and
        //when a reader finds it older than 250 ms. A request therefore never waits long for a busy UI: it gets the last snapshot, marked
        //with its age, if the UI doesn't answer in 1.5 s.
        private sealed class McpSnapshot { public Dictionary<string, object> State; public long Stamp; }
        private volatile McpSnapshot mcpSnap;
        private static readonly System.Diagnostics.Stopwatch mcpClock = System.Diagnostics.Stopwatch.StartNew();

        private void McpPublishState() //UI thread
        {
            try { mcpSnap = new McpSnapshot { State = McpGetState(), Stamp = mcpClock.ElapsedMilliseconds }; }
            catch { }
        }

        private Dictionary<string, object> McpStateCached()
        {
            var s = mcpSnap;
            if ((s == null) || (mcpClock.ElapsedMilliseconds - s.Stamp > 250))
            {
                try { McpUi(() => true, 1500); } //the UI publishes a new snapshot when it has run this
                catch (TimeoutException) { }
                catch (InvalidOperationException) { }
                s = mcpSnap;
            }
            if (s == null) throw new TimeoutException("The CodeWalker UI hasn't answered yet (a modal dialog may be open)");
            var d = new Dictionary<string, object>(s.State);
            long age = mcpClock.ElapsedMilliseconds - s.Stamp;
            d["snapshotAgeMs"] = age;
            if (age > 1500) d["stale"] = true; //the UI thread is busy or blocked: this is its last state
            return d;
        }

        //Reads of the project's lists run on the calling (MCP) thread: the lists are only changed by the UI thread, so a read that overlaps a
        //change throws and is simply done again.
        private T McpProjectRead<T>(Func<CodeWalker.Project.ProjectFile, T> read)
        {
            for (int tries = 0; tries < 20; tries++)
            {
                var pf = ProjectForm;
                if ((pf == null) || !pf.IsProjectLoaded) throw new InvalidOperationException("No project is open (use project_open first)");
                try { return read(pf.CurrentProjectFile); }
                catch (InvalidOperationException) { }
                catch (ArgumentException) { }
                catch (NullReferenceException) { } //the project was closed while reading
                System.Threading.Thread.Sleep(3);
            }
            throw new InvalidOperationException("The project kept changing while it was read, try again");
        }

        private T McpUi<T>(Func<T> f, int timeoutMs = 20000)
        {
            if (!IsHandleCreated || IsDisposed) throw new InvalidOperationException("CodeWalker window isn't available");
            T result = default(T);
            Exception err = null;
            var done = new ManualResetEventSlim(false);
            BeginInvoke(new Action(() =>
            {
                try { result = f(); McpPublishState(); }
                catch (Exception ex) { err = ex; }
                finally { done.Set(); }
            }));
            if (!done.Wait(timeoutMs)) throw new TimeoutException("The CodeWalker UI thread didn't respond in " + (timeoutMs / 1000) + "s (a modal dialog may be open)");
            if (err != null) throw new Exception(err.Message, err);
            return result;
        }


        //---------------------------------------------------------------- windows

        private List<Form> McpForms()
        {
            return Application.OpenForms.Cast<Form>().Where(f => !f.IsDisposed).ToList();
        }

        private Form McpFindForm(string key)
        {
            if (string.IsNullOrEmpty(key) || key.Equals("world", StringComparison.OrdinalIgnoreCase)) return this;
            var forms = McpForms();
            int idx;
            if (int.TryParse(key, out idx)) return ((idx >= 0) && (idx < forms.Count)) ? forms[idx] : null;
            foreach (var f in forms) if (f.GetType().Name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0) return f;
            foreach (var f in forms) if ((f.Text ?? "").IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0) return f;
            return null;
        }

        private Renderer McpRendererOf(Form f)
        {
            if (f == this) return Renderer;
            if (f == null) return null;
            var t = f.GetType();
            const BindingFlags bf = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var fi = t.GetField("Renderer", bf);
            if (fi != null) return fi.GetValue(f) as Renderer;
            var pi = t.GetProperty("Renderer", bf);
            if (pi != null) return pi.GetValue(f, null) as Renderer;
            return null;
        }

        private List<object> McpWindowsInfo()
        {
            var res = new List<object>();
            var forms = McpForms();
            for (int i = 0; i < forms.Count; i++)
            {
                var f = forms[i];
                res.Add(new Dictionary<string, object> {
                    { "window", i },
                    { "type", f.GetType().Name },
                    { "title", f.Text },
                    { "visible", f.Visible },
                    { "state", f.WindowState.ToString() },
                    { "width", f.ClientSize.Width },
                    { "height", f.ClientSize.Height },
                    { "hasRenderer", McpRendererOf(f) != null },
                });
            }
            return res;
        }


        //---------------------------------------------------------------- tool registration

        private void McpRegisterTools()
        {
            if (mcpToolsRegistered) return;
            mcpToolsRegistered = true;
            Func<string, string, Dictionary<string, object>> S = McpSchema.Prop;

            mcp.AddTool("get_state",
                "Current state of CodeWalker: status bar text, view mode, camera (pivot, distance, heading, pitch, position), selected item, project summary (files, gtxd relationships) and the open windows.",
                McpSchema.Obj(), a => McpToolResult.FromJson(McpStateCached()));

            mcp.AddTool("list_windows",
                "List CodeWalker's open windows (World view, model windows, ...). The 'window' index/name can be passed to screenshot and set_camera.",
                McpSchema.Obj(), a => McpToolResult.FromJson(McpStateCached()["windows"]));

            mcp.AddTool("screenshot",
                "Take a screenshot. mode=view: just the rendered 3D scene of the window (copied from the render loop, works even if other windows cover it). " +
                "mode=window: the whole window including side panels and the status bar. window: 'world' (default), 'model', a window index from list_windows, or part of its title. " +
                "The window must not be minimised. Use wait_ms to let models/textures finish loading before the shot.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "window", S("string", "world (default) | model | index from list_windows | part of the title") },
                    { "mode", S("string", "view (default) or window") },
                    { "max_width", S("integer", "Downscale to this width (default 1280)") },
                    { "format", S("string", "png (default) or jpg") },
                    { "wait_ms", S("integer", "Wait this long before capturing (default 0, max 30000)") },
                }), a => McpScreenshot(a));

            mcp.AddTool("set_camera",
                "Move the camera of a window. The camera orbits a pivot: x/y/z set the pivot (what the camera looks at); distance is how far the camera is from the pivot (a tiny distance = first person); " +
                "heading is the compass direction the camera looks toward in degrees (0 = north/+Y, 90 = east/+X); pitch in degrees (negative = looking down, -90 = straight down). Anything omitted stays unchanged. " +
                "The change is applied immediately (no smoothing).",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "window", S("string", "world (default) | model | index | title part") },
                    { "x", S("number", "Pivot X") }, { "y", S("number", "Pivot Y") }, { "z", S("number", "Pivot Z") },
                    { "distance", S("number", "Distance from the pivot in metres") },
                    { "heading", S("number", "Compass heading in degrees") },
                    { "pitch", S("number", "Pitch in degrees (negative looks down)") },
                }), a => McpSetCamera(a));

            mcp.AddTool("list_options",
                "List UI options (checkboxes, combo boxes, numeric fields, toolbar toggles) of a window with their current values, e.g. 'Show ladders', 'Wireframe', 'HD textures', 'Render mode', the view mode combo.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "window", S("string", "world (default) | model | index | title part") },
                    { "filter", S("string", "Only options whose name or label contains this text") },
                }), a => McpListOptions(a));

            mcp.AddTool("set_option",
                "Set a UI option found by list_options (match by control name, or by its label text). value: true/false for toggles, text for combo boxes, a number for numeric fields.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "window", S("string", "world (default) | model | index | title part") },
                    { "name", S("string", "Control name or label") },
                    { "value", S("string", "New value") },
                }, "name", "value"), a => McpSetOption(a));

            mcp.AddTool("open_model",
                "Open a loose ydr/ydd/yft file in a new model window (with the game's textures and, if a project is open, the project's loose ytd + gtxd.meta chain). " +
                "Optionally give extra ytd files to use as external textures. Then use screenshot(window='model') and set_camera to look around.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "path", S("string", "Absolute path of the .ydr/.ydd/.yft") },
                    { "textures", new Dictionary<string, object> { { "type", "array" }, { "items", new Dictionary<string, object> { { "type", "string" } } }, { "description", "Optional .ytd files to load as external texture dictionaries" } } },
                }, "path"), a => McpOpenModel(a));

            mcp.AddTool("project_open",
                "Add files or whole folders to the CodeWalker project (same as the Project window's Open Files / Open Folder, including gtxd.meta discovery). Large folders can take a while.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "paths", new Dictionary<string, object> { { "type", "array" }, { "items", new Dictionary<string, object> { { "type", "string" } } }, { "description", "Files and/or folders (folders are searched recursively)" } } },
                }, "paths"), a => McpProjectOpen(a));

            mcp.AddTool("project_reload",
                "Re-read all files of the current project from disk (like the Reload button in the Project window) so changes made outside CodeWalker are picked up, and re-apply gtxd.meta. Unsaved edits made inside CodeWalker are discarded.",
                McpSchema.Obj(), a => McpProjectReload());

            mcp.AddTool("diagnose",
                "Check the files of the open project for map problems and return them as a list (check, severity, file, name, position, text). " +
                "Checks: 'lod' (LOD hierarchy: parentIndex out of range, wrong parent level, missing 'LOD in parent ymap' flag, numChildren, children split over ymaps, lodDist gaps/overlaps) " +
                "'assets' (archetypes no ytyp defines, missing models, texture dictionaries and textures), 'duplicates' (the same model twice in one spot, coplanar faces of different entities = z-fighting), " +
                "'textures' (gtxd cycles / missing parents, ytd over 16 MB, no mips, non power of two, alpha shader on a texture without alpha), 'collision' (ybn count, ybn materials missing from materials.dat, ybn nothing stands in, large models with no collision), " +
                "'lights' (never-on lights, a culling plane that cuts the light itself, likely leaks, black vertex colours with no light near) and 'bounds' (ymap extents that don't cover the entities, archetype bounding box smaller than the model). Optionally restrict to a place with x, y, z and radius.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "checks", new Dictionary<string, object> { { "type", "array" }, { "items", new Dictionary<string, object> { { "type", "string" } } }, { "description", "Which checks to run: lod, assets, duplicates, textures, collision, lights, bounds, mlo, ydd, lodmesh (default: all but lodmesh, which is slow)" } } },
                    { "x", S("number", "Centre of the area (GTA coordinates), with y, z and radius") },
                    { "y", S("number", "") },
                    { "z", S("number", "") },
                    { "radius", S("number", "Only problems within this distance of the centre (problems without a position are kept)") },
                    { "min_severity", S("string", "info, warning or error (default info)") },
                    { "limit", S("integer", "Maximum number of problems returned (default 500); the summary always has the totals") },
                }), a => McpDiagnose(a));

            mcp.AddTool("list_lights",
                "List the lights (LightAttributes) of the models of the open project's ymap entities near a point: model, light index, type, colour, intensity, falloff, decoded flags, culling plane, hours it is on, fade distances, world position. " +
                "Without x, y, z the camera position is the centre. Use model to look at one model's lights.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "x", S("number", "Centre X (GTA coordinates), with y and z") }, { "y", S("number", "Centre Y") }, { "z", S("number", "Centre Z") },
                    { "radius", S("number", "Metres around the centre (default 100)") },
                    { "model", S("string", "Only lights of this archetype / model name") },
                    { "limit", S("integer", "Maximum number of lights returned, nearest first (default 200)") },
                }), a => McpListLights(a));

            mcp.AddTool("light_leaks",
                "Check where lights shine through walls: shoots 256 rays from each light up to its falloff against the loaded collision. Returns per light the rays stopped by a surface, how many of them go on through it (leaking) or are cut by the light's culling plane (culled), " +
                "the leak fraction and some points where leaking rays enter a surface. Select lights with model (+ index) or with x, y, z, radius (at most 20 lights per call). Needs the collision around the lights to be loaded: move the camera there first.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "model", S("string", "Archetype / model name") }, { "index", S("integer", "Light index in the model (default: all its lights)") },
                    { "x", S("number", "Centre X (also picks the nearest placement of the model)") }, { "y", S("number", "Centre Y") }, { "z", S("number", "Centre Z") },
                    { "radius", S("number", "Metres around the centre (default 30)") },
                }), a => McpLightLeaks(a));

            mcp.AddTool("set_light",
                "Edit a light of a project model: falloff, intensity, flags, time_flags, culling plane (plane='ceiling' sets it from the first surface straight above the lamp, plane='clear' removes it, or give cull_nx, cull_ny, cull_nz and cull_offset). " +
                "The model is the archetype name; x, y, z pick the nearest placement for 'ceiling'. save=true writes the project's own ydr / yft / ydd back to disk (files of the game are refused).",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "model", S("string", "Archetype / model name") }, { "index", S("integer", "Light index in the model") },
                    { "x", S("number", "Near X (picks the placement)") }, { "y", S("number", "Near Y") }, { "z", S("number", "Near Z") },
                    { "falloff", S("number", "New falloff in metres") }, { "intensity", S("number", "New intensity") },
                    { "flags", S("integer", "New flags value (a number)") }, { "time_flags", S("integer", "New TimeFlags value (low 12 bits AM hours, next 12 PM hours)") },
                    { "plane", S("string", "ceiling | clear") },
                    { "cull_nx", S("number", "Culling plane normal X (model space)") }, { "cull_ny", S("number", "Normal Y") }, { "cull_nz", S("number", "Normal Z") }, { "cull_offset", S("number", "Culling plane offset") },
                    { "save", S("boolean", "Write the model file to disk (default false)") },
                }, "model", "index"), a => McpSetLight(a));

            mcp.AddTool("time_of_day",
                "Time of day of the world view. hour (0-24, e.g. 13.5) sets it; run=true makes time pass (run=false stops it), speed sets how fast in game minutes per second (the app's own range is about 0.03 to 128); " +
                "weather picks a weather type by name (see 'weathers' in the answer). With no arguments it only reports the current time, whether it runs, the speed and the weather.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "hour", S("number", "Hour of the day, 0-24 (12 = noon, 20 = sunset, 0 = midnight)") },
                    { "run", S("boolean", "true: let time pass; false: stop it") },
                    { "speed", S("number", "Game minutes per second while time runs") },
                    { "weather", S("string", "Weather type name, e.g. EXTRASUNNY, CLEAR, OVERCAST, RAIN") },
                }), a => McpTimeOfDay(a));

            mcp.AddTool("light_view",
                "Look at lights in the world view: model + index (as in list_lights; x, y, z pick the nearest placement) select that light and move the camera to it; only=true renders only that light " +
                "(no sun, no ambient, no other lamps); cull=false switches every light's culling plane off (cull=true back on) to compare before / after; shapes shows the falloff sphere / cone / culling plane of the selected light; no_sun. " +
                "Without model it only changes the switches. Returns the state of the switches.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "model", S("string", "Archetype / model name of the light's model") }, { "index", S("integer", "Light index in the model") },
                    { "x", S("number", "Near X (picks the placement)") }, { "y", S("number", "Near Y") }, { "z", S("number", "Near Z") },
                    { "hour", S("number", "Also set the time of day (0-24)") },
                    { "only", S("boolean", "Only the selected light lights the scene") }, { "cull", S("boolean", "false: ignore culling planes of all lights; true: use them") },
                    { "shapes", S("boolean", "Show the shape of the selected light") }, { "no_sun", S("boolean", "Sun off (ambient and lamps only)") },
                }), a => McpLightView(a));

            mcp.AddTool("render_mode",
                "Set the world view's Render mode, including the vertex lighting views ('Ambient: natural (R)', 'Ambient: artificial (G)', 'Ambient: result' = texture x ambient only, 'Black vertices' = vertices with R and G < 5 in magenta; they need deferred shading). " +
                "Short names work: default, natural, artificial, ambient, black. Optionally also hour (0-24, sets the time of day) and no_sun (true: only ambient and lamps).",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "mode", S("string", "A Render mode item or a short name; omit to only list the modes") },
                    { "hour", S("number", "Time of day in hours, 0-24") },
                    { "no_sun", S("boolean", "Turn the sun / moon light off or on") },
                }), a => McpRenderMode(a));

            RegisterRenderLookMcp(mcp);
            McpFileTools.Register(mcp, () => gameFileCache);
        }


        //---------------------------------------------------------------- state

        private static float McpDeg(float rad) { return rad * 180.0f / (float)Math.PI; }
        private static string McpV(Vector3 v) { return v.X.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ", " + v.Y.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ", " + v.Z.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture); }

        private Dictionary<string, object> McpCameraInfo(Form f)
        {
            var rnd = McpRendererOf(f);
            if (rnd == null) return null;
            var cam = rnd.camera;
            var vd = cam.ViewDirection;
            var d = new Dictionary<string, object>();
            d["pivot"] = (cam.FollowEntity != null) ? McpV(cam.FollowEntity.Position) : null;
            d["distance"] = cam.CurrentDistance;
            d["position"] = McpV(cam.Position);
            d["heading"] = McpDeg((float)Math.Atan2(vd.X, vd.Y));
            d["pitch"] = McpDeg((float)Math.Asin(Math.Max(-1.0, Math.Min(1.0, vd.Z))));
            d["fov"] = McpDeg(cam.FieldOfView);
            return d;
        }

        private Dictionary<string, object> McpGetState()
        {
            var d = new Dictionary<string, object>();
            d["gameCacheLoaded"] = (gameFileCache != null) && gameFileCache.IsInited;
            d["status"] = StatusLabel.Text;
            d["stats"] = StatsLabel.Text;
            d["viewMode"] = ViewModeComboBox.Text;
            d["camera"] = McpCameraInfo(this);
            try
            {
                float h = Renderer.timeofday;
                int mins = (int)Math.Round(h * 60.0) % (24 * 60);
                d["timeOfDay"] = Math.Round(h, 2); //hours, 0-24
                d["time"] = new Dictionary<string, object> {
                    { "hour", Math.Round(h, 2) }, { "clock", (mins / 60).ToString("00") + ":" + (mins % 60).ToString("00") },
                    { "running", Renderer.timerunning }, { "minutesPerSecond", Math.Round(Renderer.timespeed, 3) }, { "weather", WeatherComboBox.Text },
                }; //set it with the time_of_day tool
            }
            catch { }

            var sel = new Dictionary<string, object>();
            sel["name"] = SelectionNameTextBox.Text;
            try { if (SelectedItem.EntityDef != null) sel["entityPosition"] = McpV(SelectedItem.EntityDef.Position); } catch { }
            d["selection"] = sel;

            var proj = new Dictionary<string, object>();
            var pf = ProjectForm?.CurrentProjectFile;
            proj["open"] = pf != null;
            if (pf != null)
            {
                proj["name"] = pf.Name;
                proj["ymap"] = pf.YmapFiles.Count; proj["ytyp"] = pf.YtypFiles.Count; proj["ybn"] = pf.YbnFiles.Count;
                proj["ynd"] = pf.YndFiles.Count; proj["ynv"] = pf.YnvFiles.Count;
                proj["ydr"] = pf.YdrFiles.Count; proj["ydd"] = pf.YddFiles.Count; proj["yft"] = pf.YftFiles.Count; proj["ytd"] = pf.YtdFiles.Count;
            }
            proj["gtxdRelationships"] = gameFileCache?.ProjectTxdRelationshipCount ?? 0;
            d["project"] = proj;
            d["windows"] = McpWindowsInfo();
            d["mcpPort"] = mcp?.Port;
            return d;
        }


        //---------------------------------------------------------------- screenshot

        private class McpShotTarget { public Form Form; public Renderer Renderer; public string Title; }

        private static byte[] McpEncode(System.Drawing.Bitmap src, int maxw, string fmt, out int w, out int h, out string mime)
        {
            w = src.Width; h = src.Height;
            System.Drawing.Bitmap bmp = src;
            bool scaled = false;
            if ((maxw > 0) && (src.Width > maxw))
            {
                w = maxw;
                h = Math.Max(1, (int)Math.Round((double)src.Height * maxw / src.Width));
                bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(src, 0, 0, w, h);
                }
                scaled = true;
            }
            try
            {
                using (var ms = new MemoryStream())
                {
                    if (fmt == "jpg" || fmt == "jpeg")
                    {
                        mime = "image/jpeg";
                        var enc = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
                        var ps = new System.Drawing.Imaging.EncoderParameters(1);
                        ps.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
                        bmp.Save(ms, enc, ps);
                    }
                    else
                    {
                        mime = "image/png";
                        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    }
                    return ms.ToArray();
                }
            }
            finally
            {
                if (scaled) bmp.Dispose();
            }
        }

        //Composites the 3D frame with the form's child controls (panels, toolbars, status bar), since the swap chain
        //is drawn under the controls. When the 3D view has its own panel (IDXHost) the frame goes at that panel's place, and the
        //controls that float over it are drawn on top, relative to it.
        private System.Drawing.Bitmap McpComposeWindow(Form form, System.Drawing.Bitmap frame)
        {
            var cs = form.ClientSize;
            var bmp = new System.Drawing.Bitmap(cs.Width, cs.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var host = (form as IDXHost)?.RenderControl;
            if (host == form) host = null;
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.Clear(System.Drawing.Color.Black);
                if (host != null)
                {
                    var o = form.PointToClient(host.PointToScreen(System.Drawing.Point.Empty));
                    g.DrawImage(frame, o.X, o.Y, host.ClientSize.Width, host.ClientSize.Height);
                }
                else
                {
                    g.DrawImage(frame, 0, 0, cs.Width, cs.Height);
                }
                McpComposeChildren(g, form, System.Drawing.Point.Empty, host);
            }
            return bmp;
        }

        private static void McpComposeChildren(System.Drawing.Graphics g, Control parent, System.Drawing.Point offset, Control host)
        {
            for (int i = parent.Controls.Count - 1; i >= 0; i--) //last child is the bottom-most
            {
                var c = parent.Controls[i];
                if (!c.Visible || (c.Width <= 0) || (c.Height <= 0)) continue;
                var at = new System.Drawing.Point(offset.X + c.Left, offset.Y + c.Top);
                if (c == host) //the frame is already drawn: only what floats over it
                {
                    McpComposeChildren(g, c, at, null);
                    continue;
                }
                if ((c.BackColor == System.Drawing.Color.Transparent) && (c.Dock == DockStyle.Fill)) continue;
                try
                {
                    using (var cb = new System.Drawing.Bitmap(c.Width, c.Height))
                    {
                        c.DrawToBitmap(cb, new System.Drawing.Rectangle(0, 0, c.Width, c.Height));
                        g.DrawImage(cb, at);
                    }
                }
                catch { }
            }
        }

        private McpToolResult McpScreenshot(McpArgs a)
        {
            var key = a.GetString("window");
            var mode = (a.GetString("mode", "view") ?? "view").ToLowerInvariant();
            int maxw = a.GetInt("max_width", 1280);
            var fmt = (a.GetString("format", "png") ?? "png").ToLowerInvariant();
            int wait = Math.Min(30000, Math.Max(0, a.GetInt("wait_ms", 0)));
            if (wait > 0) Thread.Sleep(wait);

            var target = McpUi(() =>
            {
                var f = McpFindForm(key);
                if (f == null) throw new ArgumentException("No such window: " + key + " (see list_windows)");
                var r = McpRendererOf(f);
                if (r == null) throw new ArgumentException("Window '" + f.Text + "' (" + f.GetType().Name + ") has no 3D view to capture");
                if (f.WindowState == FormWindowState.Minimized) throw new InvalidOperationException("Window '" + f.Text + "' is minimised, so it isn't rendering");
                return new McpShotTarget { Form = f, Renderer = r, Title = f.Text };
            });

            var task = target.Renderer.DXMan.CaptureNextFrame();
            if (!task.Wait(8000)) throw new TimeoutException("No frame was rendered within 8s (window minimised, hidden or still starting?)");
            var frame = task.Result;
            System.Drawing.Bitmap final = frame;
            try
            {
                if (mode == "window")
                {
                    final = McpUi(() => McpComposeWindow(target.Form, frame));
                }
                int w, h; string mime;
                var bytes = McpEncode(final, maxw, fmt, out w, out h, out mime);
                var res = McpToolResult.FromText("Screenshot of '" + target.Title + "' (" + mode + "), " + w + "x" + h + (final.Width != w ? " (downscaled from " + final.Width + "x" + final.Height + ")" : ""));
                res.Add(McpContent.FromImage(bytes, mime));
                return res;
            }
            finally
            {
                if (!ReferenceEquals(final, frame)) final.Dispose();
                frame.Dispose();
            }
        }


        //---------------------------------------------------------------- camera

        private McpToolResult McpSetCamera(McpArgs a)
        {
            var key = a.GetString("window");
            return McpToolResult.FromJson(McpUi(() =>
            {
                var f = McpFindForm(key);
                var rnd = McpRendererOf(f);
                if (rnd == null) throw new ArgumentException("No 3D window: " + key);
                var cam = rnd.camera;
                var fe = cam.FollowEntity;
                if (fe == null) throw new InvalidOperationException("This camera has no pivot entity");

                var pos = fe.Position;
                if (a.GetDouble("x").HasValue) pos.X = (float)a.GetDouble("x").Value;
                if (a.GetDouble("y").HasValue) pos.Y = (float)a.GetDouble("y").Value;
                if (a.GetDouble("z").HasValue) pos.Z = (float)a.GetDouble("z").Value;
                fe.Position = pos;

                if (a.GetDouble("distance").HasValue)
                {
                    cam.TargetDistance = Math.Max(0.00001f, (float)a.GetDouble("distance").Value);
                    cam.CurrentDistance = cam.TargetDistance;
                    cam.UpdateProj = true;
                }

                if (a.GetDouble("heading").HasValue || a.GetDouble("pitch").HasValue)
                {
                    var vd = cam.ViewDirection;
                    double h = a.GetDouble("heading") ?? (Math.Atan2(vd.X, vd.Y) * 180.0 / Math.PI);
                    double p = a.GetDouble("pitch") ?? (Math.Asin(Math.Max(-1.0, Math.Min(1.0, vd.Z))) * 180.0 / Math.PI);
                    p = Math.Max(-89.0, Math.Min(89.0, p));
                    double hr = h * Math.PI / 180.0, pr = p * Math.PI / 180.0;
                    //direction the camera looks along (world), and the pivot->camera direction is its opposite
                    var look = new Vector3((float)(Math.Sin(hr) * Math.Cos(pr)), (float)(Math.Cos(hr) * Math.Cos(pr)), (float)Math.Sin(pr));
                    var rdirLocal = MathCompat.Invert(fe.Orientation).Multiply(-look);
                    float ry = (float)Math.Asin(Math.Max(-1.0, Math.Min(1.0, rdirLocal.Y)));
                    float rx = (float)Math.Atan2(rdirLocal.X, -rdirLocal.Z);
                    cam.TargetRotation = new Vector3(rx, ry, cam.TargetRotation.Z);
                    cam.CurrentRotation = cam.TargetRotation;
                }

                //report where the camera will be once the next frame has been processed
                var result = new Dictionary<string, object>();
                result["pivot"] = McpV(fe.Position);
                result["distance"] = cam.TargetDistance;
                result["note"] = "applied; the camera matrices update on the next frame (take a screenshot or call get_state to confirm)";
                return result;
            }));
        }


        //---------------------------------------------------------------- options

        private class McpOpt
        {
            public string Name, Label, Type;
            public object Value;
            public List<string> Items;
            public Action<string> Set;
        }

        private static IEnumerable<Control> McpAllControls(Control root)
        {
            foreach (Control c in root.Controls)
            {
                yield return c;
                foreach (var cc in McpAllControls(c)) yield return cc;
            }
        }

        private static IEnumerable<ToolStripItem> McpAllItems(ToolStripItemCollection items)
        {
            foreach (ToolStripItem i in items)
            {
                yield return i;
                var dd = i as ToolStripDropDownItem;
                if ((dd != null) && dd.HasDropDownItems)
                {
                    foreach (var ii in McpAllItems(dd.DropDownItems)) yield return ii;
                }
            }
        }

        private static bool McpParseBool(string v)
        {
            v = (v ?? "").Trim().ToLowerInvariant();
            return (v == "true") || (v == "1") || (v == "yes") || (v == "on");
        }

        private List<McpOpt> McpEnumerateOptions(Form f)
        {
            var res = new List<McpOpt>();
            var controls = McpAllControls(f).ToList();
            foreach (var c in controls)
            {
                var cb = c as CheckBox;
                var rb = c as RadioButton;
                var combo = c as ComboBox;
                var num = c as NumericUpDown;
                if (cb != null)
                    res.Add(new McpOpt { Name = cb.Name, Label = cb.Text, Type = "checkbox", Value = cb.Checked, Set = v => cb.Checked = McpParseBool(v) });
                else if (rb != null)
                    res.Add(new McpOpt { Name = rb.Name, Label = rb.Text, Type = "radio", Value = rb.Checked, Set = v => { if (McpParseBool(v)) rb.Checked = true; } });
                else if (combo != null)
                {
                    var items = new List<string>();
                    foreach (var it in combo.Items) { if (items.Count >= 30) break; items.Add(Convert.ToString(it)); }
                    res.Add(new McpOpt
                    {
                        Name = combo.Name, Label = "", Type = "combobox", Value = combo.Text, Items = items,
                        Set = v =>
                        {
                            int idx = -1;
                            for (int i = 0; i < combo.Items.Count; i++) if (string.Equals(Convert.ToString(combo.Items[i]), v, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
                            if (idx >= 0) combo.SelectedIndex = idx; else combo.Text = v;
                        }
                    });
                }
                else if (num != null)
                    res.Add(new McpOpt { Name = num.Name, Label = "", Type = "number", Value = num.Value, Set = v => num.Value = Math.Max(num.Minimum, Math.Min(num.Maximum, decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture))) });

                var ts = c as ToolStrip;
                if (ts != null)
                {
                    foreach (var item in McpAllItems(ts.Items))
                    {
                        var tb = item as ToolStripButton;
                        var mi = item as ToolStripMenuItem;
                        var tcb = item as ToolStripComboBox;
                        if ((tb != null) && (tb.CheckOnClick || tb.Checked))
                            res.Add(new McpOpt { Name = tb.Name, Label = tb.Text + (string.IsNullOrEmpty(tb.ToolTipText) ? "" : " " + tb.ToolTipText), Type = "toolbar-toggle", Value = tb.Checked, Set = v => { if (tb.Checked != McpParseBool(v)) tb.PerformClick(); } });
                        else if ((mi != null) && (mi.CheckOnClick || mi.Checked))
                            res.Add(new McpOpt { Name = mi.Name, Label = mi.Text, Type = "menu-toggle", Value = mi.Checked, Set = v => { if (mi.Checked != McpParseBool(v)) mi.PerformClick(); } });
                        else if (tcb != null)
                        {
                            var items = new List<string>();
                            foreach (var it in tcb.Items) { if (items.Count >= 30) break; items.Add(Convert.ToString(it)); }
                            res.Add(new McpOpt
                            {
                                Name = tcb.Name, Label = "", Type = "toolbar-combobox", Value = tcb.Text, Items = items,
                                Set = v =>
                                {
                                    int idx = -1;
                                    for (int i = 0; i < tcb.Items.Count; i++) if (string.Equals(Convert.ToString(tcb.Items[i]), v, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
                                    if (idx >= 0) tcb.SelectedIndex = idx; else tcb.Text = v;
                                }
                            });
                        }
                    }
                }
            }
            return res.Where(o => !string.IsNullOrEmpty(o.Name)).ToList();
        }

        private McpToolResult McpListOptions(McpArgs a)
        {
            var key = a.GetString("window");
            var filter = a.GetString("filter");
            return McpToolResult.FromJson(McpUi(() =>
            {
                var f = McpFindForm(key);
                if (f == null) throw new ArgumentException("No such window: " + key);
                var list = new List<object>();
                foreach (var o in McpEnumerateOptions(f))
                {
                    if (!string.IsNullOrEmpty(filter) && (o.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) && ((o.Label ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                    var d = new Dictionary<string, object> { { "name", o.Name }, { "label", o.Label }, { "type", o.Type }, { "value", o.Value is decimal ? (object)Convert.ToDouble(o.Value) : o.Value } };
                    if (o.Items != null) d["items"] = o.Items;
                    list.Add(d);
                }
                return new Dictionary<string, object> { { "window", f.Text }, { "count", list.Count }, { "options", list } };
            }));
        }

        private McpToolResult McpSetOption(McpArgs a)
        {
            var key = a.GetString("window");
            var name = a.GetString("name");
            var value = a.GetString("value");
            return McpToolResult.FromJson(McpUi(() =>
            {
                var f = McpFindForm(key);
                if (f == null) throw new ArgumentException("No such window: " + key);
                var opts = McpEnumerateOptions(f);
                var hit = opts.Where(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hit.Count == 0) hit = opts.Where(o => string.Equals(o.Label, name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hit.Count == 0) hit = opts.Where(o => (o.Label ?? "").IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (hit.Count == 0) throw new ArgumentException("No option named '" + name + "' (see list_options)");
                if (hit.Count > 1) throw new ArgumentException("'" + name + "' is ambiguous: " + string.Join(", ", hit.Select(o => o.Name)));
                hit[0].Set(value);
                var after = McpEnumerateOptions(f).FirstOrDefault(o => o.Name == hit[0].Name);
                return new Dictionary<string, object> { { "name", hit[0].Name }, { "value", after?.Value is decimal ? (object)Convert.ToDouble(after.Value) : after?.Value } };
            }));
        }


        //---------------------------------------------------------------- model / project

        private McpToolResult McpOpenModel(McpArgs a)
        {
            var path = a.GetString("path");
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return McpToolResult.Error("File not found: " + path);
            var textures = a.GetStringList("textures");
            foreach (var t in textures) if (!File.Exists(t)) return McpToolResult.Error("Texture file not found: " + t);
            return McpToolResult.FromJson(McpUi(() =>
            {
                if ((gameFileCache == null) || !gameFileCache.IsInited) throw new InvalidOperationException("Game file cache isn't loaded yet");
                var name = Path.GetFileName(path);
                var ext = Path.GetExtension(path).ToLowerInvariant();
                var data = File.ReadAllBytes(path);
                var entry = new RpfResourceFileEntry();
                entry.Name = name;
                entry.NameLower = name.ToLowerInvariant();
                entry.ShortNameHash = JenkHash.GenHash(Path.GetFileNameWithoutExtension(entry.NameLower));
                JenkIndex.Ensure(Path.GetFileNameWithoutExtension(entry.NameLower));

                var form = new ModelForm(null, gameFileCache);
                form.Show();
                switch (ext)
                {
                    case ".ydr": { var f = new YdrFile(); f.RpfFileEntry = entry; f.Name = name; f.FilePath = path; f.Load(data); form.LoadModel(f); break; }
                    case ".ydd": { var f = new YddFile(); f.RpfFileEntry = entry; f.Name = name; f.FilePath = path; f.Load(data); form.LoadModels(f); break; }
                    case ".yft": { var f = new YftFile(); f.RpfFileEntry = entry; f.Name = name; f.FilePath = path; f.Load(data); form.LoadModel(f); break; }
                    default:
                        form.Close();
                        throw new ArgumentException("Unsupported model type: " + ext);
                }
                var loaded = new List<string>();
                foreach (var t in textures)
                {
                    form.LoadExternalTextureDict(t);
                    loaded.Add(Path.GetFileName(t));
                }
                var forms = McpForms();
                return new Dictionary<string, object> { { "window", forms.IndexOf(form) }, { "title", form.Text }, { "externalTextures", loaded } };
            }));
        }

        private McpToolResult McpProjectOpen(McpArgs a)
        {
            var paths = a.GetStringList("paths");
            if (paths.Count == 0) return McpToolResult.Error("paths is empty");
            var files = new List<string>();
            foreach (var p in paths)
            {
                if (Directory.Exists(p)) files.AddRange(Directory.GetFiles(p, "*", SearchOption.AllDirectories));
                else if (File.Exists(p)) files.Add(p);
                else return McpToolResult.Error("Not found: " + p);
            }
            var done = new System.Threading.Tasks.TaskCompletionSource<List<string>>();
            McpUi(() =>
            {
                ShowProjectForm();
                ProjectForm.OpenFiles(files.ToArray(), errs => done.TrySetResult(errs));
                return true;
            });
            //loading runs in the background inside CodeWalker; wait for it here, off the UI thread
            if (!done.Task.Wait(600000)) throw new TimeoutException("Loading didn't finish in 10 minutes (it may still be running, see get_state)");
            return McpToolResult.FromJson(McpUi(() =>
                new Dictionary<string, object> { { "requestedFiles", files.Count }, { "problems", done.Task.Result }, { "gtxdRelationships", gameFileCache?.ProjectTxdRelationshipCount ?? 0 }, { "status", StatusLabel.Text } }));
        }

        private McpToolResult McpDiagnose(McpArgs a)
        {
            var checks = a.GetStringList("checks");
            List<YmapFile> ymaps = null;
            List<YtypFile> ytyps = null;
            CodeWalker.Project.ProjectFileSet files = null;
            McpProjectRead(pf =>
            {
                ymaps = pf.YmapFiles.ToList();
                ytyps = pf.YtypFiles.ToList();
                files = CodeWalker.Project.ProjectFileSet.From(pf);
                return true;
            });
            //the checks only read the files: run them here, off the UI thread
            var found = CodeWalker.Project.ProjectDiagnostics.Run(ymaps, ytyps, gameFileCache, checks.Count > 0 ? checks : null, null, null, files);

            var cx = a.GetDouble("x");
            var cy = a.GetDouble("y");
            var cz = a.GetDouble("z");
            var radius = a.GetDouble("radius");
            if (radius.HasValue && cx.HasValue && cy.HasValue)
            {
                var c = new Vector3((float)cx.Value, (float)cy.Value, (float)(cz ?? 0));
                bool useZ = cz.HasValue;
                float r = (float)radius.Value;
                found = found.Where(p =>
                {
                    if (!p.Position.HasValue) return true;
                    var d = p.Position.Value - c;
                    if (!useZ) d.Z = 0;
                    return d.Length() <= r;
                }).ToList();
            }
            var minsev = (a.GetString("min_severity", "info") ?? "info").ToLowerInvariant();
            int min = (minsev == "error") ? 2 : (minsev == "warning") ? 1 : 0;
            found = found.Where(p => (int)p.Severity >= min).ToList();
            int limit = Math.Max(1, a.GetInt("limit", 500));

            var summary = new Dictionary<string, object>();
            foreach (var g in found.GroupBy(p => p.Check + " (" + p.Severity.ToString().ToLowerInvariant() + ")").OrderBy(g => g.Key)) summary[g.Key] = g.Count();
            var rows = new List<object>();
            foreach (var p in found.OrderByDescending(p => (int)p.Severity).ThenBy(p => p.Check).Take(limit))
            {
                rows.Add(new Dictionary<string, object> {
                    { "check", p.Check }, { "severity", p.Severity.ToString().ToLowerInvariant() }, { "file", p.File }, { "name", p.Name },
                    { "position", p.Position.HasValue ? McpV(p.Position.Value) : null }, { "text", p.Text },
                });
            }
            return McpToolResult.FromJson(new Dictionary<string, object> { { "total", found.Count }, { "returned", rows.Count }, { "summary", summary }, { "problems", rows } });
        }

        //---------------------------------------------------------------- lights

        private List<YmapFile> McpProjectYmaps()
        {
            return McpProjectRead(pf => pf.YmapFiles.ToList());
        }

        private static bool McpModelIs(Archetype arch, string model)
        {
            if ((arch == null) || string.IsNullOrEmpty(model)) return false;
            if (string.Equals(arch.Name, model, StringComparison.OrdinalIgnoreCase)) return true;
            return arch.Hash == JenkHash.GenHash(model.ToLowerInvariant());
        }

        private Dictionary<string, object> McpLightInfo(CodeWalker.Project.ProjectLightRow r)
        {
            var l = r.Light;
            var d = new Dictionary<string, object>();
            d["model"] = r.Archetype?.Name;
            d["index"] = r.Index;
            d["entity"] = r.Entity.Name;
            d["ymap"] = r.Entity.Ymap != null ? CodeWalker.Project.ProjectDiagnostics.ShortName(r.Entity.Ymap) : null;
            d["position"] = McpV(r.World);
            d["distance"] = Math.Round(r.Distance, 2);
            d["type"] = l.Type.ToString();
            d["colour"] = l.ColorR + ", " + l.ColorG + ", " + l.ColorB;
            d["intensity"] = l.Intensity;
            d["falloff"] = l.Falloff;
            d["falloffExponent"] = l.FalloffExponent;
            d["flagsValue"] = l.Flags;
            d["flags"] = CodeWalker.Project.Panels.LightsPanel.FlagsText(l.Flags);
            d["cullPlane"] = ((l.Flags & Renderer.LightFlagUseCullPlane) != 0) ? new Dictionary<string, object> { { "normal", McpV(l.CullingPlaneNormal) }, { "offset", l.CullingPlaneOffset } } : null;
            d["timeFlags"] = l.TimeFlags;
            d["hours"] = CodeWalker.Project.Panels.LightsPanel.HoursText(l.TimeFlags);
            d["fadeDistance"] = l.LightFadeDistance;
            d["shadowFadeDistance"] = l.ShadowFadeDistance;
            if (l.Type == LightType.Spot) { d["coneInner"] = l.ConeInnerAngle; d["coneOuter"] = l.ConeOuterAngle; }
            return d;
        }

        private McpToolResult McpListLights(McpArgs a)
        {
            var ymaps = McpProjectYmaps();
            var cx = a.GetDouble("x"); var cy = a.GetDouble("y"); var cz = a.GetDouble("z");
            Vector3 centre = (cx.HasValue && cy.HasValue && cz.HasValue) ? new Vector3((float)cx.Value, (float)cy.Value, (float)cz.Value) : camera.Position; //three floats: no need to ask the UI thread
            float radius = (float)(a.GetDouble("radius") ?? 100);
            string model = a.GetString("model");
            int pending;
            var rows = CodeWalker.Project.ProjectLightScan.CollectWait(ymaps, gameFileCache, centre, string.IsNullOrEmpty(model) ? radius : 1e7f, null, out pending, 10);
            if (!string.IsNullOrEmpty(model)) rows = rows.Where(r => McpModelIs(r.Archetype, model)).ToList();
            int limit = Math.Max(1, a.GetInt("limit", 200));
            var list = rows.OrderBy(r => r.Distance).Take(limit).Select(r => (object)McpLightInfo(r)).ToList();
            return McpToolResult.FromJson(new Dictionary<string, object> { { "centre", McpV(centre) }, { "total", rows.Count }, { "returned", list.Count }, { "modelsStillLoading", pending }, { "lights", list } });
        }

        //the lights a tool call talks about: one model's (nearest placement), or everything in an area
        private List<CodeWalker.Project.ProjectLightRow> McpSelectLights(McpArgs a, double defaultRadius, out int pending)
        {
            var ymaps = McpProjectYmaps();
            string model = a.GetString("model");
            var cx = a.GetDouble("x"); var cy = a.GetDouble("y"); var cz = a.GetDouble("z");
            Vector3? near = (cx.HasValue && cy.HasValue && cz.HasValue) ? new Vector3((float)cx.Value, (float)cy.Value, (float)cz.Value) : (Vector3?)null;
            pending = 0;
            if (!string.IsNullOrEmpty(model))
            {
                YmapEntityDef best = null;
                float bd = float.MaxValue;
                foreach (var y in ymaps)
                {
                    if (y.AllEntities == null) continue;
                    foreach (var e in y.AllEntities)
                    {
                        if ((e == null) || !McpModelIs(e.Archetype, model)) continue;
                        float d = near.HasValue ? (e.Position - near.Value).Length() : 0;
                        if ((best == null) || (d < bd)) { best = e; bd = d; }
                    }
                }
                if (best == null) throw new InvalidOperationException("No entity of the project uses the model '" + model + "'");
                var rows = CodeWalker.Project.ProjectLightScan.CollectWait(ymaps, gameFileCache, best.Position, 0, best, out pending, 10);
                if (a.Has("index")) { int idx = a.GetInt("index", 0); rows = rows.Where(r => r.Index == idx).ToList(); }
                return rows;
            }
            Vector3 centre = near ?? camera.Position;
            float radius = (float)(a.GetDouble("radius") ?? defaultRadius);
            return CodeWalker.Project.ProjectLightScan.CollectWait(ymaps, gameFileCache, centre, radius, null, out pending, 10);
        }

        private McpToolResult McpLightLeaks(McpArgs a)
        {
            int pending;
            var rows = McpSelectLights(a, 30, out pending);
            int cap = 20;
            var res = new List<object>();
            foreach (var r in rows.OrderBy(r => r.Distance).Take(cap))
            {
                var row = r;
                var lr = McpData(() => ComputeLightLeaks(row.Entity, row.Light), 120000, "mcp-leaks"); //ray casts: off the UI thread
                var d = McpLightInfo(row);
                d["rays"] = lr.Rays; d["hitWithinFalloff"] = lr.Blocked; d["leaking"] = lr.Leaking; d["culled"] = lr.Culled; d["free"] = lr.Free; d["noHit"] = lr.NoHit;
                d["leakFraction"] = (lr.Blocked > 0) ? Math.Round((double)lr.Leaking / lr.Blocked, 3) : 0.0;
                d["leakPoints"] = lr.LeakPoints.Take(12).Select(p => (object)McpV(p)).ToList();
                if (lr.NoHit == lr.Rays) d["note"] = "no collision was found around the light: it isn't loaded here, move the camera close to it";
                res.Add(d);
            }
            return McpToolResult.FromJson(new Dictionary<string, object> { { "lights", rows.Count }, { "returned", res.Count }, { "modelsStillLoading", pending }, { "results", res } });
        }

        private McpToolResult McpTimeOfDay(McpArgs a)
        {
            return McpToolResult.FromJson(McpUi(() => TimeOfDayApply(a)));
        }

        private McpToolResult McpLightView(McpArgs a)
        {
            CodeWalker.Project.ProjectLightRow row = null;
            if (a.Has("model"))
            {
                int pending;
                var rows = McpSelectLights(a, 0, out pending);
                if (rows.Count == 0) throw new InvalidOperationException("The model has no light with that index" + (pending > 0 ? " (its model is still loading, try again)" : ""));
                row = rows[0];
            }
            return McpToolResult.FromJson(McpUi(() =>
            {
                if (a.GetDouble("hour").HasValue) TimeOfDayApply(a); //the same hour switch as the time_of_day tool
                return LightViewApply(a, row);
            }));
        }

        private McpToolResult McpSetLight(McpArgs a)
        {
            int pending;
            var rows = McpSelectLights(a, 0, out pending);
            if (rows.Count == 0) throw new InvalidOperationException("The model has no light with that index" + (pending > 0 ? " (its model is still loading, try again)" : ""));
            var row = rows[0];
            var info = McpUi(() =>
            {
                var l = row.Light;
                var changed = new List<string>();
                if (a.GetDouble("falloff").HasValue) { l.Falloff = (float)a.GetDouble("falloff").Value; changed.Add("falloff"); }
                if (a.GetDouble("intensity").HasValue) { l.Intensity = (float)a.GetDouble("intensity").Value; changed.Add("intensity"); }
                if (a.GetDouble("flags").HasValue) { l.Flags = (uint)a.GetDouble("flags").Value; changed.Add("flags"); }
                if (a.GetDouble("time_flags").HasValue) { l.TimeFlags = (uint)a.GetDouble("time_flags").Value; changed.Add("time_flags"); }
                string plane = (a.GetString("plane") ?? "").ToLowerInvariant();
                if (plane == "clear")
                {
                    l.Flags &= ~Renderer.LightFlagUseCullPlane; l.CullingPlaneNormal = Vector3.Zero; l.CullingPlaneOffset = 0; changed.Add("plane cleared");
                }
                else if (plane == "ceiling")
                {
                    string err;
                    if (!SetLightPlaneFromRay(row.Entity, l, new Ray(row.World, Vector3.UnitZ), out err)) throw new InvalidOperationException(err);
                    changed.Add("plane from ceiling");
                }
                else if (!string.IsNullOrEmpty(plane)) throw new InvalidOperationException("plane must be ceiling or clear");
                if (a.GetDouble("cull_nx").HasValue || a.GetDouble("cull_ny").HasValue || a.GetDouble("cull_nz").HasValue)
                {
                    l.CullingPlaneNormal = new Vector3((float)(a.GetDouble("cull_nx") ?? l.CullingPlaneNormal.X), (float)(a.GetDouble("cull_ny") ?? l.CullingPlaneNormal.Y), (float)(a.GetDouble("cull_nz") ?? l.CullingPlaneNormal.Z));
                    l.Flags |= Renderer.LightFlagUseCullPlane; changed.Add("cull normal");
                }
                if (a.GetDouble("cull_offset").HasValue) { l.CullingPlaneOffset = (float)a.GetDouble("cull_offset").Value; l.Flags |= Renderer.LightFlagUseCullPlane; changed.Add("cull offset"); }
                l.UpdateRenderable = true;
                var model = ModelFileOf(row.Archetype);
                if (model != null) lightEditedModels.Add(model);
                if (lightToolsActive && (lightToolsItem.DrawableLight == l)) { LightToolsRefreshShapes(); LightToolsRefreshLeaks(); SelExtensionPropertyGrid.Refresh(); }
                string saved = null;
                bool ok = false;
                if (a.GetBool("save") == true)
                {
                    if (model == null) saved = "can't find the model file";
                    else ok = SaveModelFile(model, out saved);
                }
                var d = McpLightInfo(row);
                d["changed"] = changed;
                if (saved != null) { d["saved"] = ok; d["saveMessage"] = saved; }
                else d["saved"] = false;
                return d;
            }, 60000);
            return McpToolResult.FromJson(info);
        }

        private McpToolResult McpRenderMode(McpArgs a)
        {
            var info = McpUi(() =>
            {
                var items = RenderModeComboBox.Items.Cast<object>().Select(x => x.ToString()).ToList();
                string mode = a.GetString("mode");
                if (!string.IsNullOrEmpty(mode))
                {
                    var alias = new Dictionary<string, string> {
                        { "default", "Default" }, { "natural", "Ambient: natural (R)" }, { "artificial", "Ambient: artificial (G)" }, { "ambient", "Ambient: result" }, { "result", "Ambient: result" }, { "black", "Black vertices" },
                    };
                    string want;
                    if (!alias.TryGetValue(mode.ToLowerInvariant(), out want)) want = mode;
                    int idx = items.FindIndex(s => string.Equals(s, want, StringComparison.OrdinalIgnoreCase));
                    if (idx < 0) idx = items.FindIndex(s => s.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (idx < 0) throw new InvalidOperationException("Unknown render mode '" + mode + "'. Available: " + string.Join(", ", items));
                    RenderModeComboBox.SelectedIndex = idx;
                }
                if (a.GetDouble("hour").HasValue) LightToolsSetTime((int)Math.Round(Math.Max(0, Math.Min(24, a.GetDouble("hour").Value)) * 60));
                if (a.GetBool("no_sun").HasValue) lightNoSunCheck.Checked = a.GetBool("no_sun").Value;
                return new Dictionary<string, object> {
                    { "mode", RenderModeComboBox.Text }, { "modes", items }, { "deferred", Renderer.shaders.deferred }, { "noSun", Renderer.nosun },
                    { "hour", Math.Round(Renderer.timeofday, 2) },
                    { "note", (RenderModeComboBox.Text.StartsWith("Ambient") || RenderModeComboBox.Text.StartsWith("Black")) && !Renderer.shaders.deferred ? "the vertex lighting views only work with deferred shading" : null },
                };
            });
            return McpToolResult.FromJson(info);
        }

        private McpToolResult McpProjectReload()
        {
            var done = new System.Threading.Tasks.TaskCompletionSource<List<string>>();
            McpUi(() =>
            {
                if ((ProjectForm == null) || !ProjectForm.IsProjectLoaded) throw new InvalidOperationException("No project is open (use project_open first)");
                ProjectForm.ReloadFromDisk(true, errs => done.TrySetResult(errs));
                return true;
            });
            //reloading runs in the background inside CodeWalker; wait for it here, off the UI thread
            if (!done.Task.Wait(600000)) throw new TimeoutException("Reloading didn't finish in 10 minutes (it may still be running, see get_state)");
            return McpToolResult.FromJson(McpUi(() =>
                new Dictionary<string, object> { { "problems", done.Task.Result }, { "gtxdRelationships", gameFileCache?.ProjectTxdRelationshipCount ?? 0 }, { "status", StatusLabel.Text } }));
        }
    }
}
