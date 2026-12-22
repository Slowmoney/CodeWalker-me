using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.World;
using System.Numerics;
using CodeWalker.Mathematics;
using Vortice.Direct3D11;

namespace CodeWalker.Studio
{
    /// <summary>
    /// Vehicle pictures for the browser. A picture is rendered on demand by a second renderer that draws into a window which is never
    /// shown (its own thread and graphics device, so the main 3D view is not touched), one vehicle at a time, newest request first,
    /// and kept on disk as <c>name.key.png</c>; the key follows gta5.exe, so a game update starts afresh. Nothing is rendered until
    /// the first request, and a picture that is on disk never renders again.
    /// </summary>
    public class ThumbnailService : IDisposable
    {
        public const int Width = 256, Height = 160;

        private readonly GameFileCache gfc;
        private readonly string cacheDir;
        private readonly string key;
        private readonly ConcurrentDictionary<string, Image> memory = new ConcurrentDictionary<string, Image>();
        private readonly HashSet<string> missingOnDisk = new HashSet<string>();     //looked for on disk and not found (until rendered)
        private readonly HashSet<string> failed = new HashSet<string>();
        private readonly List<string> queue = new List<string>();                   //last = newest
        private readonly object sync = new object();
        private readonly ManualResetEvent wake = new ManualResetEvent(false);
        private Thread worker;
        private volatile bool disposed;
        private volatile ThumbnailHost host;
        private int rendersDone;
        private const int MaxQueued = 48;

        public ThumbnailService(GameFileCache gfc, DataLoop loop, string cacheDir, string buildKey)
        {
            this.gfc = gfc;
            this.cacheDir = cacheDir;
            key = string.IsNullOrEmpty(buildKey) ? "nokey" : buildKey;
        }

        /// <summary>A picture is ready (the name of the vehicle). Raised on the worker thread.</summary>
        public event Action<string> Ready;
        /// <summary>A picture could not be made (name, reason). Not retried in this session.</summary>
        public event Action<string, string> Failed;

        public bool HostStarted { get { return host != null; } }
        public int HostFramesRendered { get { var h = host; return h == null ? 0 : h.FramesRendered; } }
        public int RendersDone { get { return rendersDone; } }

        /// <summary>Short text that changes when gta5.exe does (its size and last write time); never throws.</summary>
        public static string BuildKey(string gtaFolder)
        {
            try
            {
                var fi = new FileInfo(Path.Combine(gtaFolder ?? "", "GTA5.exe"));
                if (fi.Exists)
                {
                    long h = fi.Length * 31 + fi.LastWriteTimeUtc.Ticks;
                    return ((uint)(h ^ (h >> 32))).ToString("x8");
                }
            }
            catch { }
            return "noexe";
        }

        private string PathOf(string name) { return Path.Combine(cacheDir, name + "." + key + ".png"); }

        /// <summary>Names whose pictures are kept in memory only (a model from the open project changes without gta5.exe changing).</summary>
        public Func<string, bool> MemoryOnly;

        private bool IsMemoryOnly(string name) { var f = MemoryOnly; return (f != null) && f(name); }

        /// <summary>Drops the pictures of these names (memory and the "failed" mark) so that they are made again when asked for.</summary>
        public void Forget(IEnumerable<string> names)
        {
            if (names == null) return;
            foreach (var n in names)
            {
                var name = (n ?? "").ToLowerInvariant();
                Image img;
                if (memory.TryRemove(name, out img)) img.Dispose();
                lock (sync) { failed.Remove(name); missingOnDisk.Remove(name); }
            }
        }

        /// <summary>The picture if it is in memory or on disk; null otherwise (then <see cref="Request"/> it). Never renders.</summary>
        public Image TryGet(string name)
        {
            if (disposed || string.IsNullOrEmpty(name)) return null;
            name = name.ToLowerInvariant();
            Image img;
            if (memory.TryGetValue(name, out img)) return img;
            if (IsMemoryOnly(name)) return null;
            lock (sync) { if (missingOnDisk.Contains(name)) return null; }
            try
            {
                var path = PathOf(name);
                if (File.Exists(path))
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (var raw = Image.FromStream(fs))
                    {
                        img = new Bitmap(raw);       //an independent copy: the file is not held open
                    }
                    memory[name] = img;
                    return img;
                }
            }
            catch { }
            lock (sync) { missingOnDisk.Add(name); }
            return null;
        }

