using CodeWalker.GameFiles;
using CodeWalker.Rendering.Ray;
using System.Numerics;
using CodeWalker.Mathematics;
using Matrix = System.Numerics.Matrix4x4;
using System;
using System.Collections.Generic;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterRayAlpha()
        {
            Register("RayFresnelDielectric", T_RayFresnelDielectric);
            Register("RayCutoutChecker", T_RayCutoutChecker);
            Register("RayStochasticAlpha", T_RayStochasticAlpha);
            Register("RayThinGlass", T_RayThinGlass);
            Register("RayWaterMesh", T_RayWaterMesh);
            Register("RayDecalWithoutColour", T_RayDecalWithoutColour);
        }

        static void T_RayFresnelDielectric()
        {
            float w = RayMaterials.FresnelDielectric(1, 1.33f);
            Check("ray-fresnel-water", Math.Abs(w - 0.02f) < 0.0005f, w.ToString());
            float g = RayMaterials.FresnelDielectric(1, 1.5f);
            Check("ray-fresnel-glass", Math.Abs(g - 0.04f) < 1e-4f, g.ToString());
            Check("ray-fresnel-grazing", RayMaterials.FresnelDielectric(0, 1.5f) > 0.999f);
            //from inside water past the critical angle (sin > 1/1.33): total internal reflection
            Check("ray-fresnel-tir", RayMaterials.FresnelDielectric(0.5f, 1 / 1.33f) == 1);
        }

        /// <summary>A w×h BGRA8 texture of one colour, alpha from a function of the texel.</summary>
        static Texture AlphaTexture(int w, int h, byte r, byte g, byte b, Func<int, int, byte> alpha)
        {
            var data = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    data[i] = b; data[i + 1] = g; data[i + 2] = r; data[i + 3] = alpha(x, y);
                }
            return MakeTexture(TextureFormat.D3DFMT_A8R8G8B8, w, h, 1, data);
        }

        /// <summary>Per-pixel radiance (Rec.709 luminance) of the accumulated image.</summary>
        static float[] PixelLuminance(RayDevice r, RayIntegrator integ, RayFrameConstants fc, int passes)
        {
            MeanCentre(r, integ, fc, passes, 2);
            var acc = integ.ReadAccum();
            var px = new float[fc.Width * fc.Height];
            for (int i = 0; i < px.Length; i++)
            {
                float a = acc[i * 4 + 3];
                px[i] = (a > 0) ? (0.2126f * acc[i * 4] + 0.7152f * acc[i * 4 + 1] + 0.0722f * acc[i * 4 + 2]) / a : -1;
            }
            return px;
        }

        static void T_RayCutoutChecker()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-cutout-checker")) return;
            using var scene = new RayGpuScene(r);
            using var sky = new RaySkyMap(r);
            using var integ = new RayIntegrator(r, 32, 32);
            sky.FillUniform(Vector3.One);
            var tex = scene.Textures;
            //8×8 texels, alpha 0/255 in a checker; the plate's UVs are its XY, so one texel is 0.125 m = 2 pixels here
            uint chk = tex.Get(AlphaTexture(8, 8, 0, 0, 0, (x, y) => (byte)(((x + y) & 1) == 0 ? 255 : 0)));
            var m = PlainMaterial(tex, chk, 1, 0, 0);
            m.AlphaMode = (uint)RayAlphaMode.Cutout;
            m.AlphaCutoff = 0.5f;
            scene.Set(new List<RayGpuScene.Item> { new RayGpuScene.Item { Geometry = MakePlate(4), Material = m, World = Identity3x4() } });
            scene.Update();
            var fc = LookAt(new Vector3(0, 0, 10), Vector3.Zero, 0.1f, 32, 32);
            scene.Bind(ref fc);
            sky.Bind(ref fc);
            var px = PixelLuminance(r, integ, fc, 16);
            int match = 0, n = 0;
            for (int y = 0; y < 32; y++)
            {
                for (int x = 0; x < 32; x++)
                {
                    //the pixel centre on the plate, then its texel (v down the image: +Y is up in the picture)
                    float wx = ((x + 0.5f) / 32 * 2 - 1) * 1.0f, wy = (1 - (y + 0.5f) / 32 * 2) * 1.0f;
                    int tx = (int)Math.Floor(wx / 0.125f), ty = (int)Math.Floor(wy / 0.125f);
                    bool opaque = (((tx + ty) & 1) == 0);
                    bool sawSky = px[y * 32 + x] > 0.5f;
                    if (opaque != sawSky) match++;
                    n++;
                }
            }
            float frac = match / (float)n;
            Check("ray-cutout-checker", frac >= 0.97f, frac.ToString());
        }

        static void T_RayStochasticAlpha()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-stochastic-alpha")) return;
            using var scene = new RayGpuScene(r);
            using var sky = new RaySkyMap(r);
            using var integ = new RayIntegrator(r, 32, 32);
            sky.FillUniform(Vector3.One);
            var tex = scene.Textures;
            uint a30 = tex.Get(AlphaTexture(4, 4, 0, 0, 0, (x, y) => 77)); //77/255 = 0.302
            var m = PlainMaterial(tex, a30, 1, 0, 0);
            m.AlphaMode = (uint)RayAlphaMode.Stochastic;
            scene.Set(new List<RayGpuScene.Item> { new RayGpuScene.Item { Geometry = MakePlate(100), Material = m, World = Identity3x4() } });
            scene.Update();
            var fc = LookAt(new Vector3(0, 0, 10), Vector3.Zero, 0.2f, 32, 32);
            scene.Bind(ref fc);
            sky.Bind(ref fc);
            //10 passes × 32×32 = 10 240 rays; a black plate hit gives 0, a ray let through sees the sky (1)
            var px = PixelLuminance(r, integ, fc, 10);
            double s = 0;
            foreach (var p in px) s += p;
            float hit = 1 - (float)(s / px.Length);
            Check("ray-stochastic-alpha", Math.Abs(hit - 77 / 255.0f) <= 0.02f, hit.ToString());
        }

        static void T_RayThinGlass()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-thin-glass")) return;
            using var scene = new RayGpuScene(r);
            using var sky = new RaySkyMap(r);
            using var integ = new RayIntegrator(r, 32, 32);
            sky.FillUniform(Vector3.Zero);
            var tex = scene.Textures;
            uint clear = tex.Get(AlphaTexture(4, 4, 255, 255, 255, (x, y) => 0));
            var glass = PlainMaterial(tex, clear, 0, 0, 1);
            glass.AlphaMode = (uint)RayAlphaMode.Glass;
            var lamp = PlainMaterial(tex, tex.White, 1, 0, 0);
            lamp.Emissive = 1;
            var below = RayAccel.EntityWorld(Matrix.Identity, Vector3.One, Quaternion.Identity, new Vector3(0, 0, -1));
            scene.Set(new List<RayGpuScene.Item>
            {
                new RayGpuScene.Item { Geometry = MakePlate(100), Material = glass, World = Identity3x4() },
                new RayGpuScene.Item { Geometry = MakePlate(100), Material = lamp, World = below },
            });
            scene.Update();
            var fc = LookAt(new Vector3(0, 0, 10), Vector3.Zero, 0.05f, 32, 32);
            scene.Bind(ref fc);
            sky.Bind(ref fc);
            fc.MaxBounces = 0; //only the light straight through: the white emitter would bounce light back off the glass
            float v = MeanCentre(r, integ, fc, 256, 16);
            float F = 0.04f, expect = (1 - F) * (1 - F) / (1 - F * F);
            Check("ray-thin-glass", Math.Abs(v - expect) <= 0.01f * expect, v + " vs " + expect);
        }

        /// <summary>A decal shader with no colour texture (normal-only / unresolved): nothing to show, so Ray leaves it out;
        /// a decal with its colour, and an opaque grey surface, stay.</summary>
        static void T_RayDecalWithoutColour()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-decal-no-colour")) return;
            using var scene = new RayGpuScene(r);
            var tex = scene.Textures;
            var bare = PlainMaterial(tex, tex.Grey, 1, 0, 0);
            bare.AlphaMode = (uint)RayAlphaMode.Stochastic;
            Check("ray-decal-no-colour-hidden", RayMaterials.Hidden(bare, tex));
            var coloured = bare;
            coloured.Diffuse = tex.Get(AlphaTexture(4, 4, 90, 80, 70, (x, y) => 128));
            Check("ray-decal-coloured-shown", !RayMaterials.Hidden(coloured, tex));
            Check("ray-grey-opaque-shown", !RayMaterials.Hidden(PlainMaterial(tex, tex.Grey, 1, 0, 0), tex));
        }

        static void T_RayWaterMesh()
        {
            var quads = new List<RayWaterQuad>
            {
                new RayWaterQuad { Min = new Vector2(0, 0), Max = new Vector2(10, 20), Z = 1, Type = 0 },
                new RayWaterQuad { Min = new Vector2(-5, -5), Max = new Vector2(0, 0), Z = 2, Type = 1 },
            };
            var geoms = RayWater.BuildMeshes(quads);
            int tris = 0;
            float area = 0;
            foreach (var g in geoms)
            {
                tris += (int)g.IndicesCount / 3;
                var ib = g.IndexBuffer.Indices;
                for (int i = 0; i < ib.Length; i += 3)
                {
                    var a = g.VertexData.GetVector3(ib[i], (int)VertexSemantics.Position);
                    var b = g.VertexData.GetVector3(ib[i + 1], (int)VertexSemantics.Position);
                    var c = g.VertexData.GetVector3(ib[i + 2], (int)VertexSemantics.Position);
                    var cr = Vector3.Cross(b - a, c - a);
                    Check("ray-water-up", cr.Z > 0, cr.ToString());
                    area += cr.Length() / 2;
                }
            }
            Check("ray-water-tris", tris == 3, tris.ToString());
            Check("ray-water-area", Math.Abs(area - (200 + 12.5f)) < 1e-3f, area.ToString());
            //more quads than fit 16-bit indices go into several meshes
            var many = new List<RayWaterQuad>();
            for (int i = 0; i < 20000; i++) many.Add(new RayWaterQuad { Min = new Vector2(i, 0), Max = new Vector2(i + 1, 1), Z = 0 });
            var mg = RayWater.BuildMeshes(many);
            bool fits = mg.Count >= 2;
            foreach (var g in mg) fits &= g.VertexData.VertexCount <= 65536;
            Check("ray-water-split", fits, mg.Count.ToString());
        }
    }
}
