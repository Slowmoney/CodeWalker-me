using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.World;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace CodeWalker
{
    public partial class WorldForm
    {
        //Tools for the selected drawable light (selection mode "Drawable Light"): which way it leaks through the walls, and a culling plane
        //set from the surface above it (ceiling) or from the surface in the middle of the screen (wall). The edit is live; "Save model" writes it
        //to the project's ydr / yft / ydd.

        private Panel lightToolsPanel;
        private Label lightToolsLabel;
        private CheckBox lightLeaksCheck;
        private CheckBox lightShapesCheck;
        private CheckBox lightOnlyCheck;
        private CheckBox lightCullOffCheck;
        private CheckBox optShapes, optOnly, optNoSun, optCullOff; //the same switches in Options > Lighting
        private bool lightOptSync;
        private CheckBox lightNoSunCheck;
        private NumericUpDown lightFalloffBox;
        private NumericUpDown lightIntensityBox;
        private bool lightToolsUpdating;
        private MapSelection lightToolsItem;      //MapSelection is a struct: lightToolsActive says whether it holds a light
        private bool lightToolsActive;
        private readonly HashSet<GameFile> lightEditedModels = new HashSet<GameFile>();

        private const int LightLeakRays = 256;

        public Vector3 CameraPosition { get { return camera.Position; } }

        /// <summary>Selects a drawable light of an entity (selection mode "Drawable Light") and goes there; used by the lights list</summary>
        public void SelectDrawableLight(YmapEntityDef ent, Archetype arch, DrawableBase drawable, LightAttributes light, Vector3 worldPosition)
        {
            if ((ent == null) || (light == null)) return;
            SetSelectionMode("Drawable Light");
            var sel = new MapSelection { EntityDef = ent, Archetype = arch, Drawable = drawable, DrawableLight = light };
            SelectItem(sel);
            GoToPosition(worldPosition);
        }

        private void InitLightTools()
        {
            lightToolsPanel = new Panel { Dock = DockStyle.Bottom, Height = 262, Visible = false };
            int y = 2;
            lightShapesCheck = new CheckBox { Text = "Show falloff sphere / spot cone / culling plane (dark side hatched)", Left = 4, Top = y, Width = 200, Height = 32, AutoSize = false, Checked = true };
            lightShapesCheck.CheckedChanged += (s, e) => LightToolsRefreshShapes();
            y += 34;
            lightLeaksCheck = new CheckBox { Text = "Show leaks (red: lights through a surface, green: culled)", Left = 4, Top = y, Width = 200, Height = 32, AutoSize = false };
            lightLeaksCheck.CheckedChanged += (s, e) => LightToolsRefreshLeaks();
            y += 34;
            lightOnlyCheck = new CheckBox { Text = "Only this light (no sun, no ambient, no other lamps)", Left = 4, Top = y, Width = 200, Height = 32, AutoSize = false };
            lightOnlyCheck.CheckedChanged += (s, e) => LightToolsApplyOnly();
            y += 34;
            lightNoSunCheck = new CheckBox { Text = "No sun (ambient and lamps only)", Left = 4, Top = y, Width = 200, Height = 20, AutoSize = false };
            lightNoSunCheck.CheckedChanged += (s, e) => { Renderer.nosun = lightNoSunCheck.Checked; };
            y += 24;
            lightCullOffCheck = new CheckBox { Text = "Ignore culling planes (before / after)", Left = 4, Top = y, Width = 200, Height = 20, AutoSize = false };
            lightCullOffCheck.CheckedChanged += (s, e) => { DeferredScene.IgnoreCullPlanes = lightCullOffCheck.Checked; };
            y += 24;
            var noon = new Button { Text = "Noon", Left = 4, Top = y, Width = 62, Height = 24 };
            noon.Click += (s, e) => LightToolsSetTime(12 * 60);
            var dusk = new Button { Text = "Sunset", Left = 68, Top = y, Width = 62, Height = 24 };
            dusk.Click += (s, e) => LightToolsSetTime(20 * 60);
            var midnight = new Button { Text = "Midnight", Left = 132, Top = y, Width = 62, Height = 24 };
            midnight.Click += (s, e) => LightToolsSetTime(0);
            y += 28;
            var lf = new Label { Text = "Falloff", Left = 4, Top = y + 3, Width = 50 };
            lightFalloffBox = new NumericUpDown { Left = 56, Top = y, Width = 64, DecimalPlaces = 1, Minimum = 0, Maximum = 2000, Increment = 0.5M };
            lightFalloffBox.ValueChanged += (s, e) => LightToolsSetNumbers();
            var li = new Label { Text = "Intens.", Left = 124, Top = y + 3, Width = 40 };
            lightIntensityBox = new NumericUpDown { Left = 164, Top = y, Width = 56, DecimalPlaces = 1, Minimum = 0, Maximum = 2000, Increment = 0.5M };
            lightIntensityBox.ValueChanged += (s, e) => LightToolsSetNumbers();
            y += 28;
            var ceiling = new Button { Text = "Cull plane: ceiling", Left = 4, Top = y, Width = 94, Height = 24 };
            ceiling.Click += (s, e) => LightToolsSetPlane(false);
            var wall = new Button { Text = "Cull plane: wall", Left = 100, Top = y, Width = 94, Height = 24 };
            wall.Click += (s, e) => LightToolsSetPlane(true);
            y += 26;
            var clear = new Button { Text = "Remove plane", Left = 4, Top = y, Width = 94, Height = 24 };
            clear.Click += (s, e) => LightToolsClearPlane();
            var save = new Button { Text = "Save model...", Left = 100, Top = y, Width = 94, Height = 24 };
            save.Click += (s, e) => LightToolsSave();
            y += 28;
            lightToolsLabel = new Label { Left = 4, Top = y, Width = 200, Height = 40, AutoEllipsis = false };
            lightToolsPanel.Controls.AddRange(new Control[] { lightShapesCheck, lightLeaksCheck, lightOnlyCheck, lightNoSunCheck, lightCullOffCheck, noon, dusk, midnight, lf, lightFalloffBox, li, lightIntensityBox, ceiling, wall, clear, save, lightToolsLabel });
            lightToolsPanel.Height = y + 44;

            SelExtensionPropertyGrid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            SelectionExtensionTabPage.Controls.Add(lightToolsPanel);
            SelectionExtensionTabPage.Resize += (s, e) => LightToolsLayout();
            LightToolsLayout();
            InitLightOptions();
        }

        //The light debugging switches, also in Options > Lighting so they can be reached without a light selected. Each one is the same
        //switch as its twin in the Ext tab: changing one changes the other.
        private void InitLightOptions()
        {
            var page = OptionsLightingTabPage;
            int y = 0;
            foreach (Control c in page.Controls) y = Math.Max(y, c.Bottom);
            y += 14;
            var head = new Label { Text = "Light debugging", Left = 10, Top = y, AutoSize = true, Font = new System.Drawing.Font(page.Font, System.Drawing.FontStyle.Bold) };
            y += 22;
            Func<string, CheckBox> make = text =>
            {
                var cb = new CheckBox { Text = text, Left = 10, Top = y, Width = 180, Height = 32, AutoSize = false };
                y += 34;
                page.Controls.Add(cb);
                return cb;
            };
            page.Controls.Add(head);
            optCullOff = make("Ignore light culling planes (compare before / after)");
            optNoSun = make("No sun (ambient and lamps only)");
            optShapes = make("Shapes of the selected light: falloff, cone, culling plane");
            optOnly = make("Only the selected light (select one in the Selection tab)");
            optShapes.Checked = lightShapesCheck.Checked;
            LightOptLink(optCullOff, lightCullOffCheck);
            LightOptLink(optNoSun, lightNoSunCheck);
            LightOptLink(optShapes, lightShapesCheck);
            optOnly.CheckedChanged += (s, e) =>
            {
                if (lightOptSync) return;
                if (optOnly.Checked && !lightToolsActive)
                {
                    //nothing to isolate yet
                    lightOptSync = true; optOnly.Checked = false; lightOptSync = false;
                    return;
                }
                lightOptSync = true; lightOnlyCheck.Checked = optOnly.Checked; lightOptSync = false;
            };
            lightOnlyCheck.CheckedChanged += (s, e) =>
            {
                if (lightOptSync) return;
                lightOptSync = true; optOnly.Checked = lightOnlyCheck.Checked; lightOptSync = false;
            };
        }
        private void LightOptLink(CheckBox a, CheckBox b)
        {
            a.CheckedChanged += (s, e) => { if (lightOptSync) return; lightOptSync = true; b.Checked = a.Checked; lightOptSync = false; };
            b.CheckedChanged += (s, e) => { if (lightOptSync) return; lightOptSync = true; a.Checked = b.Checked; lightOptSync = false; };
        }

        /// <summary>For the MCP time_of_day tool (UI thread): changes the time of day, whether it runs, its speed and the weather, and reports them.</summary>
        private Dictionary<string, object> TimeOfDayApply(CodeWalker.Mcp.McpArgs a)
        {
            var done = new List<string>();
            if (a.GetDouble("hour").HasValue)
            {
                double h = a.GetDouble("hour").Value;
                if (double.IsNaN(h) || double.IsInfinity(h)) throw new ArgumentException("hour must be a number between 0 and 24");
                LightToolsSetTime((int)Math.Round(Math.Max(0, Math.Min(24, h)) * 60));
                done.Add("hour set");
            }
            if (a.GetDouble("speed").HasValue)
            {
                //the trackbar maps value v (40..100) to 128 * (v/100)^8 minutes per second: invert it
                double sp = Math.Max(0.0, a.GetDouble("speed").Value);
                double tv = (sp <= 0) ? 0.0 : Math.Pow(Math.Min(sp, 128.0) / 128.0, 1.0 / 8.0);
                TimeSpeedTrackBar.Value = Math.Max(TimeSpeedTrackBar.Minimum, Math.Min(TimeSpeedTrackBar.Maximum, (int)Math.Round(tv * 100.0)));
                TimeSpeedTrackBar_Scroll(this, EventArgs.Empty);
                done.Add("speed set");
            }
            if (a.GetBool("run").HasValue)
            {
                Renderer.timerunning = a.GetBool("run").Value;
                TimeStartStopButton.Text = Renderer.timerunning ? "Stop" : "Start";
                done.Add(Renderer.timerunning ? "time runs" : "time stopped");
            }
            var weathers = new List<string>();
            foreach (var w in WeatherComboBox.Items) weathers.Add(w.ToString());
            if (a.Has("weather"))
            {
                string want = a.GetString("weather");
                int idx = WeatherComboBox.FindStringExact(want);
                if (idx < 0) idx = WeatherComboBox.FindString(want);
                if (idx < 0) throw new InvalidOperationException("Unknown weather '" + want + "'. Available: " + string.Join(", ", weathers));
                WeatherComboBox.SelectedIndex = idx;
                done.Add("weather set");
            }
            return new Dictionary<string, object>
            {
                { "done", done },
                { "hour", Math.Round(Renderer.timeofday, 2) },
                { "running", Renderer.timerunning },
                { "minutesPerSecond", Math.Round(Renderer.timespeed, 3) },
                { "weather", WeatherComboBox.Text },
                { "weathers", weathers },
            };
        }

        /// <summary>For the MCP light_view tool (UI thread): the state of the light debugging switches, and changes to them.</summary>
        private Dictionary<string, object> LightViewApply(CodeWalker.Mcp.McpArgs a, CodeWalker.Project.ProjectLightRow row)
        {
            var done = new List<string>();
            if (a.GetBool("cull").HasValue) { lightCullOffCheck.Checked = !a.GetBool("cull").Value; done.Add(lightCullOffCheck.Checked ? "culling planes ignored" : "culling planes on"); }
            if (a.GetBool("no_sun").HasValue) { lightNoSunCheck.Checked = a.GetBool("no_sun").Value; done.Add("no_sun=" + lightNoSunCheck.Checked); }
            if (row != null)
            {
                SelectDrawableLight(row.Entity, row.Archetype, row.Drawable, row.Light, row.World);
                done.Add("went to the light");
            }
            if (a.GetBool("shapes").HasValue) { lightShapesCheck.Checked = a.GetBool("shapes").Value; done.Add("shapes=" + lightShapesCheck.Checked); }
            if (a.GetBool("only").HasValue)
            {
                if (a.GetBool("only").Value && !lightToolsActive) throw new InvalidOperationException("No light is selected: give model and index (or select one) to isolate it");
                lightOnlyCheck.Checked = a.GetBool("only").Value;
                done.Add("only=" + lightOnlyCheck.Checked);
            }
            return new Dictionary<string, object>
            {
                { "done", done },
                { "lightSelected", lightToolsActive },
                { "onlyThisLight", lightOnlyCheck.Checked && lightToolsActive },
                { "cullPlanesIgnored", DeferredScene.IgnoreCullPlanes },
                { "noSun", Renderer.nosun },
                { "shapes", lightShapesCheck.Checked },
            };
        }

        private void LightToolsSetTime(int minute)
        {
            TimeOfDayTrackBar.Value = Math.Max(TimeOfDayTrackBar.Minimum, Math.Min(TimeOfDayTrackBar.Maximum, minute));
            SetTimeOfDay(minute);
        }

        //"only this light": the renderer lights the scene with the selected lamp alone
        private void LightToolsApplyOnly()
        {
            Renderer.onlyLight = (lightOnlyCheck.Checked && lightToolsActive) ? lightToolsItem.DrawableLight : null;
        }

        private void LightToolsSetNumbers()
        {
            if (lightToolsUpdating || !lightToolsActive) return;
            var l = lightToolsItem.DrawableLight;
            l.Falloff = (float)lightFalloffBox.Value;
            l.Intensity = (float)lightIntensityBox.Value;
            LightToolsEdited(l);
        }

        private void LightToolsLayout()
        {
            if (lightToolsPanel == null) return;
            int h = SelectionExtensionTabPage.ClientSize.Height - SelExtensionPropertyGrid.Top - (lightToolsPanel.Visible ? lightToolsPanel.Height : 0);
            SelExtensionPropertyGrid.Height = Math.Max(h, 40);
        }

        //the tab shows a light: show its tools; any other item: hide them (and the lines)
        private void UpdateLightTools(MapSelection item, bool hasItem = true)
        {
            if (lightToolsPanel == null) return;
            bool isLight = hasItem && (item.DrawableLight != null) && (item.EntityDef != null);
            lightToolsActive = isLight;
            lightToolsItem = isLight ? item : default(MapSelection);
            lightToolsPanel.Visible = isLight;
            LightToolsLayout();
            if (!isLight)
            {
                Renderer.LightLeakLines = null;
                Renderer.LightShapeLines = null;
                Renderer.onlyLight = null; //the "only this light" mode ends with the selection
                if (lightOnlyCheck != null) lightOnlyCheck.Checked = false;
                return;
            }
            lightToolsUpdating = true;
            lightFalloffBox.Value = Math.Max(lightFalloffBox.Minimum, Math.Min(lightFalloffBox.Maximum, (decimal)item.DrawableLight.Falloff));
            lightIntensityBox.Value = Math.Max(lightIntensityBox.Minimum, Math.Min(lightIntensityBox.Maximum, (decimal)item.DrawableLight.Intensity));
            lightToolsUpdating = false;
            lightToolsLabel.Text = DescribeLightPlane(item.DrawableLight);
            LightToolsApplyOnly();
            LightToolsRefreshShapes();
            LightToolsRefreshLeaks();
        }

        private static string DescribeLightPlane(LightAttributes l)
        {
            if ((l.Flags & Renderer.LightFlagUseCullPlane) == 0) return "No culling plane.";
            return "Culling plane: normal " + FloatUtil.GetVector3String(l.CullingPlaneNormal) + ", offset " + FloatUtil.ToString(l.CullingPlaneOffset);
        }

        // ---------------------------------------------------------------------------------------------------------- geometry

        private bool LightToolsFrame(out YmapEntityDef ent, out LightAttributes l, out Vector3 lpWorld, out Quaternion ori, out Vector3 scale)
        {
            ent = lightToolsActive ? lightToolsItem.EntityDef : null;
            l = lightToolsActive ? lightToolsItem.DrawableLight : null;
            lpWorld = Vector3.Zero;
            ori = Quaternion.Identity;
            scale = Vector3.One;
            if ((ent == null) || (l == null)) return false;
            ori = ent.Orientation;
            scale = ent.Scale;
            if ((scale.X == 0) || (scale.Y == 0) || (scale.Z == 0)) scale = Vector3.One;
            lpWorld = ent.Position + ori.Multiply(l.Position * scale);
            return true;
        }

        private static IEnumerable<Vector3> SphereDirections(int n)
        {
            double golden = Math.PI * (3.0 - Math.Sqrt(5.0));
            for (int i = 0; i < n; i++)
            {
                double z = 1.0 - (2.0 * i + 1.0) / n;
                double r = Math.Sqrt(Math.Max(0, 1.0 - z * z));
                double a = golden * i;
                yield return new Vector3((float)(Math.Cos(a) * r), (float)(Math.Sin(a) * r), (float)z);
            }
        }

        //is the point (model space) cut off by the light's culling plane (the shader: dot(lightPos - pixel, N) - offset > 0)
        private static bool CulledByPlane(LightAttributes l, Vector3 modelPoint)
        {
            if ((l.Flags & Renderer.LightFlagUseCullPlane) == 0) return false;
            return (MathCompat.Dot(l.Position - modelPoint, l.CullingPlaneNormal) - l.CullingPlaneOffset) > 0;
        }

        /// <summary>The wireframe of a light in world space: the falloff sphere (3 rings), the spot cone (outer and inner), and for a light with a culling plane
        /// its square with a hatching on the side that is cut off (the one the normal points away from) and an arrow to the lit side.</summary>
        public static List<Rendering.Renderer.LightLeakLine> BuildLightShapeLines(YmapEntityDef ent, LightAttributes l)
        {
            var lines = new List<Rendering.Renderer.LightLeakLine>();
            var ori = ent.Orientation;
            var scale = ent.Scale;
            if ((scale.X == 0) || (scale.Y == 0) || (scale.Z == 0)) scale = Vector3.One;
            Func<Vector3, Vector3> W = p => ent.Position + ori.Multiply(p * scale);
            var lp = W(l.Position);
            uint csphere = (uint)new Color4(0.3f, 0.8f, 1.0f, 1.0f).ToRgba();
            uint ccone = (uint)new Color4(1.0f, 0.75f, 0.1f, 1.0f).ToRgba();
            uint cinner = (uint)new Color4(1.0f, 0.95f, 0.5f, 1.0f).ToRgba();
            uint cplane = (uint)new Color4(1.0f, 0.2f, 1.0f, 1.0f).ToRgba();
            uint ccut = (uint)new Color4(0.55f, 0.0f, 0.1f, 1.0f).ToRgba();
            uint clit = (uint)new Color4(0.2f, 1.0f, 0.3f, 1.0f).ToRgba();
            Action<Vector3, Vector3, uint> add = (a, b, c) => lines.Add(new Rendering.Renderer.LightLeakLine { A = a, B = b, Colour = c });
            Action<Vector3, Vector3, Vector3, float, uint> ring = (c, ax, ay, r, col) =>
            {
                const int seg = 32;
                Vector3 prev = c + ax * r;
                for (int i = 1; i <= seg; i++)
                {
                    float a = i * (float)(2 * Math.PI / seg);
                    var cur = c + (ax * (float)Math.Cos(a) + ay * (float)Math.Sin(a)) * r;
                    add(prev, cur, col);
                    prev = cur;
                }
            };

            float fall = Math.Max(l.Falloff, 0.01f);
            ring(lp, Vector3.UnitX, Vector3.UnitY, fall, csphere);
            ring(lp, Vector3.UnitX, Vector3.UnitZ, fall, csphere);
            ring(lp, Vector3.UnitY, Vector3.UnitZ, fall, csphere);

            if (l.Type == LightType.Spot)
            {
                var axis = ori.Multiply(l.Direction);
                if (axis.LengthSquared() > 1e-8f)
                {
                    axis.Normalize();
                    var up = (Math.Abs(axis.Z) < 0.95f) ? Vector3.UnitZ : Vector3.UnitX;
                    var ax = MathCompat.Normalize(Vector3.Cross(axis, up));
                    var ay = Vector3.Cross(axis, ax);
                    Action<float, uint, bool> cone = (deg, col, spokes) =>
                    {
                        float a = Math.Min(Math.Max(deg, 0.5f), 89f) * (float)(Math.PI / 180.0);
                        var bc = lp + axis * (fall * (float)Math.Cos(a));
                        float br = fall * (float)Math.Sin(a);
                        ring(bc, ax, ay, br, col);
                        if (spokes)
                        {
                            for (int i = 0; i < 8; i++)
                            {
                                float ang = i * (float)(Math.PI / 4);
                                add(lp, bc + (ax * (float)Math.Cos(ang) + ay * (float)Math.Sin(ang)) * br, col);
                            }
                        }
                    };
                    cone(l.ConeOuterAngle, ccone, true);
                    if (l.ConeInnerAngle < l.ConeOuterAngle) cone(l.ConeInnerAngle, cinner, false);
                    add(lp, lp + axis * fall, cinner);
                }
            }

            if (((l.Flags & Renderer.LightFlagUseCullPlane) != 0) && Renderer.GetLightCullPlane(l, l.Position, out Vector3 c0, out Vector3 n, out Vector3 u, out Vector3 v, out float half))
            {
                Func<float, float, Vector3> P = (a, b) => W(c0 + u * (a * half) + v * (b * half));
                add(P(-1, -1), P(1, -1), cplane); add(P(1, -1), P(1, 1), cplane); add(P(1, 1), P(-1, 1), cplane); add(P(-1, 1), P(-1, -1), cplane);
                //hatching: diagonal stripes over the square, plus short spikes going into the side that is cut off (-n)
                const int stripes = 8;
                for (int i = 1; i < stripes; i++)
                {
                    float k = -1f + 2f * i / stripes;
                    add(P(k, -1), P(1, -k), ccut);
                    add(P(-1, k), P(-k, 1), ccut);
                }
                var cutDir = W(c0 - n * (half * 0.3f)) - W(c0);
                for (int i = 0; i <= 4; i++)
                    for (int j = 0; j <= 4; j++)
                    {
                        var pt = P(-1f + i * 0.5f, -1f + j * 0.5f);
                        add(pt, pt + cutDir, ccut);
                    }
                var tip = c0 + n * (half * 0.8f);
                add(W(c0), W(tip), clit);
                add(W(tip), W(tip - n * (half * 0.2f) + u * (half * 0.12f)), clit);
                add(W(tip), W(tip - n * (half * 0.2f) - u * (half * 0.12f)), clit);
                add(W(l.Position), W(c0), (uint)new Color4(1.0f, 0.9f, 0.1f, 1.0f).ToRgba());
            }
            return lines;
        }

        private void LightToolsRefreshShapes()
        {
            if ((lightShapesCheck == null) || !lightShapesCheck.Checked || !lightToolsActive)
            {
                Renderer.LightShapeLines = null;
                return;
            }
            Renderer.LightShapeLines = BuildLightShapeLines(lightToolsItem.EntityDef, lightToolsItem.DrawableLight).ToArray();
        }

        public sealed class LightLeakResult
        {
            public int Rays, Blocked, Leaking, Culled, Free, NoHit;
            public List<Rendering.Renderer.LightLeakLine> Lines = new List<Rendering.Renderer.LightLeakLine>();
            public List<Vector3> LeakPoints = new List<Vector3>(); //where the leaking rays come out of the first surface they hit
        }

        /// <summary>Shoots rays from the light to its falloff distance and sorts them by what happens to them: stopped by a surface and cut by the culling plane (culled),
        /// stopped by a surface but the light still goes on through it (leaking), or nothing in the way (free).</summary>
        public LightLeakResult ComputeLightLeaks(YmapEntityDef ent, LightAttributes l, int rays = LightLeakRays)
        {
            var res = new LightLeakResult();
            var ori = ent.Orientation;
            var scale = ent.Scale;
            if ((scale.X == 0) || (scale.Y == 0) || (scale.Z == 0)) scale = Vector3.One;
            var lp = ent.Position + ori.Multiply(l.Position * scale);
            var inv = MathCompat.Invert(ori);
            float range = Math.Max(l.Falloff, 0.5f);
            bool spot = (l.Type == LightType.Spot);
            var ldir = spot ? MathCompat.Normalize(ori.Multiply(l.Direction)) : Vector3.Zero;
            float cosCone = spot ? (float)Math.Cos(Math.Min(Math.Max(Math.Max(l.ConeInnerAngle, l.ConeOuterAngle), 1f), 89f) * Math.PI / 180.0) : -1f;
            uint cred = (uint)new Color4(1.0f, 0.15f, 0.1f, 1.0f).ToRgba();
            uint cgreen = (uint)new Color4(0.2f, 0.9f, 0.3f, 1.0f).ToRgba();
            foreach (var d in SphereDirections(rays))
            {
                if (spot && (MathCompat.Dot(d, ldir) < cosCone)) continue;
                res.Rays++;
                var hit = Raycast(new Ray(lp, d));
                if (!hit.Hit) { res.NoHit++; continue; }
                if (hit.HitDist >= range) { res.Free++; continue; }
                res.Blocked++;
                var through = lp + d * (hit.HitDist + 0.05f);
                var modelPoint = inv.Multiply(through - ent.Position) / scale;
                if (CulledByPlane(l, modelPoint))
                {
                    res.Culled++;
                    res.Lines.Add(new Rendering.Renderer.LightLeakLine { A = lp + d * hit.HitDist, B = lp + d * range, Colour = cgreen });
                }
                else
                {
                    res.Leaking++;
                    res.LeakPoints.Add(lp + d * hit.HitDist);
                    res.Lines.Add(new Rendering.Renderer.LightLeakLine { A = lp + d * hit.HitDist, B = lp + d * range, Colour = cred });
                }
            }
            return res;
        }

        private void LightToolsRefreshLeaks()
        {
            if ((lightLeaksCheck == null) || !lightLeaksCheck.Checked || !lightToolsActive)
            {
                Renderer.LightLeakLines = null;
                return;
            }
            YmapEntityDef ent; LightAttributes l; Vector3 lp; Quaternion ori; Vector3 scale;
            if (!LightToolsFrame(out ent, out l, out lp, out ori, out scale)) return;

            var cursor = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;
            LightLeakResult r;
            try
            {
                r = ComputeLightLeaks(ent, l);
            }
            finally
            {
                Cursor.Current = cursor;
            }
            Renderer.LightLeakLines = r.Lines.ToArray();
            string stats = "Leaks: " + r.Leaking + " of " + r.Blocked + " rays that hit a surface within " + FloatUtil.ToString(l.Falloff) + " m go through it, " + r.Culled + " culled";
            if (r.NoHit == r.Rays) stats = "No collision found around the light (turn collisions on and move closer).";
            lightToolsLabel.Text = DescribeLightPlane(l) + "\n" + stats;
        }

        // ---------------------------------------------------------------------------------------------------------- editing

        private void LightToolsSetPlane(bool fromScreenCentre)
        {
            YmapEntityDef ent; LightAttributes l; Vector3 lp; Quaternion ori; Vector3 scale;
            if (!LightToolsFrame(out ent, out l, out lp, out ori, out scale)) return;
            Ray ray = fromScreenCentre ? new Ray(camera.Position, MathCompat.Normalize(camera.ViewDirection)) : new Ray(lp, Vector3.UnitZ);
            string err;
            if (!SetLightPlaneFromRay(ent, l, ray, out err))
            {
                lightToolsLabel.Text = err ?? "";
                return;
            }
            LightToolsEdited(l);
        }

        /// <summary>Sets the light's culling plane to the surface the ray hits: normal = the surface's, turned to the lamp's side, offset = distance lamp-plane + 0.05.
        /// Only changes the light (call it on the UI thread); the caller marks it edited.</summary>
        public bool SetLightPlaneFromRay(YmapEntityDef ent, LightAttributes l, Ray ray, out string error)
        {
            error = null;
            var ori = ent.Orientation;
            var scale = ent.Scale;
            if ((scale.X == 0) || (scale.Y == 0) || (scale.Z == 0)) scale = Vector3.One;
            var hit = Raycast(ray);
            if (!hit.Hit)
            {
                error = "Nothing was hit (collision has to be loaded there): the plane wasn't changed.";
                return false;
            }
            var pw = ray.Position + ray.Direction * hit.HitDist;
            var nw = hit.Normal;
            if (nw.LengthSquared() < 1e-6f) { error = "The surface has no usable normal."; return false; }
            nw.Normalize();

            var inv = MathCompat.Invert(ori);
            var pm = inv.Multiply(pw - ent.Position) / scale;
            var nm = MathCompat.Normalize(inv.Multiply(nw));
            if (MathCompat.Dot(nm, l.Position - pm) < 0) nm = -nm; //the lit side is the one the lamp is on
            float offset = MathCompat.Dot(l.Position - pm, nm) + 0.05f;

            l.CullingPlaneNormal = nm;
            l.CullingPlaneOffset = offset;
            l.Flags |= Renderer.LightFlagUseCullPlane;
            l.UpdateRenderable = true;
            return true;
        }

        private void LightToolsClearPlane()
        {
            var l = lightToolsActive ? lightToolsItem.DrawableLight : null;
            if (l == null) return;
            l.Flags &= ~Renderer.LightFlagUseCullPlane;
            l.CullingPlaneNormal = Vector3.Zero;
            l.CullingPlaneOffset = 0;
            LightToolsEdited(l);
        }

        private void LightToolsEdited(LightAttributes l)
        {
            l.UpdateRenderable = true;
            var model = LightToolsModelFile();
            if (model != null) lightEditedModels.Add(model);
            SelExtensionPropertyGrid.Refresh();
            lightToolsLabel.Text = DescribeLightPlane(l) + (model != null ? "\nEdited, not saved yet." : "");
            LightToolsRefreshShapes();
            LightToolsRefreshLeaks();
        }

        //the model file the selected light is in
        private GameFile LightToolsModelFile()
        {
            if (!lightToolsActive) return null;
            return ModelFileOf(lightToolsItem.Archetype ?? lightToolsItem.EntityDef?.Archetype);
        }

        /// <summary>The model file (ydr / yft / ydd) of an archetype</summary>
        public GameFile ModelFileOf(Archetype arch)
        {
            var cache = gameFileCache;
            if ((arch == null) || (cache == null) || !cache.IsInited) return null;
            var def = arch._BaseArchetypeDef;
            uint asset = def.assetName.Hash;
            if (asset == 0) asset = arch.Hash;
            switch (def.assetType)
            {
                case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_FRAGMENT: return cache.GetYft(asset);
                case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_DRAWABLEDICTIONARY: return cache.GetYdd(def.drawableDictionary.Hash);
                default: return cache.GetYdr(asset) ?? (GameFile)cache.GetYft(asset);
            }
        }

        private void LightToolsSave()
        {
            var model = LightToolsModelFile();
            if (model == null)
            {
                lightToolsLabel.Text = "Can't find the model file of this light.";
                return;
            }
            string refuse = CanSaveModel(model);
            if (refuse != null) { lightToolsLabel.Text = refuse; return; }
            if (MessageBox.Show(this, "Overwrite " + model.FilePath + " with the edited model?", "Save model", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            string msg;
            SaveModelFile(model, out msg);
            lightToolsLabel.Text = msg;
        }

        private static string CanSaveModel(GameFile model)
        {
            string path = model.FilePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path) || (model.RpfFileEntry?.Path?.Length > 0))
                return "The model isn't a file of the project (" + (model.Name ?? "") + "): only the project's own ydr / yft / ydd can be saved.";
            return null;
        }

        /// <summary>Writes the project's model file back to disk (only the project's own loose files)</summary>
        public bool SaveModelFile(GameFile model, out string message)
        {
            string refuse = CanSaveModel(model);
            if (refuse != null) { message = refuse; return false; }
            try
            {
                byte[] bytes = null;
                if (model is YdrFile) bytes = ((YdrFile)model).Save();
                else if (model is YftFile) bytes = ((YftFile)model).Save();
                else if (model is YddFile) bytes = ((YddFile)model).Save();
                if (bytes == null) { message = "The model couldn't be built."; return false; }
                File.WriteAllBytes(model.FilePath, bytes);
                lightEditedModels.Remove(model);
                message = "Saved " + model.FilePath;
                return true;
            }
            catch (Exception ex)
            {
                message = "Save failed: " + ex.Message;
                return false;
            }
        }
    }
}
