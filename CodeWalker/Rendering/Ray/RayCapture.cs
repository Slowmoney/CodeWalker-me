using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>«Снять кадр»: the picture size, passes and where the PNG and EXR go.</summary>
    public class RayCaptureRequest
    {
        public int Width, Height, Samples;
        public string Folder;
        /// <summary>File name without extension; empty = ray_yyyyMMdd_HHmmss.</summary>
        public string BaseName;
    }

    public class RayCaptureResult
    {
        public string PngPath, ExrPath;
        public int Samples;
        public TimeSpan Time;
        /// <summary>The longest single GPU submission (Review Focus 1: far below the 2 s TDR limit) and how many there were.</summary>
        public double MaxSubmitMs;
        public int Submissions;
    }

    /// <summary>
    /// One capture in flight. RayRenderer.Frame drives it on the render thread: the camera and RaySceneInput are copied at the
    /// first frame after the press and used until the end (the window shows that view meanwhile), the scene is waited for
    /// (Complete, all BLAS built), then frozen and traced into its own RayIntegrator in slices of rows or groups of passes that
    /// each fit Settings.BudgetMs; files are written off the render thread.
    /// </summary>
    public class RayCapture
    {
        public const int MinSize = 16, MaxSize = 16384;
        public const int MaxSamples = 65536;

        public readonly RayCaptureRequest Request;
        public readonly IProgress<float> Progress;
        public readonly CancellationToken Cancel;
        public readonly TaskCompletionSource<RayCaptureResult> Done = new TaskCompletionSource<RayCaptureResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly Stopwatch Clock = Stopwatch.StartNew();

        //the snapshot
        public bool Snapped;
        public Vector3 CamPos, CamDir;
        public float Fov;
        public RaySceneInput Input;

        //the render
        public bool Rendering;
        public RayFrameConstants Fc;
        public RayIntegrator Integrator;
        public RayAccum Picture;
        public int Row, Passes;
        public double MsPerRowPass, MaxSubmitMs;
        /// <summary>Time of the current round of row slices: at its end the speed becomes the whole picture's average (sky rows are cheap, ground rows are not).</summary>
        public double RoundMs;
        public int Submissions;

        public RayCapture(RayCaptureRequest r, IProgress<float> p, CancellationToken ct)
        {
            Request = r;
            Progress = p;
            Cancel = ct;
        }

        public int Width => Request.Width;
        public int Height => Request.Height;
        public int Target => Request.Samples;

        /// <summary>Checks a request; the folder is made if missing.</summary>
        public static void Validate(RayCaptureRequest r)
        {
            if (r == null) throw new ArgumentNullException(nameof(r));
            if ((r.Width < MinSize) || (r.Width > MaxSize) || (r.Height < MinSize) || (r.Height > MaxSize))
                throw new ArgumentException("Размер кадра " + r.Width + "×" + r.Height + " вне " + MinSize + "…" + MaxSize);
            if ((r.Samples < 1) || (r.Samples > MaxSamples)) throw new ArgumentException("Проходов " + r.Samples + " вне 1…" + MaxSamples);
            if (string.IsNullOrWhiteSpace(r.Folder)) throw new ArgumentException("Не указана папка");
            System.IO.Directory.CreateDirectory(r.Folder);
            if (string.IsNullOrWhiteSpace(r.BaseName)) r.BaseName = "ray_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            foreach (var c in System.IO.Path.GetInvalidFileNameChars())
            {
                if (r.BaseName.IndexOf(c) >= 0) throw new ArgumentException("Недопустимое имя файла: " + r.BaseName);
            }
        }

        /// <summary>
        /// The next submission: all rows with as many passes as fit the budget (at most `remaining`), or, when one pass of the
        /// picture is over budget, a slice of rows (a multiple of 8, at least 8) with one pass. Unknown speed: 8 rows, 1 pass.
        /// </summary>
        public static void Plan(double msPerRowPass, int height, double budgetMs, int remaining, out int rows, out int passes)
        {
            height = Math.Max(height, 1);
            remaining = Math.Max(remaining, 1);
            budgetMs = Math.Max(budgetMs, 1);
            if (!(msPerRowPass > 0))
            {
                rows = Math.Min(8, height);
                passes = 1;
                return;
            }
            double full = msPerRowPass * height;
            if (full <= budgetMs)
            {
                rows = height;
                passes = (int)Math.Clamp(Math.Floor(budgetMs / full), 1, remaining);
                return;
            }
            rows = (int)Math.Clamp(Math.Floor(budgetMs / msPerRowPass / 8) * 8, 8, height);
            passes = 1;
        }

        public void ReleaseGpu()
        {
            Integrator?.Dispose(); Integrator = null;
            Picture?.Dispose(); Picture = null;
        }

        /// <summary>Writes the PNG (the tonemapped picture, RGBA rows) and the EXR (linear radiance after the glow, RGBA floats).</summary>
        public RayCaptureResult Write(byte[] rgba8, float[] rgbaLinear)
        {
            var r = Request;
            string png = System.IO.Path.Combine(r.Folder, r.BaseName + ".png");
            string exr = System.IO.Path.Combine(r.Folder, r.BaseName + ".exr");
            using (var bmp = new System.Drawing.Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                var bd = bmp.LockBits(new System.Drawing.Rectangle(0, 0, Width, Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
                var line = new byte[Width * 4];
                for (int y = 0; y < Height; y++)
                {
                    int s = y * Width * 4;
                    for (int x = 0; x < Width; x++)
                    {
                        int i = x * 4;
                        line[i + 0] = rgba8[s + i + 2];
                        line[i + 1] = rgba8[s + i + 1];
                        line[i + 2] = rgba8[s + i + 0];
                        line[i + 3] = 255;
                    }
                    System.Runtime.InteropServices.Marshal.Copy(line, 0, bd.Scan0 + y * bd.Stride, line.Length);
                }
                bmp.UnlockBits(bd);
                bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            }
            ExrWriter.Write(exr, Width, Height, rgbaLinear, 4);
            return new RayCaptureResult
            {
                PngPath = png, ExrPath = exr, Samples = Passes, Time = Clock.Elapsed, MaxSubmitMs = MaxSubmitMs, Submissions = Submissions,
            };
        }
    }
}
