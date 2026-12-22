using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Rendering.Ray;
using CodeWalker.Utils;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using Vortice.Direct3D12;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterRayMaterials()
        {
            Register("RayMaterialRules", T_RayMaterialRules);
            Register("RayTextures", T_RayTextures);
            Register("RayMaterialEval", T_RayMaterialEval);
            Register("RayTerrainRules", T_RayTerrainRules);
            Register("RayTerrainMaskEval", T_RayTerrainMaskEval);
            Register("RayTintPaletteTexel", T_RayTintPaletteTexel);
        }

        static RenderableGeometry MakeShaderGeom(string sps, float falloff = 100, params (ShaderParamNames name, Texture tex)[] textures)
        {
            var dg = new DrawableGeometry();
            dg.Shader = new ShaderFX { FileName = new MetaHash(JenkHash.GenHash(sps)) };
            var g = new RenderableGeometry
            {
                DrawableGeom = dg,
                specularFalloffMult = falloff,
                specularIntensityMult = 1,
                bumpiness = 1,
            };
            g.TextureParamHashes = new ShaderParamNames[textures.Length];
            g.Textures = new TextureBase[textures.Length];
            for (int i = 0; i < textures.Length; i++)
            {
                g.TextureParamHashes[i] = textures[i].name;
                g.Textures[i] = textures[i].tex;
            }
            return g;
        }

        static Texture[] TexturesOf(RenderableGeometry g)
        {
            var r = new Texture[g.Textures.Length];
            for (int i = 0; i < r.Length; i++) r[i] = g.Textures[i] as Texture;
            return r;
        }

        static RayMaterial Mat(string sps, float falloff = 100, float emissiveScale = 1)
        {
            var g = MakeShaderGeom(sps, falloff);
            return RayMaterials.FromGeometry(g, TexturesOf(g), null, emissiveScale);
        }

        static void T_RayMaterialRules()
        {
            var trees = Mat("trees_normal_spec.sps");
            Check("ray-mat-trees-cutout", trees.AlphaMode == (uint)RayAlphaMode.Cutout && Math.Abs(trees.AlphaCutoff - 0.5f) < 1e-6f, trees.AlphaMode + " " + trees.AlphaCutoff);
            Check("ray-mat-cutout", Mat("normal_cutout.sps").AlphaMode == (uint)RayAlphaMode.Cutout);
            Check("ray-mat-glass", Mat("glass_pv.sps").AlphaMode == (uint)RayAlphaMode.Glass);
            Check("ray-mat-vehglass", Mat("vehicle_vehglass.sps").AlphaMode == (uint)RayAlphaMode.Glass);
            Check("ray-mat-water", Mat("water_river.sps").AlphaMode == (uint)RayAlphaMode.Water);
            Check("ray-mat-decal", Mat("decal.sps").AlphaMode == (uint)RayAlphaMode.Stochastic);
            Check("ray-mat-alpha", Mat("normal_spec_alpha.sps").AlphaMode == (uint)RayAlphaMode.Stochastic);
            Check("ray-mat-opaque", Mat("normal_spec.sps").AlphaMode == (uint)RayAlphaMode.Opaque);
            //emission in cd/m²: emissive scale × the shader's emissiveMultiplier × RayMaterials.NitsPerEmissive
            var em = Mat("emissive.sps", 100, 3);
            Check("ray-mat-emissive", Math.Abs(em.Emissive - 3 * RayMaterials.NitsPerEmissive) < 1e-3f, em.Emissive.ToString());
            Check("ray-mat-not-emissive", Mat("normal_spec.sps", 100, 3).Emissive == 0);
            Check("ray-mat-emissive-alpha", Mat("emissive_alpha.sps", 100, 2) is var ea && Math.Abs(ea.Emissive - 2 * RayMaterials.NitsPerEmissive) < 1e-3f && ea.AlphaMode == (uint)RayAlphaMode.Stochastic);
            var gm = MakeShaderGeom("emissivestrong.sps", 100);
            gm.emissiveMultiplier = 4;
            var em4 = RayMaterials.FromGeometry(gm, TexturesOf(gm), null, 0.5f);
            Check("ray-mat-emissive-multiplier", Math.Abs(em4.Emissive - 2 * RayMaterials.NitsPerEmissive) < 1e-3f, em4.Emissive.ToString());
            Check("ray-mat-paint-metal", Mat("vehicle_paint1.sps").Metallic > 0);
            Check("ray-mat-no-metal", Mat("normal_spec.sps").Metallic == 0 && Mat("vehicle_generic.sps").Metallic == 0);
            Check("ray-mat-terrain-flag", (Mat("terrain_cb_w_4lyr.sps").Flags & RayMaterials.FlagTerrain) != 0);

            float r100 = Mat("normal_spec.sps", 100).Roughness;
            float r4000 = Mat("normal_spec.sps", 4000).Roughness;
            float r0 = Mat("normal_spec.sps", 0).Roughness;
            Check("ray-mat-roughness-monotonic", r100 > r4000, r100 + " " + r4000);
            Check("ray-mat-roughness-range", r4000 >= 0.05f && r100 <= 1 && r0 == 1, r100 + " " + r4000 + " " + r0);
            Check("ray-mat-roughness-formula", Math.Abs(r100 - (float)Math.Sqrt(Math.Sqrt(2.0 / 102))) < 1e-5f, r100.ToString());

            var unknown = MakeShaderGeom("no_such_shader_xyz.sps");
            bool ok;
            try { ok = RayMaterials.FromGeometry(unknown, TexturesOf(unknown), null, 1).AlphaMode == (uint)RayAlphaMode.Opaque; }
            catch { ok = false; }
            Check("ray-mat-unknown-opaque", ok);
            var noShader = new RenderableGeometry { DrawableGeom = new DrawableGeometry() };
            try { ok = RayMaterials.FromGeometry(noShader, null, null, 1).AlphaMode == (uint)RayAlphaMode.Opaque; }
            catch { ok = false; }
            Check("ray-mat-no-shader", ok);
            Check("ray-mat-size", System.Runtime.InteropServices.Marshal.SizeOf<RayMaterial>() == RayMaterials.Stride, System.Runtime.InteropServices.Marshal.SizeOf<RayMaterial>().ToString());
        }

        static Texture MakeTexture(TextureFormat fmt, int w, int h, int levels, byte[] data)
        {
            return new Texture
            {
                Width = (ushort)w,
                Height = (ushort)h,
                Depth = 1,
                Levels = (byte)levels,
                Format = fmt,
                Stride = (ushort)((fmt == TextureFormat.D3DFMT_DXT1) ? (w / 4) * 8 : w * 4),
                Data = new TextureData { FullData = data },
                Name = "raytest",
                NameHash = JenkHash.GenHash("raytest"),
            };
        }

        /// <summary>RayTexTestCS pass 0: every texel of Tex2D[index] at a mip, as float4 (Load), into a readback buffer.</summary>
        static float[] ReadTexels(RayDevice r, uint texIndex, int w, int h, int mip)
        {
            int n = w * h;
            using var outBuf = r.CreateBuffer((ulong)n * 16, HeapType.Default, ResourceFlags.AllowUnorderedAccess, ResourceStates.UnorderedAccess);
            int uav = r.CreateRawUav(outBuf, (ulong)n * 16);
            var cs = r.LoadCompute("RayTexTestCS");
            r.ExecuteAndWait(cl =>
            {
                cl.SetPipelineState(cs);
                cl.SetComputeRoot32BitConstant(0, texIndex, 0);
                cl.SetComputeRoot32BitConstant(0, (uint)uav, 1);
                cl.SetComputeRoot32BitConstant(0, (uint)mip, 2);
                cl.SetComputeRoot32BitConstant(0, (uint)n, 4);
                cl.SetComputeRoot32BitConstant(0, (uint)w, 5);
                cl.SetComputeRoot32BitConstant(0, (uint)h, 6);
                cl.SetComputeRoot32BitConstant(0, 0u, 7);
                cl.Dispatch((uint)((n + 63) / 64), 1, 1);
            });
            var bytes = r.ReadBack(outBuf, (ulong)n * 16, ResourceStates.UnorderedAccess);
            r.FreeDescriptor(uav);
            var f = new float[n * 4];
            Buffer.BlockCopy(bytes, 0, f, 0, bytes.Length);
            return f;
        }

        static float CompareTexels(float[] gpu, byte[] bgra)
        {
            float worst = 0;
            for (int i = 0; i < gpu.Length / 4; i++)
            {
                worst = Math.Max(worst, Math.Abs(gpu[i * 4 + 0] - bgra[i * 4 + 2] / 255.0f));
                worst = Math.Max(worst, Math.Abs(gpu[i * 4 + 1] - bgra[i * 4 + 1] / 255.0f));
                worst = Math.Max(worst, Math.Abs(gpu[i * 4 + 2] - bgra[i * 4 + 0] / 255.0f));
                worst = Math.Max(worst, Math.Abs(gpu[i * 4 + 3] - bgra[i * 4 + 3] / 255.0f));
            }
            return worst;
        }

        static void T_RayTextures()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-textures")) return;
            using var tex = new RayTextures(r);

            //BC1 8x8: four blocks with different end colours and index patterns
            var bc1 = new byte[32];
            var rnd = new Random(5);
            rnd.NextBytes(bc1);
            for (int b = 0; b < 4; b++) { bc1[b * 8 + 0] = (byte)(0x40 * b + 3); bc1[b * 8 + 1] = 0xF8; bc1[b * 8 + 2] = 0x1F; bc1[b * 8 + 3] = (byte)(b * 0x11); } //c0 > c1: 4-colour blocks
            var tBc1 = MakeTexture(TextureFormat.D3DFMT_DXT1, 8, 8, 1, bc1);

            //A8R8G8B8 8x8 with all 4 mips
            var argb = new byte[(64 + 16 + 4 + 1) * 4];
            rnd.NextBytes(argb);
            var tArgb = MakeTexture(TextureFormat.D3DFMT_A8R8G8B8, 8, 8, 4, argb);

            uint iBc1 = tex.Get(tBc1);
            uint iArgb = tex.Get(tArgb);
            Check("ray-tex-same", tex.Get(tBc1) == iBc1 && tex.Count == 2 + RayTextures.BuiltInCount, tex.Count.ToString());
            tex.Flush();

            var g0 = ReadTexels(r, iBc1, 8, 8, 0);
            float e0 = CompareTexels(g0, DDSIO.GetPixels(tBc1, 0));
            Check("ray-tex-bc1", e0 <= 2.0f / 255.0f + 1e-6f, "worst " + e0 * 255);
            var g1 = ReadTexels(r, iArgb, 8, 8, 0);
            float e1 = CompareTexels(g1, DDSIO.GetPixels(tArgb, 0));
            Check("ray-tex-argb", e1 <= 2.0f / 255.0f + 1e-6f, "worst " + e1 * 255);
            var g2 = ReadTexels(r, iArgb, 2, 2, 2);
            float e2 = CompareTexels(g2, DDSIO.GetPixels(tArgb, 2));
            Check("ray-tex-mip2", e2 <= 2.0f / 255.0f + 1e-6f, "worst " + e2 * 255);

            //no data, unknown format, odd sizes: Grey, no exception
            uint iNull = uint.MaxValue, iBad = uint.MaxValue, iShort = uint.MaxValue;
            bool threw = false;
            try
            {
                iNull = tex.Get(new Texture { Width = 8, Height = 8, Levels = 1, Format = TextureFormat.D3DFMT_DXT1 });
                iBad = tex.Get(MakeTexture((TextureFormat)12345, 8, 8, 1, new byte[256]));
                iShort = tex.Get(MakeTexture(TextureFormat.D3DFMT_A8R8G8B8, 8, 8, 1, new byte[10]));
                tex.Get(null);
                tex.Flush();
            }
            catch (Exception ex) { threw = true; Console.WriteLine(ex); }
            Check("ray-tex-missing-grey", !threw && iNull == tex.Grey && iBad == tex.Grey && iShort == tex.Grey, iNull + " " + iBad + " " + iShort + " grey " + tex.Grey);
            var gg = ReadTexels(r, tex.Grey, 1, 1, 0);
            Check("ray-tex-grey-value", Math.Abs(gg[0] - 0.5f) < 0.01f && Math.Abs(gg[3] - 1) < 0.01f, gg[0] + " " + gg[3]);
            var gn = ReadTexels(r, tex.FlatNormal, 1, 1, 0);
            Check("ray-tex-flatnormal", Math.Abs(gn[0] - 0.5f) < 0.01f && Math.Abs(gn[1] - 0.5f) < 0.01f, gn[0] + " " + gn[1]);

            //terrain_cb_w_4lyr: the 4 layer samplers become 4 distinct textures
            var layers = new Texture[4];
            for (int i = 0; i < 4; i++) { var d = new byte[16]; rnd.NextBytes(d); layers[i] = MakeTexture(TextureFormat.D3DFMT_A8R8G8B8, 2, 2, 1, d); }
            var tg = MakeShaderGeom("terrain_cb_w_4lyr.sps", 100,
                (ShaderParamNames.TextureSampler_layer0, layers[0]), (ShaderParamNames.TextureSampler_layer1, layers[1]),
                (ShaderParamNames.TextureSampler_layer2, layers[2]), (ShaderParamNames.TextureSampler_layer3, layers[3]));
            var tm = RayMaterials.FromGeometry(tg, TexturesOf(tg), tex, 1);
            var set = new HashSet<uint> { tm.TerrainLayer0, tm.TerrainLayer1, tm.TerrainLayer2, tm.TerrainLayer3 };
            Check("ray-mat-terrain-4-layers", set.Count == 4 && !set.Contains(tex.Grey) && (tm.Flags & RayMaterials.FlagTerrain) != 0,
                tm.TerrainLayer0 + " " + tm.TerrainLayer1 + " " + tm.TerrainLayer2 + " " + tm.TerrainLayer3);
            var nm = MakeShaderGeom("normal_spec.sps", 100, (ShaderParamNames.DiffuseSampler, tArgb), (ShaderParamNames.BumpSampler, tBc1));
            var nmm = RayMaterials.FromGeometry(nm, TexturesOf(nm), tex, 1);
            Check("ray-mat-samplers", nmm.Diffuse == iArgb && nmm.Normal == iBc1 && (nmm.Flags & RayMaterials.FlagHasNormal) != 0 && nmm.Spec == tex.White);
            tex.Flush();

            long before = tex.Bytes;
            tex.Dispose();
            Check("ray-tex-dispose", tex.Count == 0 && before > 0, before.ToString());
        }

        /// <summary>RayTexTestCS pass 1: RayEvalMaterial on one material (raw buffer) with fixed hit attributes.</summary>
        static void T_RayMaterialEval()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-material-eval")) return;
            using var tex = new RayTextures(r);
            tex.Flush();
            var m = new RayMaterial
            {
                Diffuse = tex.Grey, Diffuse2 = tex.Grey, Normal = tex.FlatNormal, Spec = tex.White, Detail = tex.Grey,
                TerrainLayer0 = tex.Grey, TerrainLayer1 = tex.Grey, TerrainLayer2 = tex.Grey, TerrainLayer3 = tex.Grey, TintPalette = tex.White,
                Bumpiness = 1, SpecIntensity = 1, Roughness = 0.3f, Metallic = 0, Emissive = 2, AlphaCutoff = 0,
                AlphaMode = (uint)RayAlphaMode.Opaque, Flags = 0, SpecFalloff = 0, SpecMaskX = 1, SpecMaskY = 0, SpecMaskZ = 0,
            };
            using var mb = r.CreateUpload(new[] { m });
            int msrv = r.CreateRawSrv(mb, (ulong)RayMaterials.Stride);
            using var outBuf = r.CreateBuffer(64, HeapType.Default, ResourceFlags.AllowUnorderedAccess, ResourceStates.UnorderedAccess);
            int uav = r.CreateRawUav(outBuf, 64);
            var cs = r.LoadCompute("RayTexTestCS");
            r.ExecuteAndWait(cl =>
            {
                cl.SetPipelineState(cs);
                cl.SetComputeRoot32BitConstant(0, (uint)msrv, 0);
                cl.SetComputeRoot32BitConstant(0, (uint)uav, 1);
                cl.SetComputeRoot32BitConstant(0, 1u, 4);
                cl.SetComputeRoot32BitConstant(0, 1u, 7);
                cl.Dispatch(1, 1, 1);
            });
            var bytes = r.ReadBack(outBuf, 64, ResourceStates.UnorderedAccess);
            r.FreeDescriptor(uav);
            r.FreeDescriptor(msrv);
            var f = new float[16];
            Buffer.BlockCopy(bytes, 0, f, 0, 64);
            //out: albedo.rgb, opacity, normal.xyz, roughness, emission.rgb, metallic
            float lin = (float)Math.Pow((128 / 255.0 + 0.055) / 1.055, 2.4);
            Check("ray-eval-albedo-linear", Math.Abs(f[0] - lin) < 0.01f && Math.Abs(f[1] - lin) < 0.01f, f[0] + " vs " + lin);
            Check("ray-eval-normal", f[6] > 0.999f, f[4] + " " + f[5] + " " + f[6]);
            Check("ray-eval-roughness", Math.Abs(f[7] - 0.3f) < 1e-4f, f[7].ToString());
            Check("ray-eval-emission", Math.Abs(f[8] - lin * 2) < 0.02f, f[8].ToString());
            Check("ray-eval-opacity", Math.Abs(f[3] - 1) < 1e-4f, f[3].ToString());
        }

        /// <summary>Terrain layer weights as CodeWalker's TerrainPS: *_cm* from the lookup mask (tc1), *_lod from the 2nd vertex
        /// colour, the others mask/colour mixed by vertex alpha when there is a mask; per-layer bump maps; detail normals.</summary>
        static void T_RayTerrainRules()
        {
            var tx = new Texture[10];
            for (int i = 0; i < tx.Length; i++) tx[i] = MakeTexture(TextureFormat.D3DFMT_A8R8G8B8, 4, 4, 1, new byte[64]);
            (ShaderParamNames, Texture)[] layers =
            {
                (ShaderParamNames.TextureSampler_layer0, tx[0]), (ShaderParamNames.TextureSampler_layer1, tx[1]),
                (ShaderParamNames.TextureSampler_layer2, tx[2]), (ShaderParamNames.TextureSampler_layer3, tx[3]),
                (ShaderParamNames.BumpSampler_layer0, tx[4]), (ShaderParamNames.BumpSampler_layer1, tx[5]),
                (ShaderParamNames.BumpSampler_layer2, tx[6]), (ShaderParamNames.BumpSampler_layer3, tx[7]),
                (ShaderParamNames.lookupSampler, tx[8]),
            };
            var cm = MakeShaderGeom("terrain_cb_w_4lyr_cm_pxm.sps", 100, layers);
            var m = RayMaterials.FromGeometry(cm, TexturesOf(cm), null, 1);
            Check("ray-terrain-cm-mask-only", (m.Flags & RayMaterials.FlagTerrain) != 0 && (m.Flags & RayMaterials.FlagTerrainMaskOnly) != 0 && (m.Flags & RayMaterials.FlagTerrainMaskBlend) == 0, m.Flags.ToString());
            Check("ray-terrain-bumps", (m.Flags & RayMaterials.FlagHasTerrainBump) != 0);
            var lod = MakeShaderGeom("terrain_cb_w_4lyr_lod.sps", 100, layers);
            var ml = RayMaterials.FromGeometry(lod, TexturesOf(lod), null, 1);
            Check("ray-terrain-lod-colour", (ml.Flags & (RayMaterials.FlagTerrainMaskOnly | RayMaterials.FlagTerrainMaskBlend)) == 0, ml.Flags.ToString());
            //the distant hills: TerrainPS mixes the mask into 2tex_blend_lod too (only terrain_cb_w_4lyr_lod has no mask)
            var blod = MakeShaderGeom("terrain_cb_w_4lyr_2tex_blend_lod.sps", 100, layers);
            var mbl = RayMaterials.FromGeometry(blod, TexturesOf(blod), null, 1);
            Check("ray-terrain-blend-lod", (mbl.Flags & RayMaterials.FlagTerrainMaskBlend) != 0, mbl.Flags.ToString());
            var bl = MakeShaderGeom("terrain_cb_w_4lyr_2tex_blend_pxm.sps", 100, layers);
            var mb = RayMaterials.FromGeometry(bl, TexturesOf(bl), null, 1);
            Check("ray-terrain-blend", (mb.Flags & RayMaterials.FlagTerrainMaskBlend) != 0 && (mb.Flags & RayMaterials.FlagTerrainMaskOnly) == 0, mb.Flags.ToString());
            var nomask = MakeShaderGeom("terrain_cb_w_4lyr.sps", 100, layers[0], layers[1], layers[2], layers[3]);
            var mn = RayMaterials.FromGeometry(nomask, TexturesOf(nomask), null, 1);
            Check("ray-terrain-no-mask-colour", (mn.Flags & (RayMaterials.FlagTerrainMaskOnly | RayMaterials.FlagTerrainMaskBlend)) == 0 && (mn.Flags & RayMaterials.FlagHasTerrainBump) == 0, mn.Flags.ToString());

            var det = MakeShaderGeom("normal_spec_detail.sps", 100, (ShaderParamNames.BumpSampler, tx[4]), (ShaderParamNames.DetailSampler, tx[9]));
            det.detailSettings = new System.Numerics.Vector4(0, 0.6f, 12, 14);
            var md = RayMaterials.FromGeometry(det, TexturesOf(det), null, 1);
            Check("ray-detail", (md.Flags & RayMaterials.FlagHasDetail) != 0 && md.DetailIntensity == 0.6f && md.DetailScaleU == 12 && md.DetailScaleV == 14, md.Flags + " " + md.DetailIntensity);
            var nodet = MakeShaderGeom("normal_spec.sps", 100, (ShaderParamNames.BumpSampler, tx[4]));
            Check("ray-no-detail", (RayMaterials.FromGeometry(nodet, TexturesOf(nodet), null, 1).Flags & RayMaterials.FlagHasDetail) == 0);
        }

        /// <summary>GPU: a *_cm* terrain whose lookup mask is (b 1, g 0) everywhere shows layer 1, whatever the vertex colours.</summary>
        static void T_RayTerrainMaskEval()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-terrain-mask-eval")) return;
            using var tex = new RayTextures(r);
            byte[] Solid(byte rr, byte gg, byte bb) { var d = new byte[64]; for (int i = 0; i < 16; i++) { d[i * 4] = bb; d[i * 4 + 1] = gg; d[i * 4 + 2] = rr; d[i * 4 + 3] = 255; } return d; }
            uint l0 = tex.Get(MakeTexture(TextureFormat.D3DFMT_A8R8G8B8, 4, 4, 1, Solid(255, 0, 0)));
            uint l1 = tex.Get(MakeTexture(TextureFormat.D3DFMT_A8R8G8B8, 4, 4, 1, Solid(0, 255, 0)));
            uint l2 = tex.Get(MakeTexture(TextureFormat.D3DFMT_A8R8G8B8, 4, 4, 1, Solid(0, 0, 255)));
            uint l3 = tex.Get(MakeTexture(TextureFormat.D3DFMT_A8R8G8B8, 4, 4, 1, Solid(255, 0, 255)));
            uint mask = tex.Get(MakeTexture(TextureFormat.D3DFMT_A8R8G8B8, 4, 4, 1, Solid(0, 0, 255)));
            tex.Flush();
            var m = new RayMaterial
            {
                Diffuse = tex.Grey, Diffuse2 = tex.Grey, Normal = tex.FlatNormal, Spec = tex.White, Detail = tex.Grey,
                TerrainLayer0 = l0, TerrainLayer1 = l1, TerrainLayer2 = l2, TerrainLayer3 = l3, TintPalette = tex.White,
                Lookup = mask, TerrainBump0 = tex.FlatNormal, TerrainBump1 = tex.FlatNormal, TerrainBump2 = tex.FlatNormal, TerrainBump3 = tex.FlatNormal,
                Bumpiness = 1, SpecIntensity = 0, Roughness = 1, AlphaMode = (uint)RayAlphaMode.Opaque,
                Flags = RayMaterials.FlagTerrain | RayMaterials.FlagTerrainMaskOnly | RayMaterials.FlagHasTerrainBump, SpecMaskX = 1,
            };
            var f = EvalMaterialOnGpu(r, m);
            Check("ray-terrain-mask-eval", f[0] < 0.01f && f[1] > 0.99f && f[2] < 0.01f, f[0] + " " + f[1] + " " + f[2]);
            Check("ray-terrain-flat-bumps", f[6] > 0.999f, f[4] + " " + f[5] + " " + f[6]);
        }

        /// <summary>The tint palette's column is the vertex byte itself (texel-exact, as the raster): byte 254 must not bleed the
        /// magenta "unused" texel 255 that GTA palettes end with (purple beaches at Del Perro).</summary>
        static void T_RayTintPaletteTexel()
        {
            var r = MakeRay();
            if (RaySkip(r, "ray-tint-texel")) return;
            using var tex = new RayTextures(r);
            var pd = new byte[256 * 4];
            pd[254 * 4 + 2] = 255; pd[254 * 4 + 1] = 255; pd[254 * 4 + 3] = 255;
            pd[255 * 4 + 2] = 255; pd[255 * 4 + 1] = 127; pd[255 * 4] = 255; pd[255 * 4 + 3] = 255;
            uint pal = tex.Get(MakeTexture(TextureFormat.D3DFMT_A8R8G8B8, 256, 1, 1, pd));
            tex.Flush();
            var m = new RayMaterial
            {
                Diffuse = tex.White, Diffuse2 = tex.Grey, Normal = tex.FlatNormal, Spec = tex.White, Detail = tex.Grey,
                TerrainLayer0 = tex.Grey, TerrainLayer1 = tex.Grey, TerrainLayer2 = tex.Grey, TerrainLayer3 = tex.Grey, TintPalette = pal,
                Lookup = tex.White, TerrainBump0 = tex.FlatNormal, TerrainBump1 = tex.FlatNormal, TerrainBump2 = tex.FlatNormal, TerrainBump3 = tex.FlatNormal,
                Bumpiness = 1, Roughness = 1, AlphaMode = (uint)RayAlphaMode.Opaque, Flags = RayMaterials.FlagTint, SpecMaskX = 1,
            };
            var f = EvalMaterialOnGpu(r, m);
            Check("ray-tint-texel", f[0] > 0.99f && f[1] > 0.99f && f[2] < 0.01f, f[0] + " " + f[1] + " " + f[2]);
        }

        /// <summary>RayTexTestCS pass 1 on one material: albedo.rgb, opacity, normal.xyz, roughness, emission.rgb, metallic, specular.</summary>
        static float[] EvalMaterialOnGpu(RayDevice r, RayMaterial m)
        {
            using var mb = r.CreateUpload(new[] { m });
            int msrv = r.CreateRawSrv(mb, (ulong)RayMaterials.Stride);
            using var outBuf = r.CreateBuffer(64, HeapType.Default, ResourceFlags.AllowUnorderedAccess, ResourceStates.UnorderedAccess);
            int uav = r.CreateRawUav(outBuf, 64);
            var cs = r.LoadCompute("RayTexTestCS");
            r.ExecuteAndWait(cl =>
            {
                cl.SetPipelineState(cs);
                cl.SetComputeRoot32BitConstant(0, (uint)msrv, 0);
                cl.SetComputeRoot32BitConstant(0, (uint)uav, 1);
                cl.SetComputeRoot32BitConstant(0, 1u, 4);
                cl.SetComputeRoot32BitConstant(0, 1u, 7);
                cl.Dispatch(1, 1, 1);
            });
            var bytes = r.ReadBack(outBuf, 64, ResourceStates.UnorderedAccess);
            r.FreeDescriptor(uav);
            r.FreeDescriptor(msrv);
            var f = new float[16];
            Buffer.BlockCopy(bytes, 0, f, 0, 64);
            return f;
        }
    }
}
