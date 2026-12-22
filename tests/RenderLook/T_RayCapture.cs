using CodeWalker.Rendering.Ray;
using CodeWalker.World;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterRayCapture()
        {
            Register("RayExr", T_RayExr);
            Register("RayCapturePlan", T_RayCapturePlan);
            Register("RayCapture", T_RayCapture);
            Register("RayCaptureSnapshot", T_RayCaptureSnapshot);
            Register("RayCaptureBudget", T_RayCaptureBudget);
            Register("RayCaptureCancel", T_RayCaptureCancel);
            Register("RayGraphicsForm", T_RayGraphicsForm);
            Register("RayStatusLine", T_RayStatusLine);
            Register("RayCaptureForm", T_RayCaptureForm);
        }

        static string CaptureDir()
        {
            var d = Path.Combine(Path.GetTempPath(), "cw_raycapture_" + Environment.ProcessId);
            Directory.CreateDirectory(d);
            return d;
        }

        /// <summary>A minimal OpenEXR reader for the writer's own files: header attributes, offsets, scanlines of half channels.</summary>
        static Dictionary<string, float[]> ReadExr(string path, out int w, out int h, out uint magic, out string[] channels, out byte compression)
        {
            var b = File.ReadAllBytes(path);
            int p = 0;
            magic = BitConverter.ToUInt32(b, p); p += 4;
            p += 4; //version
            string Str() { int s = p; while (b[p] != 0) p++; var r = Encoding.ASCII.GetString(b, s, p - s); p++; return r; }
            var chans = new List<string>();
            var types = new List<int>();
            int x0 = 0, y0 = 0, x1 = -1, y1 = -1;
            compression = 255;
            while (true)
            {
                string name = Str();
                if (name.Length == 0) break;
                string type = Str();
                int size = BitConverter.ToInt32(b, p); p += 4;
                int start = p;
                if (name == "channels")
                {
                    while (b[p] != 0)
                    {
                        chans.Add(Str());
                        types.Add(BitConverter.ToInt32(b, p));
                        p += 16;
                    }
                }
                else if (name == "dataWindow")
                {
                    x0 = BitConverter.ToInt32(b, p); y0 = BitConverter.ToInt32(b, p + 4);
                    x1 = BitConverter.ToInt32(b, p + 8); y1 = BitConverter.ToInt32(b, p + 12);
                }
                else if (name == "compression") compression = b[p];
                p = start + size;
            }
            w = x1 - x0 + 1; h = y1 - y0 + 1;
            channels = chans.ToArray();
            var data = new Dictionary<string, float[]>();
            foreach (var c in chans) data[c] = new float[w * h];
            var offsets = new long[h];
            for (int y = 0; y < h; y++) { offsets[y] = BitConverter.ToInt64(b, p); p += 8; }
            for (int y = 0; y < h; y++)
            {
                int q = (int)offsets[y];
                int line = BitConverter.ToInt32(b, q) - y0; q += 8;
                for (int c = 0; c < chans.Count; c++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        data[chans[c]][line * w + x] = (types[c] == 1) ? (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(b, q)) : float.NaN;
                        q += 2;
                    }
                }
            }
            return data;
        }

        static void T_RayExr()
        {
            var path = Path.Combine(CaptureDir(), "exr4x2.exr");
            var rgb = new float[4 * 2 * 3];
            for (int i = 0; i < rgb.Length; i++) rgb[i] = (i == 5) ? 1234.5f : (i * 0.37f + 0.01f);
            ExrWriter.Write(path, 4, 2, rgb);
            var d = ReadExr(path, out int w, out int h, out uint magic, out var ch, out byte comp);
            Check("ray-exr-magic", magic == 20000630, magic.ToString());
            Check("ray-exr-size", (w == 4) && (h == 2), w + "x" + h);
            Check("ray-exr-channels", string.Join(",", ch) == "B,G,R", string.Join(",", ch));
            Check("ray-exr-uncompressed", comp == 0, comp.ToString());
            float worst = 0;
            for (int i = 0; i < 8; i++)
            {
                worst = Math.Max(worst, Math.Abs(d["R"][i] - rgb[i * 3 + 0]) / Math.Max(rgb[i * 3 + 0], 1e-3f));
                worst = Math.Max(worst, Math.Abs(d["G"][i] - rgb[i * 3 + 1]) / Math.Max(rgb[i * 3 + 1], 1e-3f));
                worst = Math.Max(worst, Math.Abs(d["B"][i] - rgb[i * 3 + 2]) / Math.Max(rgb[i * 3 + 2], 1e-3f));
            }
            Check("ray-exr-values", worst < 1.0f / 1024, worst.ToString("R"));
        }

        /// <summary>Review Focus 1: one GPU submission of a capture stays inside the budget — rows of the picture, or several passes of all of it.</summary>
        static void T_RayCapturePlan()
        {
            RayCapture.Plan(0, 4320, 12, 4096, out int r0, out int n0);
            Check("ray-plan-first", (r0 == 8) && (n0 == 1), r0 + " rows " + n0);
            RayCapture.Plan(0.5, 4320, 50, 4096, out int r1, out int n1);
            Check("ray-plan-rows", (r1 == 96) && (n1 == 1), r1 + " rows " + n1);
            RayCapture.Plan(0.001, 1024, 50, 4096, out int r2, out int n2);
            Check("ray-plan-passes", (r2 == 1024) && (n2 == 48), r2 + " rows " + n2);
            RayCapture.Plan(0.001, 1024, 50, 5, out int r3, out int n3);
            Check("ray-plan-last-passes", (r3 == 1024) && (n3 == 5), r3 + " rows " + n3);
            RayCapture.Plan(100, 4320, 12, 4096, out int r4, out int n4);
            Check("ray-plan-slow", (r4 == 8) && (n4 == 1), r4 + " rows " + n4);
        }

        /// <summary>A RayRenderer over a water plane (no game files needed), the camera above it looking at the horizon.</summary>
        static RayRenderer CaptureRenderer(out Camera cam)
        {
            var rr = new RayRenderer(rayD3D11);
            rr.Scene = new RayScene { Complete = true, LoadProgress = 1, Radius = 1500 };
            rr.Scene.Water.Add(new RayWaterQuad { Min = new Vector2(-2000, -2000), Max = new Vector2(2000, 2000), Z = 0, Type = 0 });
            cam = new Camera(0.1f, 1, 1.0f) { Position = new Vector3(0, 0, 20), ViewDirection = MathCompat.Normalize(new Vector3(0, 1, -0.15f)) };
            return rr;
        }

        static RaySceneInput CaptureInput(float hour)
        {
            float a = (hour - 6) / 12 * (float)Math.PI; //sun from the east at 6 to the west at 18
            var sun = MathCompat.Normalize(new Vector3((float)Math.Cos(a), 0.3f, (float)Math.Sin(a)));
            return new RaySceneInput { TimeOfDay = hour, Weather = "CLEAR", SunDir = sun, MoonDir = -sun, MoonPhase = 1 };
        }

        /// <summary>Drives Frame like the window does until the capture ends (or 4000 frames); `change` runs after the first frame.</summary>
        static RayCaptureResult RunCapture(RayRenderer rr, Camera cam, RaySceneInput input, RayCaptureRequest req, Action<Camera> change = null, CancellationToken ct = default, int warm = 0)
        {
            var ctx = rayD3D11.ImmediateContext;
            for (int i = 0; i < warm; i++) rr.Frame(ctx, cam, input, 64, 48); //the window has traced before the press (shaders compiled)
            var task = rr.Capture(req, null, ct);
            for (int i = 0; (i < 4000) && !task.IsCompleted; i++)
            {
                rr.Frame(ctx, cam, input, 64, 48);
                if (i == 0) change?.Invoke(cam);
                if (rr.Capturing == false) Thread.Sleep(1); //files are written off the render thread
            }
            if (!task.Wait(60000)) throw new TimeoutException("capture did not finish: " + rr.Status);
            return task.Result;
        }

        static double MeanPng(string path, out int w, out int h)
        {
            using var bmp = new System.Drawing.Bitmap(path);
            w = bmp.Width; h = bmp.Height;
            double s = 0;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    var c = bmp.GetPixel(x, y);
                    s += c.R + c.G + c.B;
                }
            }
            return s / (w * h * 3);
        }

        static void T_RayCapture()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-capture")) return;
            using var rr = CaptureRenderer(out var cam);
            var input = CaptureInput(10);
            var res = RunCapture(rr, cam, input, new RayCaptureRequest { Width = 64, Height = 64, Samples = 64, Folder = CaptureDir(), BaseName = "cap64" });
            Check("ray-capture-supported", rr.Supported, rr.Reason);
            Check("ray-capture-files", File.Exists(res.PngPath) && File.Exists(res.ExrPath), res.PngPath + " " + res.ExrPath);
            double mean = MeanPng(res.PngPath, out int w, out int h);
            Check("ray-capture-png-size", (w == 64) && (h == 64), w + "x" + h);
            Check("ray-capture-not-black", mean > 10, mean.ToString("0.0"));
            Check("ray-capture-samples", res.Samples == 64, res.Samples.ToString());
            ReadExr(res.ExrPath, out int ew, out int eh, out _, out _, out _);
            Check("ray-capture-exr-size", (ew == 64) && (eh == 64), ew + "x" + eh);
            Check("ray-capture-ended", !rr.Capturing, rr.Status);
        }

        /// <summary>Review Focus 4: the camera, time and weather at the press are what the file shows.</summary>
        static void T_RayCaptureSnapshot()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-capture-snapshot")) return;
            var dir = CaptureDir();
            double Mean(Action<Camera> change, RaySceneInput input, string name)
            {
                using var rr = CaptureRenderer(out var cam);
                var res = RunCapture(rr, cam, input, new RayCaptureRequest { Width = 64, Height = 64, Samples = 128, Folder = dir, BaseName = name }, change);
                return MeanPng(res.PngPath, out _, out _);
            }
            var day = CaptureInput(10);
            double still = Mean(null, day, "snap_still");
            double moved = Mean(c =>
            {
                c.Position = new Vector3(300, -50, 2);
                c.ViewDirection = MathCompat.Normalize(new Vector3(-1, 0, -0.6f));
                day.TimeOfDay = 18.9f;
                day.SunDir = MathCompat.Normalize(new Vector3(-1, 0.3f, -0.05f));
                day.MoonDir = -day.SunDir;
                day.Weather = "FOGGY";
            }, day, "snap_moved");
            double evening = Mean(null, CaptureInput(18.9f), "snap_evening");
            Check("ray-capture-snapshot-kept", Math.Abs(moved - still) <= 0.02 * still, still.ToString("0.00") + " vs " + moved.ToString("0.00"));
            Check("ray-capture-snapshot-sensitive", Math.Abs(evening - still) > 0.1 * still, still.ToString("0.00") + " vs evening " + evening.ToString("0.00"));
        }

        static T FormControl<T>(System.Windows.Forms.Form f, string name) where T : System.Windows.Forms.Control
        {
            var c = f.Controls.Find(name, true);
            return (c.Length > 0) ? c[0] as T : null;
        }

        /// <summary>«Графика» in Ray shows the Ray section; its controls write RaySettings and follow changes made elsewhere (MCP).</summary>
        static void T_RayGraphicsForm()
        {
            var look = new CodeWalker.Rendering.RenderLookSettings();
            look.TrySet("mode", "ray", out _);
            using var f = new CodeWalker.Rendering.GraphicsForm(look);
            Check("ray-gfx-section", f.ShowsRay, "");
            var bounces = FormControl<System.Windows.Forms.NumericUpDown>(f, "rayBounces");
            var radius = FormControl<System.Windows.Forms.NumericUpDown>(f, "rayRadius");
            var auto = FormControl<System.Windows.Forms.CheckBox>(f, "rayAutoExposure");
            var ev = FormControl<System.Windows.Forms.NumericUpDown>(f, "rayEV");
            var lamps = FormControl<System.Windows.Forms.NumericUpDown>(f, "rayLampScale");
            var emis = FormControl<System.Windows.Forms.NumericUpDown>(f, "rayEmissiveScale");
            var budget = FormControl<System.Windows.Forms.NumericUpDown>(f, "rayBudget");
            var bloom = FormControl<System.Windows.Forms.TrackBar>(f, "rayBloom");
            var hazeAuto = FormControl<System.Windows.Forms.CheckBox>(f, "rayHazeAuto");
            var haze = FormControl<System.Windows.Forms.NumericUpDown>(f, "rayHaze");
            var memory = FormControl<System.Windows.Forms.NumericUpDown>(f, "rayMemory");
            bool all = (bounces != null) && (radius != null) && (auto != null) && (ev != null) && (lamps != null) && (emis != null) &&
                (budget != null) && (bloom != null) && (hazeAuto != null) && (haze != null) && (memory != null);
            Check("ray-gfx-controls", all, "");
            if (!all) return;
            Check("ray-gfx-shows-values", (bounces.Value == 6) && (radius.Value == 1500) && auto.Checked && !ev.Enabled && (bloom.Value == 4) && hazeAuto.Checked, bounces.Value + " " + radius.Value + " " + bloom.Value);
            bounces.Value = 9; radius.Value = 800; auto.Checked = false; ev.Value = 11.5m; lamps.Value = 2; emis.Value = 0.5m; budget.Value = 20;
            bloom.Value = 25; hazeAuto.Checked = false; haze.Value = 0.001m; memory.Value = 2048;
            var r = look.Ray;
            Check("ray-gfx-writes", (r.Bounces == 9) && (r.Radius == 800) && !r.AutoExposure && (r.ExposureEV == 11.5f) && (r.LampScale == 2) && (r.EmissiveScale == 0.5f) &&
                (r.BudgetMs == 20) && (Math.Abs(r.Bloom - 0.25f) < 1e-6) && (Math.Abs(r.Haze - 0.001f) < 1e-7) && (r.MemoryMB == 2048),
                r.Bounces + " " + r.Radius + " " + r.AutoExposure + " " + r.ExposureEV + " " + r.LampScale + " " + r.EmissiveScale + " " + r.BudgetMs + " " + r.Bloom + " " + r.Haze + " " + r.MemoryMB);
            look.TrySet("bounces", "3", out _);
            look.TrySet("exposure", "auto", out _);
            Check("ray-gfx-follows", (bounces.Value == 3) && auto.Checked && !ev.Enabled, bounces.Value + " " + auto.Checked);
            look.TrySet("mode", "game", out _);
            Check("ray-gfx-hidden-in-game", !f.ShowsRay, "");
        }

        /// <summary>«Снять кадр…»: presets (window, 2K, 4K, 8K, own), passes (256/1024/4096/own), folder → the request.</summary>
        static void T_RayCaptureForm()
        {
            var dir = CaptureDir();
            using var f = new RayCaptureForm(1280, 720, dir);
            var size = FormControl<System.Windows.Forms.ComboBox>(f, "rayCaptureSize");
            var custom = FormControl<System.Windows.Forms.TextBox>(f, "rayCaptureCustom");
            var passes = FormControl<System.Windows.Forms.ComboBox>(f, "rayCapturePasses");
            var own = FormControl<System.Windows.Forms.NumericUpDown>(f, "rayCapturePassesCustom");
            bool all = (size != null) && (custom != null) && (passes != null) && (own != null);
            Check("ray-capform-controls", all, "");
            if (!all) return;
            var q = f.BuildRequest();
            Check("ray-capform-default", (q.Width == 3840) && (q.Height == 2160) && (q.Samples == 1024) && (q.Folder == dir), q.Width + "x" + q.Height + " " + q.Samples + " " + q.Folder);
            size.SelectedIndex = 0;
            q = f.BuildRequest();
            Check("ray-capform-window", (q.Width == 1280) && (q.Height == 720), q.Width + "x" + q.Height);
            size.SelectedIndex = 3;
            q = f.BuildRequest();
            Check("ray-capform-8k", (q.Width == 7680) && (q.Height == 4320), q.Width + "x" + q.Height);
            size.SelectedIndex = 4; custom.Text = "2000 x 1000"; passes.SelectedIndex = 3; own.Value = 300;
            q = f.BuildRequest();
            Check("ray-capform-own", (q.Width == 2000) && (q.Height == 1000) && (q.Samples == 300), q.Width + "x" + q.Height + " " + q.Samples);
            custom.Text = "abc";
            bool bad = false;
            try { f.BuildRequest(); } catch (ArgumentException) { bad = true; }
            Check("ray-capform-bad", bad, "");
            int mb = RayCaptureForm.VideoMemoryMB(7680, 4320);
            Check("ray-capform-memory", (mb > 1000) && (mb < 1600), mb + " MB at 8K");
        }

        static void T_RayStatusLine()
        {
            var scene = new RayScene { Complete = true, LoadProgress = 1 };
            string a = RayRenderer.StatusLine(scene, true, 120, 85.3e6, null, null);
            Check("ray-status-running", a == "Ray: 120 проходов, 85,3 Млуч/с", a);
            var loading = new RayScene { Complete = false, LoadProgress = 0.42f };
            string b = RayRenderer.StatusLine(loading, false, 0, 0, null, null);
            Check("ray-status-loading", b == "Ray: подгрузка 42%", b);
            string c = RayRenderer.StatusLine(loading, false, 0, 0, "радиус уменьшен до 900 м", "3840×2160");
            Check("ray-status-capture-loading", c == "Ray: снимок 3840×2160 — подгрузка 42%; радиус уменьшен до 900 м", c);
            string d = RayRenderer.StatusLine(scene, true, RayRenderer.MaxSamples, 1e6, null, null);
            Check("ray-status-done", d.StartsWith("Ray: 4096 проходов (готово)"), d);
        }

        /// <summary>Cancel and leaving the mode end the task, free the capture and let the window trace again.</summary>
        static void T_RayCaptureCancel()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-capture-cancel")) return;
            var ctx = rayD3D11.ImmediateContext;
            using var rr = CaptureRenderer(out var cam);
            var input = CaptureInput(10);
            using var cts = new CancellationTokenSource();
            var t = rr.Capture(new RayCaptureRequest { Width = 512, Height = 512, Samples = 60000, Folder = CaptureDir(), BaseName = "cancel" }, null, cts.Token);
            for (int i = 0; i < 5; i++) rr.Frame(ctx, cam, input, 64, 48);
            cts.Cancel();
            rr.Frame(ctx, cam, input, 64, 48);
            bool cancelled = false;
            try { t.Wait(5000); } catch (AggregateException) { cancelled = t.IsCanceled; }
            Check("ray-capture-cancel-task", cancelled, t.Status.ToString());
            Check("ray-capture-cancel-free", !rr.Capturing, rr.Status);
            int s0 = rr.Samples;
            for (int i = 0; i < 3; i++) rr.Frame(ctx, cam, input, 64, 48);
            Check("ray-capture-cancel-window", rr.Samples > s0, s0 + " -> " + rr.Samples);
            var t2 = rr.Capture(new RayCaptureRequest { Width = 64, Height = 64, Samples = 60000, Folder = CaptureDir(), BaseName = "left" }, null, default);
            rr.Frame(ctx, cam, input, 64, 48);
            rr.Release();
            bool failed = false;
            try { t2.Wait(5000); } catch (AggregateException) { failed = t2.IsFaulted; }
            Check("ray-capture-release-ends", failed && !rr.Capturing, t2.Status.ToString());
            bool twice = false;
            var t3 = rr.Capture(new RayCaptureRequest { Width = 64, Height = 64, Samples = 4, Folder = CaptureDir(), BaseName = "one" }, null, default);
            try { rr.Capture(new RayCaptureRequest { Width = 64, Height = 64, Samples = 4, Folder = CaptureDir(), BaseName = "two" }, null, default); }
            catch (InvalidOperationException) { twice = true; }
            Check("ray-capture-one-at-a-time", twice, "");
            bool bad = false;
            try { rr.Capture(new RayCaptureRequest { Width = 8, Height = 64, Samples = 4, Folder = CaptureDir() }, null, default); }
            catch (ArgumentException) { bad = true; }
            Check("ray-capture-bad-size", bad, "");
        }

        /// <summary>Review Focus 1: a big capture goes in several submissions, each well under the TDR limit.</summary>
        static void T_RayCaptureBudget()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-capture-budget")) return;
            using var rr = CaptureRenderer(out var cam);
            rr.Settings.BudgetMs = 50;
            var res = RunCapture(rr, cam, CaptureInput(10), new RayCaptureRequest { Width = 1024, Height = 1024, Samples = 64, Folder = CaptureDir(), BaseName = "cap1k" }, warm: 3);
            Check("ray-capture-budget-max", res.MaxSubmitMs < 500, res.MaxSubmitMs.ToString("0.0") + " ms max, " + res.Submissions + " submissions");
            Check("ray-capture-budget-near", res.MaxSubmitMs < 2.5 * 50, res.MaxSubmitMs.ToString("0.0") + " ms max at a 50 ms budget (the sky rows are cheap: speed is measured over whole passes)");
            Check("ray-capture-budget-split", res.Submissions >= 2, res.Submissions.ToString());
            Check("ray-capture-budget-samples", res.Samples == 64, res.Samples.ToString());
        }
    }
}
