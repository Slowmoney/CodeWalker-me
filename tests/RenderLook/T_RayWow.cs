using CodeWalker.Rendering.Ray;
using System.Numerics;
using CodeWalker.Mathematics;
using Matrix = System.Numerics.Matrix4x4;
using System;
using System.Collections.Generic;

namespace RenderLookTests
{
    /// <summary>Task 13: haze (single scattering on the camera ray), bloom before exposure, glossier and wet materials.</summary>
    static partial class Program
    {
        static void RegisterRayWow()
        {
            Register("RayHazeOff", T_RayHazeOff);
            Register("RayHazeEnergy", T_RayHazeEnergy);
            Register("RayBloomEnergy", T_RayBloomEnergy);
            Register("RayGloss", T_RayGloss);
            Register("RayExposureFloor", T_RayExposureFloor);
            Register("RayNoSpecGrazing", T_RayNoSpecGrazing);
        }

        /// <summary>Henyey–Greenstein, g = 0.76, at the cosine between the sun's direction and the view ray.</summary>
        static double HazePhase(double cos)
        {
            const double g = 0.76;
            return (1 - g * g) / (4 * Math.PI * Math.Pow(1 + g * g - 2 * g * cos, 1.5));
        }

        static void T_RayHazeOff()
        {
            //weather: clear air is thin, fog and smog thick
            Check("ray-haze-weather", RaySky.HazeDensity("FOGGY") > RaySky.HazeDensity("SMOG") && RaySky.HazeDensity("SMOG") > RaySky.HazeDensity("CLEAR")
                && RaySky.HazeDensity("CLEAR") > RaySky.HazeDensity("EXTRASUNNY") && RaySky.HazeDensity("EXTRASUNNY") > 0 && RaySky.HazeDensity("CLEAR") < 1e-3f,
                RaySky.HazeDensity("CLEAR").ToString());
            var s = new RaySettings();
            Check("ray-haze-setting", s.Haze < 0 && s.TrySet("haze", "0.002", out _) && s.Haze == 0.002f && s.TrySet("haze", "auto", out _) && s.Haze < 0
                && !s.TrySet("haze", "1", out _), s.Haze.ToString());
            Check("ray-bloom-setting", Math.Abs(s.Bloom - 0.04f) < 1e-6f && s.TrySet("bloom", "0", out _) && s.Bloom == 0 && !s.TrySet("bloom", "2", out _), s.Bloom.ToString());

            var r = MakeRay();
            if (RaySkip(r, "ray-haze-off")) return;
            using var scene = new RayGpuScene(r);
            using var sky = new RaySkyMap(r);
            using var integ = new RayIntegrator(r, 32, 32);
            sky.FillUniform(Vector3.Zero);
            var tex = scene.Textures;
            scene.Set(new List<RayGpuScene.Item> { new RayGpuScene.Item { Geometry = MakePlate(100), Material = PlainMaterial(tex, tex.White, 1, 0, 0), World = Identity3x4() } });
            scene.Update();
            var fc = LookAt(new Vector3(0, 0, 10), Vector3.Zero, 0.2f, 32, 32);
            scene.Bind(ref fc);
            sky.Bind(ref fc);
            fc.SunDir = MathCompat.Normalize(new Vector3(0, 1, 1));
            fc.SunIlluminance = new Vector3(1000, 1000, 1000);
            fc.HazeDensity = 0;
            fc.HazeFar = 1500;
            float v = MeanCentre(r, integ, fc, 64, 16);
            float expect = 1000 * (float)Math.Cos(Math.PI / 4) / (float)Math.PI;
            Check("ray-haze-off", Math.Abs(v - expect) <= 0.005f * expect, v + " vs " + expect);
        }

