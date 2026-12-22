using CodeWalker.Rendering.Ray;
using System.Numerics;
using CodeWalker.Mathematics;
using System;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterRaySky()
        {
            Register("RaySkyModel", T_RaySkyModel);
            Register("RaySkyMap", T_RaySkyMap);
        }

        static float Lum(Vector3 c) => 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;

        static Vector3 SunAt(float elevDeg, float azDeg = 30)
        {
            double e = elevDeg * Math.PI / 180, a = azDeg * Math.PI / 180;
            return new Vector3((float)(Math.Cos(e) * Math.Sin(a)), (float)(Math.Cos(e) * Math.Cos(a)), (float)Math.Sin(e));
        }

        static void T_RaySkyModel()
        {
            const float T = 2.5f;
            //zenith and horizon brightness rise with the sun, -5..90 step 5
            bool mono = true;
            string monoMsg = "";
            float prevZ = -1, prevH = -1, peakH = 0;
            var horizonDir = new Vector3(0, -1, 0.02f); horizonDir.Normalize();
            for (int e = -5; e <= 90; e += 5)
            {
                float z = Lum(RaySky.Radiance(Vector3.UnitZ, SunAt(e), T, 0));
                float h = 0; //the horizon all around (2° up), mean over 8 azimuths
                for (int az = 0; az < 360; az += 45)
                {
                    double a = az * Math.PI / 180;
                    var hd = new Vector3((float)Math.Sin(a), (float)Math.Cos(a), 0.035f); hd.Normalize();
                    h += Lum(RaySky.Radiance(hd, SunAt(e), T, 0)) / 8;
                }
                //zenith: strictly rising all the way; horizon: rising from night to day (to 30°), then held within 20% of its peak
                //(Preetham's horizon dims a little as the sun leaves it)
                if (!(z > prevZ) || ((e <= 30) && !(h > prevH)) || ((e > 30) && !(h > peakH * 0.8f))) { mono = false; monoMsg += " e" + e + ":" + z + "/" + h; }
                prevZ = z; prevH = h; peakH = Math.Max(peakH, h);
            }
            Check("ray-sky-monotonic", mono, monoMsg);
            float day = Lum(RaySky.Radiance(Vector3.UnitZ, SunAt(45), T, 0));
            float night = Lum(RaySky.Radiance(Vector3.UnitZ, SunAt(-10), T, 0));
            Check("ray-sky-night-dark", night < day * 0.01f && night > 0, night + " vs " + day);
            Check("ray-sky-day-range", day > 1000 && day < 20000, day + " cd/m2");
            var noon = RaySky.Radiance(Vector3.UnitZ, SunAt(60), T, 0);
            Check("ray-sky-blue", noon.Z > noon.X, noon.ToString());

            float sunZenith = Lum(RaySky.SunIlluminance(Vector3.UnitZ, T, 0));
            Check("ray-sun-zenith", sunZenith >= 90000 && sunZenith <= 120000, sunZenith + " lx");
            Check("ray-sun-below", Lum(RaySky.SunIlluminance(SunAt(-5), T, 0)) == 0);
            float sun10 = Lum(RaySky.SunIlluminance(SunAt(10), T, 0)), sun30 = Lum(RaySky.SunIlluminance(SunAt(30), T, 0));
            Check("ray-sun-rises", sun10 > 0 && sun10 < sun30 && sun30 < sunZenith, sun10 + " " + sun30);
            var low = RaySky.SunIlluminance(SunAt(3), T, 0);
            Check("ray-sun-red-low", low.X > low.Z, low.ToString());
            Check("ray-sun-overcast", Lum(RaySky.SunIlluminance(Vector3.UnitZ, T, 1)) == 0 && Lum(RaySky.SunIlluminance(Vector3.UnitZ, T, 0.5f)) < sunZenith);
            Check("ray-sun-radius", Math.Abs(RaySky.SunAngularRadius - 0.00465f) < 1e-6f);

            //overcast: symmetric around the zenith (±5%)
            float mn = float.MaxValue, mx = 0;
            for (int az = 0; az < 360; az += 45)
            {
                double a = az * Math.PI / 180;
                var d = new Vector3((float)(Math.Sin(a) * 0.8), (float)(Math.Cos(a) * 0.8), 0.6f);
                float l = Lum(RaySky.Radiance(d, SunAt(35, 10), T, 1));
                mn = Math.Min(mn, l); mx = Math.Max(mx, l);
            }
            Check("ray-sky-overcast-symmetric", mx > 0 && (mx - mn) / mx <= 0.05f, mn + " .. " + mx);
            float ocZ = Lum(RaySky.Radiance(Vector3.UnitZ, SunAt(35, 10), T, 1));
            float ocH = Lum(RaySky.Radiance(horizonDir, SunAt(35, 10), T, 1));
            Check("ray-sky-overcast-cie", ocZ > ocH * 2, ocZ + " " + ocH);

            float moon = Lum(RaySky.MoonIlluminance(Vector3.UnitZ, 1));
            Check("ray-moon-full", moon >= 0.1f && moon <= 0.3f, moon + " lx");
            Check("ray-moon-new", Lum(RaySky.MoonIlluminance(Vector3.UnitZ, 0)) < moon * 0.01f);
            Check("ray-moon-half", Lum(RaySky.MoonIlluminance(Vector3.UnitZ, 0.5f)) is var half && half < moon && half > moon * 0.1f);
            Check("ray-moon-below", Lum(RaySky.MoonIlluminance(SunAt(-5), 1)) == 0);

            Check("ray-cloud-table", RaySky.Cloudiness("EXTRASUNNY") == 0 && RaySky.Cloudiness("CLEAR") == 0.1f && RaySky.Cloudiness("CLOUDS") == 0.5f
                && RaySky.Cloudiness("SMOG") == 0.4f && RaySky.Cloudiness("FOGGY") == 0.8f && RaySky.Cloudiness("OVERCAST") == 0.9f
                && RaySky.Cloudiness("RAIN") == 1 && RaySky.Cloudiness("THUNDER") == 1 && RaySky.Cloudiness("CLEARING") == 1
                && RaySky.Cloudiness("SNOW") == 1 && RaySky.Cloudiness("BLIZZARD") == 1 && RaySky.Cloudiness("SNOWLIGHT") == 1 && RaySky.Cloudiness("XMAS") == 1
                && RaySky.Cloudiness("halloween") == 0.3f && RaySky.Cloudiness(null) == 0.3f && RaySky.Cloudiness("extrasunny") == 0);

            //odd input: straight-down sun, zero vectors
            bool finite = true;
            foreach (var s in new[] { -Vector3.UnitZ, Vector3.Zero, Vector3.UnitZ })
            {
                foreach (var d in new[] { -Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitX, Vector3.Zero })
                {
                    var v = RaySky.Radiance(d, s, T, 0.3f);
                    if (!(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)) || v.X < 0 || v.Y < 0 || v.Z < 0) finite = false;
                }
                var su = RaySky.SunIlluminance(s, T, 0);
                if (!float.IsFinite(su.X) || su.X < 0) finite = false;
            }
            Check("ray-sky-finite", finite);
        }

        static void T_RaySkyMap()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-sky-map")) return;
            using var map = new RaySkyMap(r);
            var sun = SunAt(25, 70);
            var moon = SunAt(-30, 250);
            map.Update(sun, moon, 1, 2.5f, 0.2f, uint.MaxValue);
            int w = RaySkyMap.Width, h = RaySkyMap.Height;
            var gpu = ReadTexels(r, map.SkySRV, w, h, 0);
            float worst = 0;
            string msg = "";
            foreach (var (x, y) in new[] { (10, 5), (200, 60), (300, 127), (450, 200) })
            {
                var d = RaySkyMap.Direction(x, y);
                var cpu = RaySky.MapRadiance(d, sun, moon, 1, 2.5f, 0.2f);
                int i = (y * w + x) * 4;
                for (int c = 0; c < 3; c++)
                {
                    float e = Math.Abs(gpu[i + c] - cpu[c]) / Math.Max(Math.Abs(cpu[c]), 1e-6f);
                    if (e > worst) { worst = e; msg = x + "," + y + " c" + c + " gpu " + gpu[i + c] + " cpu " + cpu[c]; }
                }
            }
            Check("ray-sky-map-matches", worst <= 0.01f, msg);
            Check("ray-sky-map-direction", Vector3.Distance(RaySkyMap.Direction(0, 0), new Vector3(0, 0, 1)) < 0.02f && Math.Abs(RaySkyMap.Direction(5, h / 2).Z) < 0.01f);

            //importance table: every row's CDF ends at 1, the marginal one too and rises
            var cdf = map.ReadCdf();
            bool rows = true;
            for (int y = 0; y < h; y++) if (Math.Abs(cdf[y * w + w - 1] - 1) > 1e-4f) { rows = false; break; }
            bool marg = Math.Abs(cdf[w * h + h - 1] - 1) < 1e-4f;
            for (int y = 1; y < h; y++) if (cdf[w * h + y] < cdf[w * h + y - 1]) marg = false;
            Check("ray-sky-cdf", rows && marg && cdf[w * h + h] > 0, "total " + cdf[w * h + h]);
            //the sun side of the sky is more likely than the opposite side, near the horizon
            int sx = (int)((Math.Atan2(sun.Y, sun.X) / (2 * Math.PI) + 1) % 1 * w), ox = (sx + w / 2) % w;
            int ry = h / 2 - 8;
            float Pdf(int x) => cdf[ry * w + x] - (x > 0 ? cdf[ry * w + x - 1] : 0);
            Check("ray-sky-cdf-sun-side", Pdf(sx) > Pdf(ox), Pdf(sx) + " " + Pdf(ox));

            bool same = !map.Update(sun, moon, 1, 2.5f, 0.2f, uint.MaxValue);
            Check("ray-sky-map-cached", same && map.Update(SunAt(26, 70), moon, 1, 2.5f, 0.2f, uint.MaxValue));
        }
    }
}
