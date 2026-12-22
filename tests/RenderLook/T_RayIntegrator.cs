using CodeWalker.GameFiles;
using CodeWalker.Rendering.Ray;
using System.Numerics;
using CodeWalker.Mathematics;
using Matrix = System.Numerics.Matrix4x4;
using System;
using System.Collections.Generic;
using Vortice.Direct3D12;
using Matrix3x4 = Vortice.Mathematics.Matrix3x4;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterRayIntegrator()
        {
            Register("RayExposure", T_RayExposure);
            Register("RayFurnace", T_RayFurnace);
            Register("RaySunPlate", T_RaySunPlate);
        }

        static void T_RayExposure()
        {
            Check("ray-ev-1", Math.Abs(RayIntegrator.AutoExposureEV(1) - 3) < 1e-5f, RayIntegrator.AutoExposureEV(1).ToString());
            Check("ray-ev-2", Math.Abs(RayIntegrator.AutoExposureEV(2) - 4) < 1e-5f, RayIntegrator.AutoExposureEV(2).ToString());
            Check("ray-ev-dark", float.IsFinite(RayIntegrator.AutoExposureEV(0)));
            //night: the meter keeps a dark scene dark (+½ EV per stop under 1 cd/m², at most +2.5), so lamp pools don't flood white
            Check("ray-ev-dusk", Math.Abs(RayIntegrator.AutoExposureEV(0.25f) - 2) < 1e-4f, RayIntegrator.AutoExposureEV(0.25f).ToString());
            float night = (float)Math.Log2(0.01 * 100 / 12.5) + 2.5f;
            Check("ray-ev-night", Math.Abs(RayIntegrator.AutoExposureEV(0.01f) - night) < 1e-4f, RayIntegrator.AutoExposureEV(0.01f) + " vs " + night);
            //film curve: black stays black, mid grey is mid, highlights roll off below white
            Check("ray-tonemap-curve", RayIntegrator.Tonemap(0) < 0.01f && RayIntegrator.Tonemap(0.18f) is var g && g > 0.3f && g < 0.7f
                && RayIntegrator.Tonemap(100) > 0.95f && RayIntegrator.Tonemap(100) <= 1.0f, RayIntegrator.Tonemap(0.18f).ToString());
        }

        /// <summary>A UV sphere (smooth normals, tangents, UVs) in the GTAV1 vertex layout.</summary>
        static DrawableGeometry MakeSphere(float radius, int seg, int rings)
        {
            int n = (seg + 1) * (rings + 1);
            var vd = MakeVertexData(VertexType.PNCCTTTX, (ulong)VertexDeclarationTypes.GTAV1, n);
            int v = 0;
            for (int r = 0; r <= rings; r++)
            {
                double th = Math.PI * r / rings;
                for (int s = 0; s <= seg; s++)
                {
                    double ph = 2 * Math.PI * s / seg;
                    var nrm = new Vector3((float)(Math.Sin(th) * Math.Cos(ph)), (float)(Math.Sin(th) * Math.Sin(ph)), (float)Math.Cos(th));
                    vd.SetVector3(v, (int)VertexSemantics.Position, nrm * radius);
                    vd.SetVector3(v, (int)VertexSemantics.Normal, nrm);
                    vd.SetColour(v, (int)VertexSemantics.Colour0, new Color(255, 255, 255, 255));
                    vd.SetColour(v, (int)VertexSemantics.Colour1, new Color(255, 255, 255, 255));
                    vd.SetVector2(v, (int)VertexSemantics.TexCoord0, new Vector2((float)s / seg, (float)r / rings));
                    vd.SetVector4(v, (int)VertexSemantics.Tangent, new Vector4((float)-Math.Sin(ph), (float)Math.Cos(ph), 0, 1));
                    v++;
                }
            }
            var idx = new List<ushort>();
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < seg; s++)
                {
                    int a = r * (seg + 1) + s, b = a + seg + 1;
                    //outward winding doesn't matter (two-sided), keep it consistent
                    idx.Add((ushort)a); idx.Add((ushort)b); idx.Add((ushort)(a + 1));
                    idx.Add((ushort)(a + 1)); idx.Add((ushort)b); idx.Add((ushort)(b + 1));
                }
            }
            return MakeGeometry(vd, idx.ToArray());
        }

        static DrawableGeometry MakePlate(float half)
        {
            var vd = MakeVertexData(VertexType.PNCCTTTX, (ulong)VertexDeclarationTypes.GTAV1, 4);
            var p = new[] { new Vector3(-half, -half, 0), new Vector3(half, -half, 0), new Vector3(half, half, 0), new Vector3(-half, half, 0) };
            for (int i = 0; i < 4; i++)
            {
                vd.SetVector3(i, (int)VertexSemantics.Position, p[i]);
                vd.SetVector3(i, (int)VertexSemantics.Normal, Vector3.UnitZ);
                vd.SetColour(i, (int)VertexSemantics.Colour0, new Color(255, 255, 255, 255));
                vd.SetColour(i, (int)VertexSemantics.Colour1, new Color(255, 255, 255, 255));
                vd.SetVector2(i, (int)VertexSemantics.TexCoord0, new Vector2(p[i].X, p[i].Y));
                vd.SetVector4(i, (int)VertexSemantics.Tangent, new Vector4(1, 0, 0, 1));
            }
            return MakeGeometry(vd, new ushort[] { 0, 1, 2, 0, 2, 3 });
        }

        static RayMaterial PlainMaterial(RayTextures tex, uint diffuse, float roughness, float metallic, float specular)
        {
            return new RayMaterial
            {
                Diffuse = diffuse, Diffuse2 = tex.Grey, Normal = tex.FlatNormal, Spec = tex.White, Detail = tex.Grey,
                TerrainLayer0 = tex.Grey, TerrainLayer1 = tex.Grey, TerrainLayer2 = tex.Grey, TerrainLayer3 = tex.Grey, TintPalette = tex.White,
                Bumpiness = 1, SpecIntensity = specular, Roughness = roughness, Metallic = metallic, Emissive = 0, AlphaCutoff = 0,
                AlphaMode = (uint)RayAlphaMode.Opaque, SpecMaskX = 1,
            };
        }

        static Matrix3x4 Identity3x4()
        {
            return RayAccel.EntityWorld(Matrix.Identity, Vector3.One, Quaternion.Identity, Vector3.Zero);
        }

        /// <summary>Renders passes of the scene into the integrator and returns the mean radiance over the centre box of the image.</summary>
        static float MeanCentre(RayDevice r, RayIntegrator integ, RayFrameConstants fc, int passes, int box)
        {
            integ.Reset();
            int done = 0;
            while (done < passes)
            {
                int n = Math.Min(64, passes - done);
                r.ExecuteAndWait(cl => integ.Dispatch(cl, fc, n));
                fc.FrameIndex += (uint)n;
                done += n;
            }
            var acc = integ.ReadAccum();
            int w = (int)fc.Width, h = (int)fc.Height;
            double sum = 0; int cnt = 0;
            for (int y = h / 2 - box / 2; y < h / 2 + box / 2; y++)
            {
                for (int x = w / 2 - box / 2; x < w / 2 + box / 2; x++)
                {
                    int i = (y * w + x) * 4;
                    float a = acc[i + 3];
                    if (a <= 0) continue;
                    sum += (0.2126 * acc[i] + 0.7152 * acc[i + 1] + 0.0722 * acc[i + 2]) / a;
                    cnt++;
                }
            }
            return cnt > 0 ? (float)(sum / cnt) : -1;
        }

        static RayFrameConstants LookAt(Vector3 pos, Vector3 target, float tanHalf, int w, int h)
        {
            var f = MathCompat.Normalize(target - pos);
            var upHint = Math.Abs(f.Z) > 0.99f ? Vector3.UnitY : Vector3.UnitZ;
            var right = MathCompat.Normalize(Vector3.Cross(f, upHint));
            var up = Vector3.Cross(right, f);
            return new RayFrameConstants
            {
                CamPos = pos, CamRight = right, CamUp = up, CamForward = f,
                TanHalfFov = tanHalf, Aspect = (float)w / h, Width = (uint)w, Height = (uint)h,
                MaxBounces = 6, SkyScale = 1, SunRadius = RaySky.SunAngularRadius, ManualEV = -1000, MinEV = -1000,
            };
        }

        static void T_RayFurnace()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-furnace")) return;
            using var scene = new RayGpuScene(r);
            using var sky = new RaySkyMap(r);
            using var integ = new RayIntegrator(r, 64, 64);
            sky.FillUniform(new Vector3(1, 1, 1));
            var sphere = MakeSphere(1, 64, 32);
            var tex = scene.Textures;

            float Run(RayMaterial m, string name)
            {
                scene.Set(new List<RayGpuScene.Item> { new RayGpuScene.Item { Geometry = sphere, Material = m, World = Identity3x4() } });
                scene.Update();
                var fc = LookAt(new Vector3(0, -4, 0), Vector3.Zero, 0.3f, 64, 64);
                scene.Bind(ref fc);
                sky.Bind(ref fc);
                float v = MeanCentre(r, integ, fc, 1024, 12);
                Console.WriteLine("  " + name + " " + v);
                return v;
            }

            float white = Run(PlainMaterial(tex, tex.White, 1, 0, 0), "lambert white");
            Check("ray-furnace-lambert", Math.Abs(white - 1) <= 0.01f, white.ToString());
            float lin = (float)Math.Pow((128 / 255.0 + 0.055) / 1.055, 2.4);
            float grey = Run(PlainMaterial(tex, tex.Grey, 1, 0, 0), "lambert grey");
            Check("ray-furnace-grey", Math.Abs(grey - lin) <= 0.01f * lin, grey + " vs " + lin);
            float ggx = Run(PlainMaterial(tex, tex.White, 0.5f, 1, 1), "ggx metal");
            Check("ray-furnace-ggx", ggx <= 1.01f && ggx >= 0.9f, ggx.ToString());
            float mix = Run(PlainMaterial(tex, tex.White, 0.3f, 0, 1), "dielectric");
            Check("ray-furnace-dielectric", mix <= 1.01f && mix >= 0.9f, mix.ToString());
            Check("ray-furnace-instances", scene.InstanceCount == 1, scene.InstanceCount.ToString());
        }

        static void T_RaySunPlate()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-sun-plate")) return;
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
            float v = MeanCentre(r, integ, fc, 64, 16);
            float expect = 1000 * (float)Math.Cos(Math.PI / 4) / (float)Math.PI;
            Check("ray-sun-plate", Math.Abs(v - expect) <= 0.02f * expect, v + " vs " + expect);

            //the exposure pass: an image of uniform radiance 1 → EV 3
            fc.SunIlluminance = Vector3.Zero;
            sky.FillUniform(new Vector3(1, 1, 1));
            var fcSky = LookAt(new Vector3(0, 0, 10), new Vector3(0, 0, 20), 0.2f, 32, 32);
            scene.Bind(ref fcSky);
            sky.Bind(ref fcSky);
            MeanCentre(r, integ, fcSky, 4, 4);
            float ev = integ.MeasureEV(fcSky);
            Check("ray-exposure-gpu", Math.Abs(ev - 3) < 0.02f, ev.ToString());
        }
    }
}
