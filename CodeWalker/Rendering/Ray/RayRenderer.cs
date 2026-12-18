using CodeWalker.GameFiles;
using CodeWalker.World;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Vortice.Direct3D11;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>
    /// The «Ray» mode: owns the D3D12 side (RayDevice, RayOutput) and makes one window frame per Frame call.
    /// Everything D3D12 is created on the first Frame and freed by Release (Renderer calls it when the mode is left),
    /// so the mode costs nothing while it is off.
    /// </summary>
    public class RayRenderer : IDisposable
    {
        public bool Supported = true;
        public string Reason = "";
        public RaySettings Settings;
        /// <summary>Accumulated samples per pixel of the current picture.</summary>
        public int Samples;
        /// <summary>One line for the status bar.</summary>
        public string Status = "";

        public ID3D11ShaderResourceView OutputSRV => output?.D3D11SRV;
        /// <summary>Gathers the world around the camera (CPU side; kept between frames, cleared by Release).</summary>
        public readonly RaySceneGatherer Gatherer = new RaySceneGatherer();
        public RayScene Scene;
        private long freeVramTicks;
        private long freeVram;

        private readonly ID3D11Device d3d11;
        private RayDevice ray;
        private RayOutput output;
        private RayGpuScene gpuScene;
        private RaySkyMap skyMap;
        private RayIntegrator integrator;
        private RayLights lamps;
        private List<DrawableGeometry> waterMeshes;
        private long waterKey;
        private RayScene sceneShown;
        private int sceneVersion = -1;
        private string settingsKey;
        private string lastLightKey;
        private float[] lastCam;
        private int passes = 1;
        /// <summary>Tracing stops here (the picture is kept).</summary>
        public const int MaxSamples = 4096;
        /// <summary>Geometry bytes turned into BLAS per window frame, so the window stays responsive while the scene loads.</summary>
        public const long BlasBytesPerFrame = 48L << 20;
        public double LastFrameMs;

        private static bool? probed;
        private static string probeReason = "";

        public RayRenderer(ID3D11Device d3d11)
        {
            this.d3d11 = d3d11;
            Settings = new RaySettings();
        }

        /// <summary>
        /// Whether this machine can run the mode (DXR 1.1, SM 6.5, sharing with D3D11); checked once with a short-lived
        /// D3D12 device and remembered. For the menu item and the MCP tool.
        /// </summary>
        public static bool Probe(ID3D11Device d3d11, out string reason)
        {
            if (!probed.HasValue)
            {
                using (var r = RayDevice.Create(d3d11))
                {
                    probed = r.Supported;
                    probeReason = r.Reason ?? "";
                    if (r.Supported)
                    {
                        try { using (new RayOutput(r, d3d11, 4, 4)) { } }
                        catch (Exception ex)
                        {
                            probed = false;
                            probeReason = "Не удалось передать кадр из D3D12 в окно: " + ex.Message;
                        }
                    }
                }
            }
            reason = probeReason;
            return probed.Value;
        }

        public void Frame(ID3D11DeviceContext ctx, Camera cam, RaySceneInput input, int w, int h, Renderer renderer = null)
        {
            if (!Supported) return;
            try
            {
                if (ray == null)
                {
                    ray = RayDevice.Create(d3d11);
                    if (!ray.Supported)
                    {
                        Fail(ray.Reason);
                        return;
                    }
                }
                if (output == null) output = new RayOutput(ray, d3d11, w, h);
                else output.Resize(w, h);
                if (gpuScene == null) gpuScene = new RayGpuScene(ray);
                if (skyMap == null) skyMap = new RaySkyMap(ray);
                if (lamps == null) lamps = new RayLights(ray);
                if (integrator == null) integrator = new RayIntegrator(ray, w, h);
                else if ((integrator.Width != w) || (integrator.Height != h)) integrator.Resize(w, h);

                bool reset = false;
                string sk = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}|{4}",
                    Settings.Bounces, Settings.AutoExposure, Settings.ExposureEV, Settings.EmissiveScale, Settings.LampScale);
                bool rebuild = sk != settingsKey;
                if (rebuild) { settingsKey = sk; reset = true; }

                //the world around the camera → instances, materials, BLAS, TLAS
                if (renderer != null)
                {
                    Gatherer.MemoryCeiling = RaySceneGatherer.CeilingBytes(Settings.MemoryMB, FreeVideoBytes());
                    Scene = Gatherer.Gather(input, renderer);
                }
                if ((Scene != null) && (rebuild || (Scene != sceneShown) || (Scene.Version != sceneVersion)))
                {
                    var items = BuildItems(Scene);
                    gpuScene.Set(items);
                    var keep = new HashSet<DrawableGeometry>();
                    foreach (var it in items) keep.Add(it.Geometry);
                    gpuScene.Blas.Evict(g => keep.Contains(g));
                    lamps.Build(Scene.Lights, Settings.LampScale);
                    sceneShown = Scene;
                    sceneVersion = Scene.Version;
                    reset = true;
                }
                if (gpuScene.Update(BlasBytesPerFrame)) reset = true;

                //sky
                float cloud = RaySky.Cloudiness(input.Weather), turb = RaySky.Turbidity(input.Weather);
                uint stars = StarTexture(renderer);
                if (skyMap.Update(input.SunDir, input.MoonDir, input.MoonPhase, turb, cloud, stars)) reset = true;

                //camera
                var fc = CameraConstants(cam, w, h);
                var camKey = new[] { fc.CamPos.X, fc.CamPos.Y, fc.CamPos.Z, fc.CamForward.X, fc.CamForward.Y, fc.CamForward.Z, fc.TanHalfFov, fc.Aspect };
                if ((lastCam == null) || !SameArray(lastCam, camKey)) { lastCam = camKey; reset = true; }

                fc.MaxBounces = (uint)Math.Clamp(Settings.Bounces, 1, 16);
                fc.SkyScale = 1;
                fc.SunRadius = RaySky.SunAngularRadius;
                fc.SunDir = SafeDir(input.SunDir);
                fc.MoonDir = SafeDir(input.MoonDir);
                fc.SunIlluminance = RaySky.SunIlluminance(fc.SunDir, turb, cloud);
                fc.MoonIlluminance = RaySky.MoonIlluminance(fc.MoonDir, input.MoonPhase) * ((1 - cloud) * (1 - cloud));
                fc.EmissiveScale = Settings.EmissiveScale;
                fc.ManualEV = Settings.AutoExposure ? -1000 : Settings.ExposureEV;
                fc.MinEV = RayIntegrator.SunMinEV(RaySky.Luminance(fc.SunIlluminance));
                fc.Bloom = Settings.Bloom;
                fc.HazeDensity = (Settings.Haze < 0) ? RaySky.HazeDensity(input.Weather) : Settings.Haze;
                fc.HazeFar = Settings.Radius;
                if (RaySky.Wet(input.Weather)) fc.Flags |= RayFrameConstants.FlagWet;
                //what changes the traced light starts the picture over (the glow is applied afresh every frame)
                string lightKey = fc.HazeDensity.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "|" + fc.HazeFar.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "|" + fc.Flags;
                if (lightKey != lastLightKey) { lastLightKey = lightKey; reset = true; }
                gpuScene.Bind(ref fc);
                skyMap.Bind(ref fc);
                lamps.Bind(ref fc);

                if (reset) integrator.Reset();
                if (integrator.Samples < MaxSamples)
                {
                    int n = Math.Min(passes, MaxSamples - integrator.Samples);
                    var sw = Stopwatch.StartNew();
                    ray.ExecuteAndWait(cl =>
                    {
                        if (fc.TlasAddress != 0) integrator.Dispatch(cl, fc, n);
                        integrator.Tonemap(cl, fc, output.TargetUav);
                    });
                    LastFrameMs = sw.Elapsed.TotalMilliseconds;
                    //passes per frame follow the time budget
                    double per = LastFrameMs / Math.Max(n, 1);
                    passes = (int)Math.Clamp(Math.Floor(Settings.BudgetMs / Math.Max(per, 0.05)), 1, 64);
                }
                output.SignalFrom12();
                output.WaitIn11(ctx);
                Samples = integrator.Samples;

                if (Scene != null)
                {
                    Status = string.Format("Ray: проходов {0}{1}, сцена — объектов {2}, ламп {3}, травы {4}, воды {5}, загружено {6:0}%{7}, ~{8:0} МБ{9}",
                        Samples, Samples >= MaxSamples ? " (готово)" : "", Scene.Entities.Count, Scene.Lights.Count, Scene.Grass.Count, Scene.Water.Count,
                        Scene.LoadProgress * 100, (Scene.Complete && gpuScene.PendingBlas == 0) ? "" : "…", Scene.EstimatedBytes / 1048576.0,
                        string.IsNullOrEmpty(Gatherer.LimitMessage) ? "" : "; " + Gatherer.LimitMessage);
                }
                else
                {
                    Status = "Ray: проходов " + Samples + ", сцена ещё не собрана";
                }
            }
            catch (Exception ex)
            {
                Fail("Ошибка Ray: " + ex.Message);
            }
        }

        private static bool SameArray(float[] a, float[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static Vector3 SafeDir(Vector3 v)
        {
            float l = v.Length();
            return (l > 1e-6f) ? v / l : Vector3.UnitZ;
        }

        /// <summary>The camera as a basis (CodeWalker world: Z up, right-handed); no camera: at the origin looking north.</summary>
        public static RayFrameConstants CameraConstants(Camera cam, int w, int h)
        {
            var f = SafeDir(cam?.ViewDirection ?? Vector3.UnitY);
            var hint = (Math.Abs(f.Z) > 0.999f) ? Vector3.UnitY : Vector3.UnitZ;
            var right = Vector3.Normalize(Vector3.Cross(f, hint));
            var up = Vector3.Cross(right, f);
            float fov = ((cam != null) && (cam.FieldOfView > 0.01f)) ? cam.FieldOfView : 1.0f;
            return new RayFrameConstants
            {
                CamPos = cam?.Position ?? Vector3.Zero, CamForward = f, CamRight = right, CamUp = up,
                TanHalfFov = (float)Math.Tan(fov * 0.5), Aspect = (float)Math.Max(w, 1) / Math.Max(h, 1),
                Width = (uint)Math.Max(w, 1), Height = (uint)Math.Max(h, 1),
            };
        }

        private uint StarTexture(Renderer renderer)
        {
            try
            {
                var ytd = renderer?.RayGameFiles?.GetYtd(2640562617); //skydome
                if ((ytd != null) && ytd.Loaded && (ytd.TextureDict?.Dict != null) && ytd.TextureDict.Dict.TryGetValue(1064311147, out var star)) //starfield
                {
                    uint i = gpuScene.Textures.Get(star);
                    if (i != gpuScene.Textures.Grey) return i;
                }
            }
            catch { }
            return uint.MaxValue;
        }

        /// <summary>One instance per entity geometry: world = entity × geometry model transform; material from its shader and textures.</summary>
        private List<RayGpuScene.Item> BuildItems(RayScene scene)
        {
            var items = new List<RayGpuScene.Item>();
            var tex = gpuScene.Textures;
            foreach (var e in scene.Entities)
            {
                var d = e.Drawable;
                if (d?.Geometries == null) continue;
                for (int i = 0; i < d.Geometries.Length; i++)
                {
                    var rg = d.Geometries[i];
                    if (rg?.DrawableGeom == null) continue;
                    Texture[] texs = ((e.Textures != null) && (i < e.Textures.Length)) ? e.Textures[i] : (((d.Textures != null) && (i < d.Textures.Length)) ? d.Textures[i] : null);
                    var mat = RayMaterials.FromGeometry(rg, texs, tex, Settings.EmissiveScale);
                    if (RayMaterials.Hidden(mat, tex)) continue;
                    var model = ((d.GeometryModelTransforms != null) && (i < d.GeometryModelTransforms.Length)) ? d.GeometryModelTransforms[i] : Matrix.Identity;
                    float tintV = 0.5f;
                    if ((texs != null) && (rg.TextureParamHashes != null))
                    {
                        for (int k = 0; k < Math.Min(texs.Length, rg.TextureParamHashes.Length); k++)
                        {
                            if ((rg.TextureParamHashes[k] == ShaderParamNames.TintPaletteSampler) && (texs[k] != null) && (texs[k].Height > 0))
                                tintV = (e.TintPaletteIndex + 0.5f) / texs[k].Height;
                        }
                    }
                    items.Add(new RayGpuScene.Item
                    {
                        Geometry = rg.DrawableGeom,
                        Material = mat,
                        World = RayAccel.EntityWorld(model, e.Scale, e.Orientation, e.Position),
                        TintV = tintV,
                    });
                }
            }
            //water.xml quads: one flat mesh per 16 000 quads, rebuilt only when the quads change
            long wk = scene.Water.Count;
            foreach (var q in scene.Water) wk = wk * 31 + q.Min.GetHashCode() * 7 + q.Max.GetHashCode() * 3 + q.Z.GetHashCode() + q.Type;
            if ((waterMeshes == null) || (wk != waterKey))
            {
                waterMeshes = RayWater.BuildMeshes(scene.Water);
                waterKey = wk;
            }
            var wm = RayWater.Material(tex);
            var id = RayAccel.EntityWorld(Matrix.Identity, Vector3.One, Quaternion.Identity, Vector3.Zero);
            foreach (var g in waterMeshes) items.Add(new RayGpuScene.Item { Geometry = g, Material = wm, World = id, TintV = 0.5f });
            return items;
        }

        /// <summary>Video memory the process may still take (DXGI budget minus what it uses), asked at most every 2 s.</summary>
        private long FreeVideoBytes()
        {
            long now = Environment.TickCount64;
            if ((freeVram > 0) && ((now - freeVramTicks) < 2000)) return freeVram;
            freeVramTicks = now;
            try
            {
                using var dxgiDevice = d3d11.QueryInterface<Vortice.DXGI.IDXGIDevice>();
                using var adapter = dxgiDevice.GetAdapter();
                using var adapter3 = adapter.QueryInterface<Vortice.DXGI.IDXGIAdapter3>();
                var info = adapter3.QueryVideoMemoryInfo(0, Vortice.DXGI.MemorySegmentGroup.Local);
                freeVram = Math.Max((long)info.Budget - (long)info.CurrentUsage, 0);
            }
            catch
            {
                freeVram = 4L << 30;
            }
            return freeVram;
        }

        private void Fail(string reason)
        {
            Supported = false;
            Reason = reason;
            Status = reason;
            Release();
        }

        /// <summary>Frees everything D3D12 (the next Frame makes it again).</summary>
        public void Release()
        {
            Gatherer.Clear();
            Scene = null;
            integrator?.Dispose(); integrator = null;
            lamps?.Dispose(); lamps = null;
            waterMeshes = null; waterKey = 0;
            skyMap?.Dispose(); skyMap = null;
            gpuScene?.Dispose(); gpuScene = null;
            sceneVersion = -1; sceneShown = null; lastCam = null; settingsKey = null; passes = 1;
            output?.Dispose(); output = null;
            ray?.Dispose(); ray = null;
            Samples = 0;
        }

        public void Dispose()
        {
            Release();
        }
    }
}
