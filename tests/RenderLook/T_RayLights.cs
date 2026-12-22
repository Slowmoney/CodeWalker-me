using CodeWalker.Rendering.Ray;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterRayLights()
        {
            Register("RayLightAttenuation", T_RayLightAttenuation);
            Register("RayLightFromScene", T_RayLightFromScene);
            Register("RayLightSpotCone", T_RayLightSpotCone);
            Register("RayLightsRis", T_RayLightsRis);
        }

        static void T_RayLightAttenuation()
        {
            float a0 = RayLights.Attenuation(0, 10);
            Check("ray-att-zero-finite", float.IsFinite(a0) && a0 > 0, a0.ToString());
            Check("ray-att-at-falloff", RayLights.Attenuation(10, 10) == 0, RayLights.Attenuation(10, 10).ToString());
            Check("ray-att-beyond", RayLights.Attenuation(12, 10) == 0);
            bool mono = true;
            float prev = float.MaxValue;
            for (int i = 0; i <= 100; i++)
            {
                float a = RayLights.Attenuation(i * 0.1f, 10);
                if (a > prev) mono = false;
                prev = a;
            }
            Check("ray-att-monotonic", mono);
            //inverse square well inside the range: d 1 → 2 is ×1/4 (the window is ~1 there)
            float r = RayLights.Attenuation(1, 30) / RayLights.Attenuation(2, 30); //lamp radius 0.6 m: both outside the near clamp
            Check("ray-att-inverse-square", Math.Abs(r - 4) < 0.01f, r.ToString());
        }

        static void T_RayLightFromScene()
        {
            var l = RayLights.FromScene(new RaySceneLight { Type = 2, Position = new Vector3(1, 2, 3), Direction = -Vector3.UnitZ, TangentX = Vector3.UnitX, Colour = new Vector3(1, 0.5f, 0.25f), Intensity = 4, Falloff = 10, InnerAngle = 0.2f, OuterAngle = 0.5f }, 2);
            Check("ray-light-intensity", Vector3.Distance(l.Intensity, new Vector3(8, 4, 2) * RayLights.CandelaPerUnit) < 1e-3f, l.Intensity.ToString());
            Check("ray-light-radius", Math.Abs(l.Radius - 0.2f) < 1e-6f, l.Radius.ToString());
            Check("ray-light-cones", Math.Abs(l.CosInner - (float)Math.Cos(0.2)) < 1e-6f && Math.Abs(l.CosOuter - (float)Math.Cos(0.5)) < 1e-6f);
            var tiny = RayLights.FromScene(new RaySceneLight { Type = 1, Colour = Vector3.One, Intensity = 1, Falloff = 1 }, 1);
            Check("ray-light-radius-min", Math.Abs(tiny.Radius - 0.05f) < 1e-6f, tiny.Radius.ToString());
        }

        static RayFrameConstants LightPlateFrame(RayGpuScene scene, RaySkyMap sky, RayLights lights)
        {
            var fc = LookAt(new Vector3(0, 0, 10), Vector3.Zero, 0.2f, 32, 32);
            scene.Bind(ref fc);
            sky.Bind(ref fc);
            lights.Bind(ref fc);
            fc.MaxBounces = 1;
            return fc;
        }

        static RayGpuScene LightPlateScene(RayDevice r)
        {
            var scene = new RayGpuScene(r);
            var tex = scene.Textures;
            scene.Set(new List<RayGpuScene.Item> { new RayGpuScene.Item { Geometry = MakePlate(100), Material = PlainMaterial(tex, tex.White, 1, 0, 0), World = Identity3x4() } });
            scene.Update();
            return scene;
        }

        static void T_RayLightSpotCone()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-spot-cone")) return;
            using var scene = LightPlateScene(r);
            using var sky = new RaySkyMap(r);
            using var lights = new RayLights(r);
            using var integ = new RayIntegrator(r, 32, 32);
            sky.FillUniform(Vector3.Zero);
            var down = new RaySceneLight { Type = 2, Position = new Vector3(0, 0, 3), Direction = -Vector3.UnitZ, TangentX = Vector3.UnitX, Colour = Vector3.One, Intensity = 10, Falloff = 5, InnerAngle = 0.6f, OuterAngle = 0.8f };
            lights.Build(new List<RaySceneLight> { down }, 1);
            float lit = MeanCentre(r, integ, LightPlateFrame(scene, sky, lights), 64, 16);
            var away = down;
            away = new RaySceneLight { Type = 2, Position = down.Position, Direction = Vector3.UnitZ, TangentX = Vector3.UnitX, Colour = Vector3.One, Intensity = 10, Falloff = 5, InnerAngle = 0.6f, OuterAngle = 0.8f };
            lights.Build(new List<RaySceneLight> { away }, 1);
            float dark = MeanCentre(r, integ, LightPlateFrame(scene, sky, lights), 64, 16);
            float expect = BruteMean(new List<RaySceneLight> { down }, LightPlateFrame(scene, sky, lights));
            Check("ray-spot-lit", Math.Abs(lit - expect) < 0.03f * expect, lit + " vs " + expect);
            Check("ray-spot-outside-dark", dark == 0, dark.ToString());
        }

        /// <summary>Every lamp, unshadowed, at the pixel centres of MeanCentre's box (radiance of white Lambert = E/π, Rec.709 luminance as MeanCentre).</summary>
        static float BruteMean(List<RaySceneLight> list, RayFrameConstants fc)
        {
            double sum = 0;
            int w = (int)fc.Width, h = (int)fc.Height, box = 16, n = 0;
            for (int y = h / 2 - box / 2; y < h / 2 + box / 2; y++)
            {
                for (int x = w / 2 - box / 2; x < w / 2 + box / 2; x++)
                {
                    float sx = ((x + 0.5f) / w * 2 - 1) * fc.TanHalfFov * fc.Aspect;
                    float sy = (1 - (y + 0.5f) / h * 2) * fc.TanHalfFov;
                    var d = MathCompat.Normalize(fc.CamForward + fc.CamRight * sx + fc.CamUp * sy);
                    var p = fc.CamPos + d * (fc.CamPos.Z / -d.Z);
                    Vector3 e = Vector3.Zero;
                    foreach (var sl in list) e += RayLights.Irradiance(RayLights.FromScene(sl, 1), p, Vector3.UnitZ);
                    sum += (0.2126 * e.X + 0.7152 * e.Y + 0.0722 * e.Z) / Math.PI;
                    n++;
                }
            }
            return (float)(sum / n);
        }

        static void T_RayLightsRis()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-lights-ris")) return;
            using var scene = LightPlateScene(r);
            using var sky = new RaySkyMap(r);
            using var lights = new RayLights(r);
            using var integ = new RayIntegrator(r, 32, 32);
            sky.FillUniform(Vector3.Zero);
            var rnd = new Random(7);
            var list = new List<RaySceneLight>();
            for (int i = 0; i < 200; i++)
            {
                bool spot = (i % 3) == 0;
                list.Add(new RaySceneLight
                {
                    Type = spot ? 2 : 1,
                    Position = new Vector3((float)rnd.NextDouble() * 60 - 30, (float)rnd.NextDouble() * 60 - 30, 3 + (float)rnd.NextDouble() * 7),
                    Direction = MathCompat.Normalize(new Vector3((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f, -1)),
                    TangentX = Vector3.UnitX,
                    Colour = new Vector3(0.5f + (float)rnd.NextDouble() * 0.5f, 0.5f + (float)rnd.NextDouble() * 0.5f, 0.5f + (float)rnd.NextDouble() * 0.5f),
                    Intensity = 1 + (float)rnd.NextDouble() * 20,
                    Falloff = 5 + (float)rnd.NextDouble() * 10, //lamp radius ≤ 0.3 m: the ball-sampled point stays close to the centre the CPU sum uses
                    InnerAngle = 0.3f, OuterAngle = 0.9f,
                });
            }
            lights.Build(list, 1);
            var fc = LightPlateFrame(scene, sky, lights);
            float v = MeanCentre(r, integ, fc, 4096, 16);

            float expect = BruteMean(list, fc);
            Check("ray-lights-ris", Math.Abs(v - expect) <= 0.03f * expect, v + " vs " + expect + " (lights in buffer " + lights.Count + ", cells " + lights.CellCount + ")");
        }
    }
}
