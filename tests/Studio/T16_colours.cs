using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodeWalker;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Studio;
using CodeWalker.World;
using System.Numerics;
using CodeWalker.Mathematics;
using Vortice.Direct3D11;
using Color = System.Drawing.Color;

// T16: secondary / pearl / wheel colours reach the right parts, and the paint shaders the first version missed now take the primary.
class PaintHost : Form, DXForm
{
    public Renderer Renderer; public GameFileCache Gfc; public Vehicle Veh = new Vehicle();
    System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
    public Entity camEntity = new Entity();
    public bool Ok;
    public Form Form { get { return this; } }
    public PaintHost(GameFileCache gfc)
    {
        Gfc = gfc; ClientSize = new Size(640, 400);
        Renderer = new Renderer(this, gfc);
        Renderer.controllightdir = true; Renderer.renderclouds = false; Renderer.rendermoon = false;
        Renderer.rendercollisionmeshes = false; Renderer.renderskeletons = false; Renderer.renderfragwindows = false; Renderer.SelectionFlagsTestAll = true;
        var h = Handle;
        Ok = Renderer.Init();
    }
    public void InitScene(ID3D11Device device)
    {
        Renderer.DeviceCreated(device, ClientSize.Width, ClientSize.Height);
        var cam = Renderer.camera;
        cam.FollowEntity = camEntity;
        camEntity.Position = Vector3.Zero;
        camEntity.Orientation = MathCompat.LookAtLH(Vector3.Zero, MathCompat.Up, MathCompat.ForwardLH);
        cam.TargetDistance = 6.5f; cam.CurrentDistance = 6.5f;
        cam.TargetRotation.Y = 0.25f; cam.CurrentRotation.Y = 0.25f;
        cam.TargetRotation.X = 0.9f; cam.CurrentRotation.X = 0.9f;
        Renderer.shaders.deferred = false;
        sw.Start();
    }
    public void CleanupScene() { Renderer.DeviceDestroyed(); }
    public void RenderScene(ID3D11DeviceContext context)
    {
        float elapsed = (float)sw.Elapsed.TotalSeconds; sw.Restart();
        Gfc.BeginFrame();
        if (!Monitor.TryEnter(Renderer.RenderSyncRoot, 50)) return;
        Renderer.Update(elapsed, 0, 0);
        Renderer.BeginRender(context);
        Renderer.RenderSkyAndClouds();
        Renderer.SelectedDrawable = null;
        Renderer.RenderVehicle(Veh, null);
        Renderer.RenderQueued();
        Renderer.RenderFinalPass();
        Renderer.EndRender();
        Monitor.Exit(Renderer.RenderSyncRoot);
    }
    public void BuffersResized(int w, int h) { Renderer.BuffersResized(w, h); }
    public bool ConfirmQuit() { return true; }
}

