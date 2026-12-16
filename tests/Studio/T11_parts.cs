using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodeWalker;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Studio;
using CodeWalker.World;

static class P
{
    static int fails = 0;
    static string shots = Environment.GetEnvironmentVariable("STUDIO_SHOTS");
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static Bitmap Shot(StudioForm f, string save = null)
    {
        Thread.Sleep(600);
        var t = f.Renderer.DXMan.CaptureNextFrame();
        var b = t.Wait(15000) ? t.Result : null;
        if (b != null && save != null && !string.IsNullOrEmpty(shots)) { Directory.CreateDirectory(shots); b.Save(Path.Combine(shots, save + ".png")); }
        return b;
    }
    static int Diff(Bitmap a, Bitmap b)
    {
        int n = 0;
        for (int y = 0; y < a.Height; y += 2) for (int x = 0; x < a.Width; x += 2)
            { var p = a.GetPixel(x, y); var q = b.GetPixel(x, y); if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 45) n++; }
        return n;
    }
    static bool WaitFor(Func<bool> c, int ms) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { if (c()) return true; Thread.Sleep(50); } return c(); }
    static T OnUi<T>(Control c, Func<T> f) { T r = default(T); c.Invoke((Action)(() => { r = f(); })); return r; }
    static void OnUi(Control c, Action a) { c.Invoke(a); }
    static bool Flag(Renderer r, DrawableBase d) { bool v; return !r.SelectionDrawableDrawFlags.TryGetValue(d, out v) || v; }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var gfc = GameFileCacheFactory.Create();
        gfc.SetGTAFolder("D:\\Games\\GTAV", false);
        gfc.Init(s => { }, s => { });
        bool pump = true;
        var pumper = new Thread(() => { while (pump) { gfc.ContentThreadProc(); Thread.Sleep(1); } }); pumper.IsBackground = true; pumper.Start();
        var loop = new DataLoop("t11", 4);
        var f = new StudioForm(gfc, loop);
        f.Shown += (s, e) => Task.Run(() =>
        {
            try
            {
                Thread.Sleep(3500);
                f.SelectVehicle("adder");
                WaitFor(() => f.CurrentVehicle != null && f.CurrentVehicle.Name == "adder", 30000);
                Thread.Sleep(2500);
                var r = f.Renderer; var st = f.State;
                var v = f.CurrentVehicle;
                var pp = f.PartsPanel; var wp = f.WheelsPanel;

                // ---- parts
                var parts = VehicleParts.List(v);
                var names = OnUi(f, () => pp.PartNames.ToList());
                Check("parts-listed", names.Count > 5 && names.Contains("bumper_f") && names.Contains("wheel_lf"), names.Count + " parts");
                var withGeometry = parts.Where(p => !p.IsBody && p.Drawable1.AllModels != null && p.Drawable1.AllModels.Length > 0).ToList();
                Check("body-is-a-part", parts.Any(p => p.IsBody) && names.Contains(VehicleParts.BodyName));
                Check("some-parts-have-own-geometry", withGeometry.Count > 0, string.Join(",", withGeometry.Select(p => p.Name)));
                var bumper = withGeometry.First();
                var all = Shot(f, "parts_all");
                OnUi(f, () => { foreach (var w in withGeometry) pp.SetVisible(w.Name, false); });
                Check("hide-state", st.HiddenParts.Contains(bumper.Name));
                Check("hide-flag", WaitFor(() => withGeometry.All(w => !Flag(r, w.Drawable1)), 4000));
                var hid = Shot(f, "parts_no_bumper");
                int d = Diff(all, hid);
                Check("hide-changes-picture", d > 300, d + " px");
                OnUi(f, () => { foreach (var w in withGeometry) pp.SetVisible(w.Name, true); });
                Check("show-flag", WaitFor(() => withGeometry.All(w => Flag(r, w.Drawable1)), 4000));

                var keep = withGeometry.Last();
                OnUi(f, () => pp.Isolate(keep.Name));
                Check("isolate-state", st.IsolatedPart == keep.Name);
                Check("isolate-hides-others", WaitFor(() => parts.Where(p => p.Name != keep.Name).All(p => !Flag(r, p.Drawable1)) && Flag(r, keep.Drawable1), 4000), "shown: " + string.Join(",", parts.Where(p => Flag(r, p.Drawable1)).Select(p => p.Name)) + " keep=" + keep.Name);
                var alone = Shot(f, "parts_isolated");
                Check("isolate-changes-picture", Diff(all, alone) > 3000, Diff(all, alone) + " px");
                OnUi(f, () => pp.Isolate(null));
                Check("isolate-off-restores", WaitFor(() => parts.All(p => Flag(r, p.Drawable1)), 4000));

                // ---- LOD
                Check("starts-hi", v.ModelHash == JenkHash.GenHash("adder_hi"));
                st.HighDetail = false;
                Check("lod-low-loaded", WaitFor(() => f.CurrentVehicle != null && f.CurrentVehicle.ModelHash == JenkHash.GenHash("adder"), 30000));
                st.HighDetail = true;
                Check("lod-high-loaded", WaitFor(() => f.CurrentVehicle != null && f.CurrentVehicle.ModelHash == JenkHash.GenHash("adder_hi"), 30000));
                Thread.Sleep(1500);
                v = f.CurrentVehicle; parts = VehicleParts.List(v);
                Check("name-kept-over-lod", st.VehicleName == "adder");

                // ---- wheels
                var wheels = WheelCatalog.FromCache(gfc);
                Check("wheel-catalog", wheels.Count > 50 && wheels.Any(w => w.TypeName == "Sport") , wheels.Count + " wheels");
                Check("wheel-panel-lists", OnUi(f, () => wp.EntryCount) == wheels.Count && OnUi(f, () => wp.TypeCount) >= 8, OnUi(f, () => wp.EntryCount) + "");
                var stockShot = Shot(f, "wheels_stock");
                var wheelKids = parts.Where(p => p.Name.StartsWith("wheel_")).ToList();
                Check("adder-has-4-wheel-parts", wheelKids.Count == 4, wheelKids.Count + "");
                OnUi(f, () => wp.SelectFlat(0));
                Check("wheel-state", st.WheelIndex == 0);
                Check("stock-wheels-hidden", WaitFor(() => wheelKids.All(p => !Flag(r, p.Drawable1)), 6000));
                Check("mod-wheels-attached", WaitFor(() =>
                {
                    List<DrawableBase> ex;
                    if (!r.VehicleExtraParts.TryGetValue((uint)v.NameHash, out ex) || ex == null) return false;
                    return ex.Count(x => r.VehiclePartBones.ContainsKey(x) && r.VehiclePartBones[x].StartsWith("wheel_")) == 4;
                }, 6000));
                Thread.Sleep(800);
                var w1 = Shot(f, "wheels_mod_a");
                var w2 = Shot(f, "wheels_mod_b");
                Check("wheels-change-picture", Diff(stockShot, w1) > 300, Diff(stockShot, w1) + " px");
                Check("wheels-do-not-drift", Diff(w1, w2) < 200, Diff(w1, w2) + " px between two frames");
                OnUi(f, () => wp.SelectFlat(null));
                Check("wheel-stock-restores", WaitFor(() => wheelKids.All(p => Flag(r, p.Drawable1)), 6000) && st.WheelIndex == null);

                // ---- render modes
                st.RenderMode = StudioRenderMode.Wireframe;
                Check("mode-wireframe", WaitFor(() => r.shaders.wireframe, 3000));
                var wf = Shot(f, "mode_wire");
                st.RenderMode = StudioRenderMode.Solid;
                Check("mode-solid", WaitFor(() => !r.shaders.wireframe && r.shaders.RenderMode == WorldRenderMode.VertexNormals, 3000));
                st.RenderMode = StudioRenderMode.Material;
                Check("mode-material", WaitFor(() => !r.shaders.wireframe && r.shaders.RenderMode == WorldRenderMode.SingleTexture, 3000));
                st.RenderMode = StudioRenderMode.Rendered;
                Check("mode-rendered", WaitFor(() => !r.shaders.wireframe && r.shaders.RenderMode == WorldRenderMode.Default, 3000));
                Check("wireframe-looks-different", Diff(wf, Shot(f)) > 1000);

                // ---- free camera
                var before = OnUi(f, () => f.CameraPosition);
                OnUi(f, () => { f.FreeCamera = true; f.FlyStep(1f, 0f, 0f); });
                var after = OnUi(f, () => f.CameraPosition);
                Check("free-camera-moves", (after - before).Length() > 0.01f, (after - before).Length().ToString("0.000"));
                OnUi(f, () => f.FreeCamera = false);
                Check("orbit-back", !OnUi(f, () => f.FreeCamera));
            }
            catch (Exception ex) { Check("exception", false, ex.ToString()); }
            finally { f.BeginInvoke((Action)(() => f.Close())); }
        });
        Application.Run(f);
        pump = false; loop.Dispose();
        return fails;
    }
}
