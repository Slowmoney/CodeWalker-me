using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CodeWalker.Rendering.Ray
{
    public enum RayAlphaMode : uint
    {
        Opaque = 0,
        /// <summary>Alpha test at AlphaCutoff (foliage, fences).</summary>
        Cutout = 1,
        /// <summary>Kept with probability alpha (decals, road markings, alpha-blended shaders).</summary>
        Stochastic = 2,
        /// <summary>Thin dielectric: Fresnel reflection and tinted transmission.</summary>
        Glass = 3,
        Water = 4,
    }

    /// <summary>
    /// One GTA material translated for the path tracer; RayMaterial.hlsli has the same layout (RayMaterials.Stride bytes).
    /// Texture fields are RayTextures indices into the bindless heap.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct RayMaterial
    {
        public uint Diffuse, Diffuse2, Normal, Spec, Detail, TerrainLayer0, TerrainLayer1, TerrainLayer2, TerrainLayer3, TintPalette;
        public float Bumpiness, SpecIntensity, Roughness, Metallic, Emissive, AlphaCutoff;
        public uint AlphaMode, Flags;
        /// <summary>specularFalloffMult: with a spec map, roughness per texel comes from specmap.a × this.</summary>
        public float SpecFalloff;
        /// <summary>specMapIntMask: which spec-map channels make the intensity.</summary>
        public float SpecMaskX, SpecMaskY, SpecMaskZ;
        /// <summary>Terrain: the layer-weight mask (lookupSampler, on the 2nd UV set).</summary>
        public uint Lookup;
        /// <summary>detailSettings.y: how strongly the detail map's normals add to the normal map's.</summary>
        public float DetailIntensity;
        /// <summary>Terrain: the layers' normal maps (BumpSampler_layer0..3).</summary>
        public uint TerrainBump0, TerrainBump1, TerrainBump2, TerrainBump3;
        /// <summary>detailSettings.zw: the detail map's tiling over UV0.</summary>
        public float DetailScaleU, DetailScaleV;
        public float Pad0, Pad1;
    }

    public static class RayMaterials
    {
        public const int Stride = 128;
        public const uint FlagTerrain = 1;
        /// <summary>The tint palette's u comes from the second vertex colour (trees_*_tnt) instead of the first.</summary>
        public const uint FlagTintColour1 = 2;
        public const uint FlagTint = 4;
        public const uint FlagHasNormal = 8;
        public const uint FlagHasSpec = 16;
        public const uint FlagHasDiffuse2 = 32;
        /// <summary>Terrain *_cm*: the layer weights are the lookup mask (the vertices have no 2nd colour).</summary>
        public const uint FlagTerrainMaskOnly = 64;
        /// <summary>Terrain with a mask: weights = lerp(mask, 2nd vertex colour, 1st vertex colour's alpha), as TerrainPS.</summary>
        public const uint FlagTerrainMaskBlend = 128;
        public const uint FlagHasDetail = 256;
        public const uint FlagHasTerrainBump = 512;

        /// <summary>
        /// The physical material for a geometry (rules of the spec): emissive* shaders emit albedo × emissiveScale; trees*/cutout
        /// shaders are alpha-tested at 0.5; decal*/*alpha shaders are stochastic; glass* is glass, water_* is water; terrain_cb_*
        /// blends 4 layers by vertex colour; roughness = clamp(1 - log2(specularFalloffMult)/12, 0.05, 1); only vehicle_paint* is
        /// metallic; GTA's baked vertex lighting is not used. textures is parallel to g.Textures (resolved ones); tex may be null
        /// (then every texture index is 0). Never throws on odd data.
        /// </summary>
        public static RayMaterial FromGeometry(RenderableGeometry g, Texture[] textures, RayTextures tex, float emissiveScale)
        {
            uint grey = tex?.Grey ?? 0, flat = tex?.FlatNormal ?? 0, white = tex?.White ?? 0;
            var m = new RayMaterial
            {
                Diffuse = grey, Diffuse2 = grey, Normal = flat, Spec = white, Detail = grey,
                TerrainLayer0 = grey, TerrainLayer1 = grey, TerrainLayer2 = grey, TerrainLayer3 = grey, TintPalette = white,
                Bumpiness = 1, SpecIntensity = 0, Roughness = 1, Metallic = 0, Emissive = 0, AlphaCutoff = 0,
                AlphaMode = (uint)RayAlphaMode.Opaque, Flags = 0,
                SpecFalloff = 0, SpecMaskX = 1, SpecMaskY = 0, SpecMaskZ = 0,
                Lookup = white, DetailIntensity = 0, TerrainBump0 = flat, TerrainBump1 = flat, TerrainBump2 = flat, TerrainBump3 = flat,
                DetailScaleU = 1, DetailScaleV = 1,
            };
            if (g == null) return m;

            m.Bumpiness = g.bumpiness;
            m.SpecIntensity = g.specularIntensityMult;
            m.SpecFalloff = g.specularFalloffMult;
            m.Roughness = RoughnessFromFalloff(g.specularFalloffMult);
            var mask = g.specMapIntMask;
            if ((mask.X != 0) || (mask.Y != 0) || (mask.Z != 0))
            {
                m.SpecMaskX = mask.X; m.SpecMaskY = mask.Y; m.SpecMaskZ = mask.Z;
            }

            string name = ShaderFileName(g.DrawableGeom?.Shader);
            if (name.StartsWith("water_")) m.AlphaMode = (uint)RayAlphaMode.Water;
            else if (name.StartsWith("glass") || name.StartsWith("vehicle_vehglass")) m.AlphaMode = (uint)RayAlphaMode.Glass;
            else if (name.Contains("decal") || name.Contains("alpha")) m.AlphaMode = (uint)RayAlphaMode.Stochastic;
            else if (name.StartsWith("trees") || name.Contains("cutout"))
            {
                m.AlphaMode = (uint)RayAlphaMode.Cutout;
                m.AlphaCutoff = 0.5f;
            }
            if (name.Contains("emissive")) m.Emissive = emissiveScale * Math.Max(g.emissiveMultiplier, 0) * NitsPerEmissive;
            if (name.StartsWith("vehicle_paint")) m.Metallic = 0.5f;
            bool terrain = name.StartsWith("terrain_cb_");
            if (terrain) m.Flags |= FlagTerrain;
            if (name.StartsWith("trees") && name.Contains("tnt")) m.Flags |= FlagTintColour1;

            bool hasLookup = false, hasDetail = false;
            var names = g.TextureParamHashes;
            if ((names != null) && (textures != null))
            {
                int n = Math.Min(names.Length, textures.Length);
                for (int i = 0; i < n; i++)
                {
                    var t = textures[i];
                    if (t == null) continue;
                    uint idx = tex?.Get(t) ?? 0;
                    switch (names[i])
                    {
                        case ShaderParamNames.DiffuseSampler: m.Diffuse = idx; break;
                        case ShaderParamNames.DiffuseSampler2:
                        case ShaderParamNames.TextureSampler2: m.Diffuse2 = idx; m.Flags |= FlagHasDiffuse2; break;
                        case ShaderParamNames.BumpSampler: m.Normal = idx; m.Flags |= FlagHasNormal; break;
                        case ShaderParamNames.SpecSampler: m.Spec = idx; m.Flags |= FlagHasSpec; break;
                        case ShaderParamNames.DetailSampler: m.Detail = idx; hasDetail = true; break;
                        case ShaderParamNames.TintPaletteSampler: m.TintPalette = idx; m.Flags |= FlagTint; break;
                        case ShaderParamNames.TextureSampler_layer0: m.TerrainLayer0 = idx; break;
                        case ShaderParamNames.TextureSampler_layer1: m.TerrainLayer1 = idx; break;
                        case ShaderParamNames.TextureSampler_layer2: m.TerrainLayer2 = idx; break;
                        case ShaderParamNames.TextureSampler_layer3: m.TerrainLayer3 = idx; break;
                        case ShaderParamNames.BumpSampler_layer0: m.TerrainBump0 = idx; m.Flags |= FlagHasTerrainBump; break;
                        case ShaderParamNames.BumpSampler_layer1: m.TerrainBump1 = idx; m.Flags |= FlagHasTerrainBump; break;
                        case ShaderParamNames.BumpSampler_layer2: m.TerrainBump2 = idx; m.Flags |= FlagHasTerrainBump; break;
                        case ShaderParamNames.BumpSampler_layer3: m.TerrainBump3 = idx; m.Flags |= FlagHasTerrainBump; break;
                        case ShaderParamNames.lookupSampler: m.Lookup = idx; hasLookup = true; break;
                    }
                }
            }
            //TerrainPS: only terrain_cb_w_4lyr_lod blends by the vertex colour alone; every other variant with a mask uses it
            if (terrain && !name.StartsWith("terrain_cb_w_4lyr_lod") && hasLookup)
            {
                m.Flags |= name.Contains("_cm") ? FlagTerrainMaskOnly : FlagTerrainMaskBlend;
            }
            if (hasDetail && ((m.Flags & FlagHasNormal) != 0))
            {
                m.Flags |= FlagHasDetail;
                m.DetailIntensity = g.detailSettings.Y;
                m.DetailScaleU = g.detailSettings.Z;
                m.DetailScaleV = g.detailSettings.W;
            }
            return m;
        }

        /// <summary>Emitted luminance (cd/m², × the albedo) per unit of the shader's emissiveMultiplier. Picked by eye on night downtown frames.</summary>
        public const float NitsPerEmissive = 200;

        /// <summary>A decal with no colour texture (normal-only decals, or one whose texture isn't there): in the game it only
        /// changes the surface under it, so Ray leaves it out rather than drawing a grey patch.</summary>
        public static bool Hidden(RayMaterial m, RayTextures tex)
        {
            return (tex != null) && (m.AlphaMode == (uint)RayAlphaMode.Stochastic) && (m.Diffuse == tex.Grey);
        }

        /// <summary>Unpolarised Fresnel reflectance of a smooth dielectric boundary: cosI on the incident side, eta = n(other side) / n(this side); 1 past the critical angle.</summary>
        public static float FresnelDielectric(float cosI, float eta)
        {
            cosI = Math.Clamp(cosI, 0, 1);
            float sinT2 = (1 - cosI * cosI) / (eta * eta);
            if (sinT2 >= 1) return 1;
            float cosT = (float)Math.Sqrt(1 - sinT2);
            float rs = (cosI - eta * cosT) / (cosI + eta * cosT);
            float rp = (eta * cosI - cosT) / (eta * cosI + cosT);
            return 0.5f * (rs * rs + rp * rp);
        }

        /// <summary>specularFalloffMult is a Blinn–Phong exponent n: GGX α = √(2/(n+2)), roughness = √α (RayMaterial.hlsli twin).</summary>
        public static float RoughnessFromFalloff(float falloff)
        {
            if (!(falloff > 1)) return 1;
            double alpha = Math.Sqrt(2.0 / (falloff + 2.0));
            return Math.Clamp((float)Math.Sqrt(alpha), 0.05f, 1.0f);
        }

        /// <summary>Upward surface normal z from which rain makes a surface wet.</summary>
        public const float WetMinUp = 0.7f;

        /// <summary>Rain (RaySky.Wet): an upward surface gets roughness × 0.35 and specular × 1.5 (at most 1) — RayTraceCS twin.</summary>
        public static void WetSurface(ref float roughness, ref float specular, float upZ)
        {
            if (upZ < WetMinUp) return;
            roughness *= 0.35f;
            specular = Math.Min(specular * 1.5f, 1);
        }

        /// <summary>The shader file name (lower case, e.g. "trees_normal_spec.sps"); "" when unknown.</summary>
        public static string ShaderFileName(ShaderFX s)
        {
            if (s == null) return "";
            uint h = s.FileName.Hash;
            if (h == 0) return "";
            if (KnownNames.TryGetValue(h, out var n)) return n;
            var str = JenkIndex.TryGetString(h);
            return string.IsNullOrEmpty(str) ? "" : str.ToLowerInvariant();
        }

        private static readonly Dictionary<uint, string> KnownNames = BuildKnownNames();

        private static Dictionary<uint, string> BuildKnownNames()
        {
            //GTA V's shader files (the ones CodeWalker's ShaderManager knows), so the rules work without the string index
            const string all = "alpha blend_2lyr cable cloth_default cloth_normal_spec cloth_normal_spec_alpha cloth_normal_spec_cutout cloth_normal_spec_tnt cloth_spec_alpha cloth_spec_cutout cutout cutout_fence cutout_fence_normal cutout_hard cutout_spec_tnt cutout_tnt cutout_um decal decal_amb_only decal_dirt decal_emissive_only decal_emissivenight_only decal_glue decal_normal_only decal_spec_only decal_tnt default default_detail default_spec default_terrain_wet default_tnt default_um distance_map emissive emissive_additive_alpha emissive_alpha emissive_alpha_tnt emissive_clip emissive_speclum emissive_tnt emissivenight emissivenight_alpha emissivenight_geomnightonly emissivestrong emissivestrong_alpha glass glass_breakable glass_breakable_screendooralpha glass_displacement glass_emissive glass_emissive_alpha glass_emissivenight glass_emissivenight_alpha glass_env glass_normal_spec_reflect glass_pv glass_pv_env glass_reflect glass_spec mirror_crack mirror_decal mirror_default normal normal_alpha normal_cubemap_reflect normal_cutout normal_cutout_tnt normal_cutout_um normal_decal normal_decal_pxm normal_decal_pxm_tnt normal_decal_tnt normal_detail normal_detail_dpm normal_diffspec normal_diffspec_detail normal_diffspec_detail_dpm normal_diffspec_detail_dpm_tnt normal_diffspec_detail_tnt normal_diffspec_tnt normal_pxm normal_pxm_tnt normal_reflect normal_reflect_alpha normal_screendooralpha normal_spec normal_spec_alpha normal_spec_cubemap_reflect normal_spec_cutout normal_spec_cutout_tnt normal_spec_decal normal_spec_decal_detail normal_spec_decal_nopuddle normal_spec_decal_pxm normal_spec_decal_tnt normal_spec_detail normal_spec_detail_dpm normal_spec_detail_dpm_tnt normal_spec_detail_dpm_vertdecal_tnt normal_spec_detail_tnt normal_spec_dpm normal_spec_emissive normal_spec_pxm normal_spec_pxm_tnt normal_spec_reflect normal_spec_reflect_alpha normal_spec_reflect_emissivenight normal_spec_reflect_emissivenight_alpha normal_spec_screendooralpha normal_spec_tnt normal_spec_tnt_pxm normal_spec_um normal_terrain_wet normal_tnt normal_tnt_pxm normal_um parallax parallax_specmap reflect reflect_alpha reflect_decal spec spec_alpha spec_const spec_decal spec_reflect spec_reflect_alpha spec_reflect_decal spec_screendooralpha spec_tnt spec_twiddle_tnt terrain_cb_4lyr terrain_cb_4lyr_lod terrain_cb_w_4lyr terrain_cb_w_4lyr_2tex terrain_cb_w_4lyr_2tex_blend terrain_cb_w_4lyr_2tex_blend_lod terrain_cb_w_4lyr_2tex_blend_pxm terrain_cb_w_4lyr_2tex_blend_pxm_spm terrain_cb_w_4lyr_2tex_pxm terrain_cb_w_4lyr_cm terrain_cb_w_4lyr_cm_pxm terrain_cb_w_4lyr_cm_pxm_tnt terrain_cb_w_4lyr_cm_tnt terrain_cb_w_4lyr_lod terrain_cb_w_4lyr_pxm terrain_cb_w_4lyr_pxm_spm terrain_cb_w_4lyr_spec terrain_cb_w_4lyr_spec_int terrain_cb_w_4lyr_spec_int_pxm terrain_cb_w_4lyr_spec_pxm trees trees_lod trees_lod2 trees_normal trees_normal_diffspec trees_normal_diffspec_tnt trees_normal_spec trees_normal_spec_tnt trees_tnt vehicle_badges vehicle_basic vehicle_blurredrotor vehicle_blurredrotor_emissive vehicle_cloth vehicle_cutout vehicle_dash_emissive vehicle_dash_emissive_opaque vehicle_decal vehicle_decal2 vehicle_detail vehicle_detail2 vehicle_emissive_alpha vehicle_emissive_opaque vehicle_generic vehicle_interior vehicle_interior2 vehicle_licenseplate vehicle_lights vehicle_lightsemissive vehicle_mesh vehicle_mesh2_enveff vehicle_nosplash vehicle_nowater vehicle_paint1 vehicle_paint2 vehicle_paint3 vehicle_paint3_enveff vehicle_paint4 vehicle_paint4_enveff vehicle_paint5_enveff vehicle_paint6_enveff vehicle_paint7 vehicle_paint7_enveff vehicle_paint8 vehicle_paint9 vehicle_shuts vehicle_tire vehicle_tire_emissive vehicle_track vehicle_track2 vehicle_track_emissive vehicle_vehglass vehicle_vehglass_inner water_decal water_fountain water_poolenv water_river water_riverfoam water_riverlod water_riverocean water_rivershallow water_shallow water_terrainfoam weapon_normal_spec_tnt weapon_normal_spec_detail_tnt weapon_normal_spec_detail_palette ped ped_alpha ped_cloth ped_cloth_enveff ped_decal ped_default ped_emissive ped_fur ped_hair_cutout_alpha ped_hair_spiked ped_nopeddamagedecals ped_palette ped_wrinkle ped_wrinkle_cloth ped_wrinkle_cs grass grass_fur grass_fur_mask grass_batch";
            var d = new Dictionary<uint, string>();
            foreach (var n in all.Split(' '))
            {
                if (n.Length == 0) continue;
                var f = n + ".sps";
                d[JenkHash.GenHash(f)] = f;
            }
            return d;
        }
    }
}