static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }

    static Bitmap Shot(PaintHost f, string tag)
    {
        Thread.Sleep(700);
        var t = f.Renderer.DXMan.CaptureNextFrame();
        var bmp = t.Wait(15000) ? t.Result : null;
        var dir = Environment.GetEnvironmentVariable("STUDIO_SHOTS");
        if (bmp != null && !string.IsNullOrEmpty(dir)) { System.IO.Directory.CreateDirectory(dir); bmp.Save(System.IO.Path.Combine(dir, "t16_" + tag + ".png")); }
        return bmp;
    }
    // pixels (every 2nd) whose colour differs by more than 40 on any channel sum
    static int Changed(Bitmap a, Bitmap b, out double dRB)
    {
        int n = 0; double s = 0;
        for (int y = 0; y < a.Height; y += 2)
            for (int x = 0; x < a.Width; x += 2)
            {
                var p = a.GetPixel(x, y); var q = b.GetPixel(x, y);
                if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 40) { n++; s += (p.R - p.B) - (q.R - q.B); }
            }
        dRB = n > 0 ? s / n : 0;
        return n;
    }
    static Color4 C(float r, float g, float b) { return new Color4(r, g, b, 1); }

    static void Show(PaintHost f, GameFileCache gfc, VehicleModApplier ap, string name)
    {
        f.Veh = new Vehicle(); f.Veh.Init(name, gfc);
        var dr = f.Veh.Yft.Fragment.Drawable;
        ap.Load(f.Veh);
        lock (f.Renderer.RenderSyncRoot)
        {
            f.camEntity.Position = dr.BoundingCenter;
            f.Renderer.camera.TargetDistance = dr.BoundingSphereRadius * 1.6f; f.Renderer.camera.CurrentDistance = dr.BoundingSphereRadius * 1.6f;
            f.Renderer.camera.UpdateProj = true;
        }
        Thread.Sleep(4000);
    }
    // two paints on the same car: number of changed pixels
    static int Pair(PaintHost f, string tag, VehiclePaint a, VehiclePaint b, out double dRB)
    {
        f.Renderer.Paint = a; var sa = Shot(f, tag + "_a");
        f.Renderer.Paint = b; var sb = Shot(f, tag + "_b");
        if (sa == null || sb == null) { dRB = 0; return -1; }
        return Changed(sa, sb, out dRB);
    }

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

        var f = new PaintHost(gfc);
        f.Renderer.timecycle.Init(gfc, st => { }); f.Renderer.timecycle.SetTime(f.Renderer.timeofday);
        BoundsMaterialTypes.Init(gfc);
        f.Renderer.weather.Init(gfc, st => { }, f.Renderer.timecycle);
        f.Renderer.clouds.Init(gfc, st => { }, f.Renderer.weather);
        var rpump = new Thread(() => { while (pump) { if (!f.Renderer.ContentThreadProc()) Thread.Sleep(1); } }); rpump.IsBackground = true; rpump.Start();
        Check("renderer-init", f.Ok);
        f.Shown += (s, e) => Task.Run(() =>
        {
            try
            {
                var ap = new VehicleModApplier(gfc, f.Renderer);
                f.Renderer.Start();
                double d;
                int n;

                // adder: pearl and wheels
                Show(f, gfc, ap, "adder");
                n = Pair(f, "pearl", new VehiclePaint { Enabled = true, Primary = C(0.6f, 0.6f, 0.6f) },
                                     new VehiclePaint { Enabled = true, Primary = C(0.6f, 0.6f, 0.6f), Pearl = C(1, 0.1f, 0.1f) }, out d);
                Check("pearl-changes-body", n > 300, n + " px");
                Check("pearl-is-the-colour-chosen", d < -8, "dR-B(plain-pearl) " + d.ToString("0.0"));

                // the stock rims are part of the one body model, so the wheel colour is seen on fitted mod wheels
                ap.SelectWheel(0, 0); ap.Apply(f.Veh); Thread.Sleep(3000);
                n = Pair(f, "wheel", new VehiclePaint { Enabled = true, Wheel = C(1, 0.05f, 0.05f) },
                                     new VehiclePaint { Enabled = true, Wheel = C(0.05f, 0.05f, 1) }, out d);
                Check("wheel-colour-changes-rims", n > 40, n + " px");
                Check("wheel-colour-is-not-the-body", n < 2500, n + " px");
                Check("wheel-red-is-redder", d > 30, "dR-B " + d.ToString("0.0"));
                ap.SelectWheel(-1, -1); ap.Apply(f.Veh);

                // a car whose body is vehicle_paint6_enveff (the first version only knew 13 paint shader names)
                Show(f, gfc, ap, "bodhi2");
                n = Pair(f, "p6", new VehiclePaint { Enabled = true, Primary = C(1, 0.05f, 0.05f) },
                                  new VehiclePaint { Enabled = true, Primary = C(0.05f, 0.05f, 1) }, out d);
                Check("paint6-body-takes-primary", n > 1500, n + " px");

                // airtug: stripes are vehicle_paint2, the second colour
                Show(f, gfc, ap, "airtug");
                n = Pair(f, "sec", new VehiclePaint { Enabled = true, Primary = C(0.8f, 0.8f, 0.8f), Secondary = C(1, 0.05f, 0.05f) },
                                   new VehiclePaint { Enabled = true, Primary = C(0.8f, 0.8f, 0.8f), Secondary = C(0.05f, 0.05f, 1) }, out d);
                Check("secondary-changes-its-parts", n > 100, n + " px");
                Check("secondary-red-is-redder", d > 30, "dR-B " + d.ToString("0.0"));
                n = Pair(f, "prim", new VehiclePaint { Enabled = true, Primary = C(1, 0.05f, 0.05f), Secondary = C(0.5f, 0.5f, 0.5f) },
                                    new VehiclePaint { Enabled = true, Primary = C(0.05f, 0.05f, 1), Secondary = C(0.5f, 0.5f, 0.5f) }, out d);
                Check("primary-still-changes-body", n > 300, n + " px");
            }
            catch (Exception ex) { Check("exception", false, ex.ToString()); }
            finally { f.BeginInvoke((Action)(() => f.Close())); }
        });
        Application.Run(f);
        pump = false;
        gfc.Clear();
        return fails;
    }
}