        static void T_RayHazeEnergy()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-haze-energy")) return;
            using var scene = new RayGpuScene(r);
            using var sky = new RaySkyMap(r);
            using var integ = new RayIntegrator(r, 32, 32);
            sky.FillUniform(Vector3.Zero);
            var tex = scene.Textures;
            //the only surface is far below the horizon: the camera rays meet nothing but air
            var far = RayAccel.EntityWorld(Matrix.Identity, Vector3.One, Quaternion.Identity, new Vector3(0, 0, -10000));
            scene.Set(new List<RayGpuScene.Item> { new RayGpuScene.Item { Geometry = MakePlate(10), Material = PlainMaterial(tex, tex.White, 1, 0, 0), World = far } });
            scene.Update();
            const float sigma = 0.01f, len = 100;
            foreach (var (name, sun) in new[] { ("ray-haze-side", new Vector3(1, 0, 0)), ("ray-haze-forward", MathCompat.Normalize(new Vector3(0.866f, 0.5f, 0))) })
            {
                var fc = LookAt(Vector3.Zero, new Vector3(0, 100, 0), 0.01f, 32, 32);
                scene.Bind(ref fc);
                sky.Bind(ref fc);
                fc.SunDir = sun;
                fc.SunIlluminance = new Vector3(1000, 1000, 1000);
                fc.HazeDensity = sigma;
                fc.HazeFar = len;
                float v = MeanCentre(r, integ, fc, 256, 8);
                double cos = MathCompat.Dot(sun, Vector3.UnitY);
                float expect = (float)(1000 * HazePhase(cos) * (1 - Math.Exp(-sigma * len)));
                Check(name, Math.Abs(v - expect) <= 0.03f * expect, v + " vs " + expect);
            }

            //a lit plate seen through 10 m of haze: its radiance dimmed by e^-σd, plus the air's own glow
            scene.Set(new List<RayGpuScene.Item> { new RayGpuScene.Item { Geometry = MakePlate(100), Material = PlainMaterial(tex, tex.White, 1, 0, 0), World = Identity3x4() } });
            scene.Update();
            var fp = LookAt(new Vector3(0, 0, 10), Vector3.Zero, 0.01f, 32, 32);
            scene.Bind(ref fp);
            sky.Bind(ref fp);
            fp.SunDir = MathCompat.Normalize(new Vector3(0, 1, 1));
            fp.SunIlluminance = new Vector3(1000, 1000, 1000);
            fp.HazeDensity = sigma;
            fp.HazeFar = 1500;
            float pv = MeanCentre(r, integ, fp, 256, 8);
            double tr = Math.Exp(-sigma * 10);
            float pe = (float)(1000 * Math.Cos(Math.PI / 4) / Math.PI * tr + 1000 * HazePhase(-Math.Cos(Math.PI / 4)) * (1 - tr));
            Check("ray-haze-plate", Math.Abs(pv - pe) <= 0.01f * pe, pv + " vs " + pe);
        }

        /// <summary>A small glowing sphere on black: the glow spreads light around it but keeps the frame's total radiance.</summary>
        static void T_RayBloomEnergy()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-bloom-energy")) return;
            using var scene = new RayGpuScene(r);
            using var sky = new RaySkyMap(r);
            using var integ = new RayIntegrator(r, 128, 128);
            sky.FillUniform(Vector3.Zero);
            var tex = scene.Textures;
            var m = PlainMaterial(tex, tex.White, 1, 0, 0);
            m.Emissive = 100;
            scene.Set(new List<RayGpuScene.Item> { new RayGpuScene.Item { Geometry = MakeSphere(1, 32, 16), Material = m, World = Identity3x4() } });
            scene.Update();
            var fc = LookAt(new Vector3(0, -20, 0), Vector3.Zero, 0.3f, 128, 128);
            scene.Bind(ref fc);
            sky.Bind(ref fc);
            fc.ManualEV = 10;
            MeanCentre(r, integ, fc, 16, 4);
            var acc = integ.ReadAccum();

            double Sum(float[] img, bool divide)
            {
                double s = 0;
                for (int i = 0; i < img.Length; i += 4)
                {
                    float a = divide ? img[i + 3] : 1;
                    if (a > 0) s += (0.2126 * img[i] + 0.7152 * img[i + 1] + 0.0722 * img[i + 2]) / a;
                }
                return s;
            }
            double before = Sum(acc, true);