        /// <summary>Asks for a picture to be made (once). Cheap; the newest requests go first and only the last few dozen are kept.</summary>
        public void Request(string name)
        {
            if (disposed || string.IsNullOrEmpty(name)) return;
            name = name.ToLowerInvariant();
            if (TryGet(name) != null) return;
            lock (sync)
            {
                if (failed.Contains(name)) return;
                queue.Remove(name);
                queue.Add(name);
                if (queue.Count > MaxQueued) queue.RemoveRange(0, queue.Count - MaxQueued);   //scrolled past: the oldest are dropped
                if (worker == null)
                {
                    worker = new Thread(Work) { IsBackground = true, Name = "StudioThumbnails", Priority = ThreadPriority.BelowNormal };
                    worker.Start();
                }
            }
            wake.Set();
        }

        private string Next()
        {
            lock (sync)
            {
                if (queue.Count == 0) { wake.Reset(); return null; }
                var n = queue[queue.Count - 1];
                queue.RemoveAt(queue.Count - 1);
                return n;
            }
        }

        private void Work()
        {
            try
            {
                while (!disposed)
                {
                    var name = Next();
                    if (name == null) { wake.WaitOne(500); continue; }
                    if (TryGet(name) != null) continue;
                    try { RenderOne(name); }
                    catch (Exception ex) { if (!disposed) Fail(name, ex.Message); }
                }
            }
            catch { }
        }

        private void Fail(string name, string why)
        {
            lock (sync) failed.Add(name);
            var h = Failed;
            if (h != null) try { h(name, why); } catch { }
        }

