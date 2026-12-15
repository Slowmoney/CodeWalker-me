using CodeWalker.Forms;
using CodeWalker.GameFiles;
using CodeWalker.Mcp;
using CodeWalker.Properties;
using CodeWalker.Rendering;
using SharpDX;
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

        private T McpUi<T>(Func<T> f, int timeoutMs = 20000)
        {
            if (!IsHandleCreated || IsDisposed) throw new InvalidOperationException("CodeWalker window isn't available");
            T result = default(T);
            Exception err = null;
            var done = new ManualResetEventSlim(false);
            BeginInvoke(new Action(() =>
            {
                try { result = f(); }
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
                McpSchema.Obj(), a => McpToolResult.FromJson(McpUi(() => McpGetState())));

            mcp.AddTool("list_windows",
                "List CodeWalker's open windows (World view, model windows, ...). The 'window' index/name can be passed to screenshot and set_camera.",
                McpSchema.Obj(), a => McpToolResult.FromJson(McpUi(() => McpWindowsInfo())));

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
                "and 'assets' (archetypes no ytyp defines, missing models, texture dictionaries and textures). Optionally restrict to a place with x, y, z and radius.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "checks", new Dictionary<string, object> { { "type", "array" }, { "items", new Dictionary<string, object> { { "type", "string" } } }, { "description", "Which checks to run: lod, assets (default: all)" } } },
                    { "x", S("number", "Centre of the area (GTA coordinates), with y, z and radius") },
                    { "y", S("number", "") },
                    { "z", S("number", "") },
                    { "radius", S("number", "Only problems within this distance of the centre (problems without a position are kept)") },
                    { "min_severity", S("string", "info, warning or error (default info)") },
                    { "limit", S("integer", "Maximum number of problems returned (default 500); the summary always has the totals") },
                }), a => McpDiagnose(a));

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
            try { d["timeOfDay"] = Renderer.timeofday; } catch { }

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
        //covers the whole client area and the controls are drawn over it.
        private System.Drawing.Bitmap McpComposeWindow(Form form, System.Drawing.Bitmap frame)
        {
            var cs = form.ClientSize;
            var bmp = new System.Drawing.Bitmap(cs.Width, cs.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.Clear(System.Drawing.Color.Black);
                g.DrawImage(frame, 0, 0, cs.Width, cs.Height);
                for (int i = form.Controls.Count - 1; i >= 0; i--) //last child is the bottom-most
                {
                    var c = form.Controls[i];
                    if (!c.Visible || (c.Width <= 0) || (c.Height <= 0)) continue;
                    if ((c.BackColor == System.Drawing.Color.Transparent) && (c.Dock == DockStyle.Fill)) continue;
                    try
                    {
                        using (var cb = new System.Drawing.Bitmap(c.Width, c.Height))
                        {
                            c.DrawToBitmap(cb, new System.Drawing.Rectangle(0, 0, c.Width, c.Height));
                            g.DrawImage(cb, c.Location);
                        }
                    }
                    catch { }
                }
            }
            return bmp;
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
                    var rdirLocal = Quaternion.Invert(fe.Orientation).Multiply(-look);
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
            McpUi(() =>
            {
                if ((ProjectForm == null) || !ProjectForm.IsProjectLoaded) throw new InvalidOperationException("No project is open (use project_open first)");
                ymaps = ProjectForm.CurrentProjectFile.YmapFiles.ToList();
                ytyps = ProjectForm.CurrentProjectFile.YtypFiles.ToList();
                return true;
            });
            //the checks only read the files: run them here, off the UI thread
            var found = CodeWalker.Project.ProjectDiagnostics.Run(ymaps, ytyps, gameFileCache, checks.Count > 0 ? checks : null, null, null);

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