            fc.Bloom = 0;
            var none = integ.ReadComposite(fc);
            double maxDiff = 0;
            for (int i = 0; i < none.Length; i += 4)
            {
                float a = acc[i + 3];
                if (a > 0) maxDiff = Math.Max(maxDiff, Math.Abs(none[i] - acc[i] / a));
            }
            Check("ray-bloom-off", maxDiff < 1e-4, maxDiff.ToString());

            fc.Bloom = 0.5f;
            var glow = integ.ReadComposite(fc);
            double after = Sum(glow, false);
            Check("ray-bloom-energy", Math.Abs(after - before) <= 0.01 * before, after + " vs " + before);
            //a pixel outside the sphere (radius ~11 px) gets light only from the glow
            int px = (64 * 128 + 64 + 20) * 4;
            Check("ray-bloom-spreads", glow[px] > 0.01f && none[px] == 0, glow[px] + " " + none[px]);
        }

        /// <summary>In sunlight the meter never opens up past the sun's own exposure ("sunny 16"): a 30% grey facing the sun stays
        /// at 0.6 before the film curve, so a backlit frame full of shadow does not burn the sunlit ground to white.</summary>
        static void T_RayExposureFloor()
        {
            float ev = RayIntegrator.SunMinEV(100000);
            float expect = (float)Math.Log2(100000 * 0.3 / Math.PI / (1.2 * 0.6));
            Check("ray-ev-floor-sun", Math.Abs(ev - expect) < 1e-3f, ev + " vs " + expect);
            Check("ray-ev-floor-night", RayIntegrator.SunMinEV(0) < -100 && RayIntegrator.SunMinEV(0.5f) < -100, RayIntegrator.SunMinEV(0.5f).ToString());

            var r = MakeRay();
            if (RaySkip(r, "ray-ev-floor-gpu")) return;
            using var scene = new RayGpuScene(r);
            using var sky = new RaySkyMap(r);
            using var integ = new RayIntegrator(r, 32, 32);
            sky.FillUniform(new Vector3(1, 1, 1));
            var tex = scene.Textures;
            scene.Set(new List<RayGpuScene.Item> { new RayGpuScene.Item { Geometry = MakePlate(100), Material = PlainMaterial(tex, tex.White, 1, 0, 0), World = Identity3x4() } });
            scene.Update();
            var fc = LookAt(new Vector3(0, 0, 10), new Vector3(0, 0, 20), 0.2f, 32, 32);
            scene.Bind(ref fc);
            sky.Bind(ref fc);
            MeanCentre(r, integ, fc, 4, 4);
            float free = integ.MeasureEV(fc);
            fc.MinEV = 8;
            float floored = integ.MeasureEV(fc);
            Check("ray-ev-floor-gpu", Math.Abs(free - 3) < 0.02f && Math.Abs(floored - 8) < 1e-4f, free + " " + floored);
        }

        /// <summary>
        /// GTA's spec intensity scales the whole highlight: a black, rough plate with Specular 0, the sun grazing it from behind and
        /// the eye grazing it from the front, stays black (Schlick's grazing Fresnel alone turned backlit hills snow-white).
        /// </summary>
        static void T_RayNoSpecGrazing()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-nospec-grazing")) return;
            using var scene = new RayGpuScene(r);
            using var sky = new RaySkyMap(r);
            using var integ = new RayIntegrator(r, 32, 32);
            sky.FillUniform(Vector3.Zero);
            var tex = scene.Textures;
            uint black = tex.Get(MakeTexture(CodeWalker.GameFiles.TextureFormat.D3DFMT_A8R8G8B8, 4, 4, 1, new byte[] {
                0,0,0,255, 0,0,0,255, 0,0,0,255, 0,0,0,255, 0,0,0,255, 0,0,0,255, 0,0,0,255, 0,0,0,255,
                0,0,0,255, 0,0,0,255, 0,0,0,255, 0,0,0,255, 0,0,0,255, 0,0,0,255, 0,0,0,255, 0,0,0,255 }));
            tex.Flush();
            float Run(float specular)
            {
                scene.Set(new List<RayGpuScene.Item> { new RayGpuScene.Item { Geometry = MakePlate(100), Material = PlainMaterial(tex, black, 0.7f, 0, specular), World = Identity3x4() } });
                scene.Update();
                var fc = LookAt(new Vector3(0, -20, 1.5f), new Vector3(0, 0, 0), 0.05f, 32, 32);
                scene.Bind(ref fc);
                sky.Bind(ref fc);
                fc.SunDir = MathCompat.Normalize(new Vector3(0, 1, 0.15f));
                fc.SunIlluminance = new Vector3(1000, 1000, 1000);
                return MeanCentre(r, integ, fc, 256, 8);
            }
            float none = Run(0), full = Run(1);
            Check("ray-nospec-grazing", none < 0.01f && full > 1, none + " " + full);
        }

        /// <summary>Blinn–Phong exponent → GGX (α = √(2/(n+2)), roughness = √α); wet upward surfaces in rain.</summary>
        static void T_RayGloss()
        {
            Check("ray-gloss-100", Math.Abs(RayMaterials.RoughnessFromFalloff(100) - 0.3743f) < 1e-3f, RayMaterials.RoughnessFromFalloff(100).ToString());
            Check("ray-gloss-8", Math.Abs(RayMaterials.RoughnessFromFalloff(8) - 0.6687f) < 1e-3f, RayMaterials.RoughnessFromFalloff(8).ToString());
            Check("ray-gloss-min", RayMaterials.RoughnessFromFalloff(1e7f) == 0.05f && RayMaterials.RoughnessFromFalloff(0) == 1);
            Check("ray-wet-weather", RaySky.Wet("RAIN") && RaySky.Wet("thunder") && !RaySky.Wet("CLEAR") && !RaySky.Wet("CLEARING") && !RaySky.Wet(null));
            float rough = 0.6f, spec = 0.4f;
            RayMaterials.WetSurface(ref rough, ref spec, 1);
            Check("ray-wet-up", Math.Abs(rough - 0.21f) < 1e-5f && Math.Abs(spec - 0.6f) < 1e-5f, rough + " " + spec);
            float wr = 0.6f, ws = 0.8f;
            RayMaterials.WetSurface(ref wr, ref ws, 0.1f);
            Check("ray-wet-wall", wr == 0.6f && ws == 0.8f);
            float sr = 0.6f, ss = 0.8f;
            RayMaterials.WetSurface(ref sr, ref ss, 1);
            Check("ray-wet-spec-cap", ss == 1, ss.ToString());

            var r = MakeRay();
            if (RaySkip(r, "ray-gloss-gpu")) return;
            using var tex = new RayTextures(r);
            tex.Flush();
            var m = new RayMaterial
            {
                Diffuse = tex.Grey, Diffuse2 = tex.Grey, Normal = tex.FlatNormal, Spec = tex.White, Detail = tex.Grey,
                TerrainLayer0 = tex.Grey, TerrainLayer1 = tex.Grey, TerrainLayer2 = tex.Grey, TerrainLayer3 = tex.Grey, TintPalette = tex.White,
                Lookup = tex.White, TerrainBump0 = tex.FlatNormal, TerrainBump1 = tex.FlatNormal, TerrainBump2 = tex.FlatNormal, TerrainBump3 = tex.FlatNormal,
                Bumpiness = 1, SpecIntensity = 1, Roughness = 1, AlphaMode = (uint)RayAlphaMode.Opaque, Flags = RayMaterials.FlagHasSpec,
                SpecFalloff = 100, SpecMaskX = 1,
            };
            var f = EvalMaterialOnGpu(r, m);
            Check("ray-gloss-gpu", Math.Abs(f[7] - 0.3743f) < 1e-3f, f[7].ToString());
        }
    }
}