        private void RenderOne(string name)
        {
            if (host == null)
            {
                var created = ThumbnailHost.Start(gfc);
                if (disposed) { if (created != null) created.Stop(); return; }
                if (created == null) { Fail(name, "the graphics device for pictures could not be created"); return; }
                host = created;
            }
            var h = host;
            if (h == null) return;

            var v = new Vehicle();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Func<bool> giveUp = () => disposed || clock.Elapsed.TotalSeconds > 30;      //closed, or the model never loads
            VehicleLoader.Init(v, name, gfc, true, giveUp);
            if (disposed) return;
            if (v.Yft == null) { Fail(name, (v.InitData == null) ? "unknown vehicle" : "no model file"); return; }

            using (var bmp = h.Draw(v, () => disposed))
            {
                if (disposed) return;
                if (bmp == null) { Fail(name, "nothing was drawn"); return; }
                if (!IsMemoryOnly(name))
                {
                    Directory.CreateDirectory(cacheDir);
                    var path = PathOf(name);
                    var tmp = path + ".tmp";
                    bmp.Save(tmp, ImageFormat.Png);
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(tmp, path);
                }
                memory[name] = new Bitmap(bmp);
            }
            Interlocked.Increment(ref rendersDone);
            var r = Ready;
            if (r != null) try { r(name); } catch { }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            wake.Set();
            Thread w;
            lock (sync) { queue.Clear(); w = worker; }
            if (w != null && w != Thread.CurrentThread) w.Join(10000);
            var h = host;
            host = null;
            if (h != null) h.Stop();
            foreach (var img in memory.Values) img.Dispose();
            memory.Clear();
        }
    }

    /// <summary>
    /// The window nobody sees: owns a Renderer of its own on its own UI thread and draws one vehicle at a time at the size of a picture.
    /// While idle it draws nothing and sleeps, so it costs no GPU.
    /// </summary>
    internal class ThumbnailHost : Form, DXForm, IDXHost
    {
        private readonly GameFileCache gfc;
        private readonly Panel surface = new Panel();
        private Renderer renderer;
        private VehicleModApplier mods;
        private Thread thread;
        private ApplicationContext context;
        private readonly Camera camera;
        private readonly Entity camEntity = new Entity();
        private volatile Vehicle vehicle;
        private volatile bool open;
        private Thread contentThread;
        private volatile bool worldReady;
        private volatile bool rendererReady;

        public Form Form { get { return this; } }
        public Control RenderControl { get { return surface; } }

        private ThumbnailHost(GameFileCache gfc)
        {
            this.gfc = gfc;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new System.Drawing.Size(ThumbnailService.Width, ThumbnailService.Height);
            surface.Dock = DockStyle.Fill;
            Controls.Add(surface);
            renderer = new Renderer(this, gfc);
            camera = renderer.camera;
            mods = new VehicleModApplier(gfc, renderer) { LoadExternalParts = false };
        }

        /// <summary>Starts the host thread and waits until its renderer runs. Null when that fails.</summary>
        public static ThumbnailHost Start(GameFileCache gfc)
        {
            ThumbnailHost host = null;
            var done = new ManualResetEvent(false);
            var t = new Thread(() =>
            {
                try
                {
                    host = new ThumbnailHost(gfc);
                    host.context = new ApplicationContext();
                    host.thread = Thread.CurrentThread;
                    var handle = host.Handle;              //creates the window without showing it
                    host.surface.CreateControl();
                    if (!host.renderer.Init()) { host = null; done.Set(); return; }
                    host.renderer.Start();
                    host.rendererReady = true;
                    done.Set();
                    Application.Run(host.context);
                }
                catch { host = null; done.Set(); }
            }) { IsBackground = true, Name = "StudioThumbnailHost" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            if (!done.WaitOne(60000) || host == null) return null;
            var h = host;
            System.Threading.Tasks.Task.Run(() => h.InitWorld());
            return h;
        }

        private void InitWorld()
        {
            try
            {
                renderer.timecycle.Init(gfc, s => { });
                renderer.timecycle.SetTime(renderer.timeofday);
                renderer.weather.Init(gfc, s => { }, renderer.timecycle);
                renderer.clouds.Init(gfc, s => { }, renderer.weather);
                worldReady = true;
            }
            catch { }
        }

        /// <summary>Draws the vehicle and returns the picture, or null if nothing showed up in time or the caller gave up.</summary>
        public Bitmap Draw(Vehicle v, Func<bool> cancelled)
        {
            capturing = true;
            try { return DrawCore(v, cancelled); }
            finally { capturing = false; }
        }

        private Bitmap DrawCore(Vehicle v, Func<bool> cancelled)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (!worldReady && sw.Elapsed.TotalSeconds < 30) { if (cancelled()) return null; Thread.Sleep(20); }

            vehicle = null;
            lock (renderer.RenderSyncRoot)
            {
                mods.Load(v);
                mods.Apply(v);                    //nothing chosen: hides the bolt-on parts that sit inside the fragment
                var dr = v.Yft?.Fragment?.Drawable;
                float rad = (dr != null) ? Math.Max(0.5f, dr.BoundingSphereRadius) : 3f;
                camEntity.Position = (dr != null) ? dr.BoundingCenter : Vector3.Zero;
                camera.TargetDistance = rad * 1.9f; camera.CurrentDistance = rad * 1.9f;
                camera.UpdateProj = true;
            }

            var empty = StableEmptyScene(sw, cancelled);     //the same scene without the car, to tell when the car has appeared
            if (empty == null) return null;
            vehicle = v;
            Bitmap last = null;
            int steady = 0;
            try
            {
                while (sw.Elapsed.TotalSeconds < 40)
                {
                    if (cancelled()) return null;
                    var frame = Capture(cancelled);
                    if (frame == null) return null;
                    if (Environment.GetEnvironmentVariable("STUDIO_THUMB_LOG") != null)
                        Console.WriteLine("thumb " + v.Name + " t=" + sw.Elapsed.TotalSeconds.ToString("0.00") + " vsEmpty=" + Differs(frame, empty) + " vsLast=" + (last != null ? Differs(frame, last) : -1) + " dist=" + camera.CurrentDistance + " rad=" + (v.Yft?.Fragment?.Drawable?.BoundingSphereRadius) + " pos=" + MathCompat.ToText(camEntity.Position));
                    bool carThere = Differs(frame, empty) > 2500;      //a car covers a good part of the picture; a bit of sky or a part that came in first does not
                    bool same = (last != null) && (Differs(frame, last) < 60);
                    steady = (carThere && same) ? steady + 1 : 0;
                    if (steady >= 3) { last.Dispose(); return frame; }      //textures stream in a few frames after the model: wait until it stops changing
                    if (last != null) last.Dispose();
                    last = frame;
                }
                return null;
            }
            finally
            {
                vehicle = null;
                empty.Dispose();
                if (last != null && sw.Elapsed.TotalSeconds >= 40) last.Dispose();
            }
        }

        /// <summary>The first frames of a new renderer are not the sky yet; take the empty scene once two frames in a row agree.</summary>
        private Bitmap StableEmptyScene(System.Diagnostics.Stopwatch sw, Func<bool> cancelled)
        {
            Bitmap prev = null;
            for (int i = 0; i < 80 && sw.Elapsed.TotalSeconds < 35; i++)
            {
                if (cancelled()) { if (prev != null) prev.Dispose(); return null; }
                var f = Capture(cancelled);
                if (f == null) { if (prev != null) prev.Dispose(); return null; }
                if (prev != null)
                {
                    if (Differs(f, prev) < 60) { prev.Dispose(); return f; }
                    prev.Dispose();
                }
                prev = f;
            }
            return prev;
        }

        private Bitmap Capture(Func<bool> cancelled)
        {
            var t = renderer.DXMan.CaptureNextFrame();
            while (!t.Wait(200))
            {
                if (cancelled() || !open) return null;
            }
            return t.Result;
        }

        private static int Differs(Bitmap a, Bitmap b)
        {
            int n = 0;
            int w = Math.Min(a.Width, b.Width), h = Math.Min(a.Height, b.Height);
            for (int y = 0; y < h; y += 2)
                for (int x = 0; x < w; x += 2)
                {
                    var p = a.GetPixel(x, y); var q = b.GetPixel(x, y);
                    if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 45) n++;
                }
            return n * 4;      //sampled every 2nd pixel in both directions
        }

        public void Stop()
        {
            open = false;
            try
            {
                if (IsHandleCreated && !IsDisposed)
                    Invoke(new Action(() => { try { Close(); } catch { } context?.ExitThread(); }));
            }
            catch { }
            try { if (thread != null && thread != Thread.CurrentThread) thread.Join(5000); } catch { }
        }

        //------------------------------------------------------------------ DXForm

        public void InitScene(ID3D11Device device)
        {
            renderer.DeviceCreated(device, surface.ClientSize.Width, surface.ClientSize.Height);
            camera.FollowEntity = camEntity;
            camEntity.Position = Vector3.Zero;
            camEntity.Orientation = MathCompat.LookAtLH(Vector3.Zero, MathCompat.Up, MathCompat.ForwardLH);
            camera.TargetDistance = 6.0f; camera.CurrentDistance = 6.0f;
            camera.TargetRotation.Y = 0.2f; camera.CurrentRotation.Y = 0.2f;
            camera.TargetRotation.X = 0.75f * (float)Math.PI; camera.CurrentRotation.X = 0.75f * (float)Math.PI;
            renderer.shaders.deferred = false;
            renderer.SelectionFlagsTestAll = true;
            renderer.rendercollisionmeshes = false;
            renderer.renderskeletons = false;
            renderer.renderfragwindows = false;

            open = true;
            contentThread = new Thread(() =>
            {
                while (open)    //GPU resources for loaded drawables
                {
                    bool pending = renderer.ContentThreadProc();
                    if (!pending) Thread.Sleep(1);
                }
            }) { IsBackground = true, Name = "StudioThumbnailContent" };
            contentThread.Start();
        }

        public void CleanupScene()
        {
            open = false;
            var ct = contentThread;     //the device must not go away while this thread is creating a GPU resource
            if (ct != null && ct != Thread.CurrentThread) ct.Join(5000);
            bool locked = Monitor.TryEnter(renderer.RenderSyncRoot, 3000);
            try { renderer.DeviceDestroyed(); }
            finally { if (locked) Monitor.Exit(renderer.RenderSyncRoot); }
        }

        public void RenderScene(ID3D11DeviceContext deviceContext)
        {
            var v = vehicle;
            if (!open) return;
            if (!worldReady || (v == null && !capturing)) { Thread.Sleep(25); return; }   //idle: no picture wanted, don't spin the GPU
            gfc.BeginFrame();
            if (!Monitor.TryEnter(renderer.RenderSyncRoot, 50)) return;
            try
            {
                renderer.Update(0.016f, 0, 0);
                renderer.BeginRender(deviceContext);
                if (worldReady) renderer.RenderSkyAndClouds();
                renderer.SelectedDrawable = null;
                if (v != null) renderer.RenderVehicle(v, null);
                renderer.RenderQueued();
                renderer.RenderFinalPass();
                renderer.EndRender();
                Interlocked.Increment(ref framesRendered);
            }
            finally { Monitor.Exit(renderer.RenderSyncRoot); }
        }

        private volatile bool capturing;
        private int framesRendered;
        public int FramesRendered { get { return framesRendered; } }

        public void BuffersResized(int w, int h) { renderer.BuffersResized(w, h); }
        public bool ConfirmQuit() { return true; }
    }
}
