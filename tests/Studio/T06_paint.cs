using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodeWalker;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.World;
using System.Numerics;
using CodeWalker.Mathematics;
using Vortice.Direct3D11;
using Color = System.Drawing.Color;

// Renders `adder` with and without a paint override and checks that only the paint changes.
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
    static int fails = 0; static int shotNo = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }

    static Bitmap Shot(PaintHost f)
    {
        Thread.Sleep(700);
        var t = f.Renderer.DXMan.CaptureNextFrame();
        var bmp = t.Wait(15000) ? t.Result : null;
        var dir = Environment.GetEnvironmentVariable("STUDIO_SHOTS");
        if (bmp != null && !string.IsNullOrEmpty(dir)) { System.IO.Directory.CreateDirectory(dir); bmp.Save(System.IO.Path.Combine(dir, "t06_" + (shotNo++) + ".png")); }
        return bmp;
    }
    // number of pixels whose red-minus-blue differs by more than 40 between two frames, and the mean (R-B) of those pixels in `a`
    static void Diff(Bitmap a, Bitmap b, out int count, out double meanRB_a, out double meanRB_b)
    {
        count = 0; double sa = 0, sb = 0;
        for (int y = 0; y < a.Height; y += 2)
            for (int x = 0; x < a.Width; x += 2)
            {
                var p = a.GetPixel(x, y); var q = b.GetPixel(x, y);
                int da = p.R - p.B, db = q.R - q.B;
                if (Math.Abs(da - db) > 40) { count++; sa += da; sb += db; }
            }
        meanRB_a = count > 0 ? sa / count : 0; meanRB_b = count > 0 ? sb / count : 0;
    }
    static double MeanAbsDiff(Bitmap a, Bitmap b)
    {
        double s = 0; long n = 0;
        for (int y = 0; y < a.Height; y += 2)
            for (int x = 0; x < a.Width; x += 2)
            {
                var p = a.GetPixel(x, y); var q = b.GetPixel(x, y);
                s += Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B); n += 3;
            }
        return s / n;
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
        // what VehicleForm.LoadWorld / its renderer content thread do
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
                f.Veh.Init("adder", gfc);
                var dr = f.Veh.Yft.Fragment.Drawable;
                lock (f.Renderer.RenderSyncRoot)
                {
                    f.camEntity.Position = dr.BoundingCenter;
                    f.Renderer.camera.TargetDistance = dr.BoundingSphereRadius * 1.6f; f.Renderer.camera.CurrentDistance = dr.BoundingSphereRadius * 1.6f;
                    f.Renderer.camera.UpdateProj = true;
                }
                f.Renderer.Start();
                Thread.Sleep(4000); // let textures and renderables stream in
                var stock = Shot(f);
                if (stock == null) { Check("shot-stock", false); return; }

                f.Renderer.Paint = new VehiclePaint { Enabled = true, Primary = new Color4(1, 1, 1, 1) };
                var white = Shot(f);
                Check("white-is-identity", MeanAbsDiff(stock, white) < 3.0, MeanAbsDiff(stock, white).ToString("0.00"));

                f.Renderer.Paint = new VehiclePaint { Enabled = true, Primary = new Color4(1, 0.05f, 0.05f, 1) };
                var red = Shot(f);
                f.Renderer.Paint = new VehiclePaint { Enabled = true, Primary = new Color4(0.05f, 0.05f, 1, 1) };
                var blue = Shot(f);
                int n; double mr, mb;
                Diff(red, blue, out n, out mr, out mb);
                Check("body-pixels-change", n > 1500, n + " px");
                Check("red-is-redder-than-blue", mr > 40 && mb < -40, mr.ToString("0") + " / " + mb.ToString("0"));

                f.Renderer.Paint = new VehiclePaint { Enabled = false, Primary = new Color4(1, 0, 0, 1) };
                var off = Shot(f);
                Check("disabled-equals-stock", MeanAbsDiff(stock, off) < 3.0, MeanAbsDiff(stock, off).ToString("0.00"));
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
