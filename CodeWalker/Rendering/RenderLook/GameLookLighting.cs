using System.Numerics;
using CodeWalker.Mathematics;
using System;

namespace CodeWalker.Rendering
{
    /*
     The game's base light ("Как в игре"), from the deferred directional pass:
     gta-shaders/common/win32_40_final/directional.fxc_PS_directional_standard (sun + ambient) and _ambient (ambient only).

     G-buffer (default.fxc_PS_DeferredTextured): gbuf0.rgb = texture colour (gamma space), gbuf3.xy = sqrt(0.5 * (vertex R + natural push)),
     sqrt(0.5 * vertex G); the stencil bit 8 marks interiors.

     Per pixel, n = normal, V = to the eye, L = to the light:
       albedo   = gbuf0.rgb^2                                         (the gamma decode)
       natF     = ((gbuf3.x * ao)^2 * 2)^2 = (vertex R + push)^2 * ao^4,   artF = (vertex G)^2 * ao^4
       t        = max((n.z + Nat0.w) * Nat1.w, 0)                      (a blend of the "up" and "down" ambient colours)
       natural  = Nat0.rgb * t + Nat1.rgb
       dirAmb   = DirAmbColour.rgb * sat(dot(n, DirAmbDir))            (the direction is packed in the .w of Int1/Ext0/Ext1)
       artif    = interior ? Int0.rgb * t + Int1.rgb : Ext0.rgb * t + Ext1.rgb
       ambient  = (natural + dirAmb) * natF + artif * artF
       kd       = 1 - specInt * F(NdotV),  F(x) = f0 + (1 - f0)(1 - x)^5, f0 = 1 - gbuf2.z (0.02 for default.fxc)
       sun      = (albedo * NdotL * kd + (p + 2) / 8 * NdotH^p * F(HdotL) * specInt * NdotL) * LightColour * shadow
       colour   = albedo * ambient * kd + sun + albedo * emissive * 16 * NdotV  (then x globalScalars3.z)
     The sun and moon colour comes from the timecycle: light_dir_col * light_dir_mult (no sky_hdr).

     The game's CPU code that fills these constants is not available. Reconstructed (the shader and the key names agree with it):
       Nat0 = down - up, Nat1 = up (down = light_natural_amb_down_col * _intensity, up = light_natural_amb_up_col * _intensity * _intensity_mult),
       Nat0.w = light_amb_down_wrap, Nat1.w = 1 / (1 + wrap): a floor gets "down", a ceiling "up", the down light wraps to n.z = -wrap;
       Int/Ext the same from light_artificial_int_* / light_artificial_ext_*;
       DirAmbColour = light_directional_amb_col * _intensity * _intensity_mult, DirAmbDir = the sun (moon) direction.
       light_directional_amb_bounce_enabled is not used: no second direction reaches the shader.
     Shadow softness: dir_shadow_softness (0 by day, 1 at night) widens the shadow filter; ShadowStepScale.
    */

    /// <summary>The game look's light constants: the forward-shader set (Params) plus what only the deferred game pass reads.</summary>
    public struct GameLookLight
    {
        /// <summary>Same meaning as the default look's (colours to multiply); the artificial colours are the exterior set.</summary>
        public ShaderGlobalLightParams Params;
        public Vector4 ArtificialIntUp;
        public Vector4 ArtificialIntDown;
        /// <summary>xyz: the directional ambient's direction (towards the light).</summary>
        public Vector4 DirAmbDir;
        /// <summary>x: light_amb_down_wrap, y: 1 / (1 + wrap), z: light_natural_push, w: shadow filter step scale.</summary>
        public Vector4 AmbParams;
        /// <summary>The AO strength from the timecycle (SSAOPass.Power).</summary>
        public float AoPower;
        /// <summary>The «Графика» AO setting (set by the renderer).</summary>
        public AoQuality AoQuality;
    }

    public static class GameLookLighting
    {
        /// <summary>The game look's light from the timecycle (weather + modifier): tc(key) returns the current value of a key.</summary>
        /// <param name="lightDir">The sun/moon direction, towards the light.</param>
        /// <param name="lookShadowSoftness">The «Графика» shadow softness setting (0..1+).</param>
        public static GameLookLight Compute(Func<string, float> tc, Vector3 lightDir, float lookShadowSoftness)
        {
            Color4 Col(string prefix, string intensity, float mult = 1.0f)
            {
                float i = tc(prefix + intensity) * mult;
                return new Color4(tc(prefix + "col_r") * i, tc(prefix + "col_g") * i, tc(prefix + "col_b") * i, 1.0f);
            }
            var g = new GameLookLight();
            g.Params.LightDir = lightDir;
            g.Params.LightHdr = 1.0f;
            float dirmult = tc("light_dir_mult");
            g.Params.LightDirColour = new Color4(tc("light_dir_col_r") * dirmult, tc("light_dir_col_g") * dirmult, tc("light_dir_col_b") * dirmult, 1.0f);
            g.Params.LightDirAmbColour = Col("light_directional_amb_", "intensity", tc("light_directional_amb_intensity_mult"));
            g.Params.LightNaturalAmbUp = Col("light_natural_amb_up_", "intensity", tc("light_natural_amb_up_intensity_mult"));
            g.Params.LightNaturalAmbDown = Col("light_natural_amb_down_", "intensity");
            g.Params.LightArtificialAmbUp = Col("light_artificial_ext_up_", "intensity");
            g.Params.LightArtificialAmbDown = Col("light_artificial_ext_down_", "intensity");
            var ciu = Col("light_artificial_int_up_", "intensity");
            var cid = Col("light_artificial_int_down_", "intensity");
            g.ArtificialIntUp = new Vector4(ciu.Red, ciu.Green, ciu.Blue, 1.0f);
            g.ArtificialIntDown = new Vector4(cid.Red, cid.Green, cid.Blue, 1.0f);
            g.DirAmbDir = new Vector4(lightDir, 0.0f);
            float wrap = Math.Max(tc("light_amb_down_wrap"), 0.0f);
            g.AmbParams = new Vector4(wrap, 1.0f / (1.0f + wrap), tc("light_natural_push"), ShadowStepScale(tc("dir_shadow_softness"), lookShadowSoftness));
            g.AoPower = SSAOPass.Power(tc);
            g.AoQuality = AoQuality.High;
            return g;
        }

        /// <summary>The shadow filter's step scale: 1 = the default filter; dir_shadow_softness 1 at the setting 1 = 3x as wide.</summary>
        public static float ShadowStepScale(float dirShadowSoftness, float lookShadowSoftness)
        {
            return 1.0f + 2.0f * Math.Max(dirShadowSoftness, 0.0f) * Math.Max(lookShadowSoftness, 0.0f);
        }

        /// <summary>
        /// The ambient light reaching a surface (before x albedo x kd), as the game pass computes it; the HLSL in LightPS.hlsli
        /// (GameLookAmbient) mirrors this. vcR / vcG: vertex colour R (natural) and G (artificial), no AO.
        /// </summary>
        public static Vector3 Ambient(in GameLookLight g, Vector3 n, float vcR, float vcG, bool interior)
        {
            float t = Math.Max((n.Z + g.AmbParams.X) * g.AmbParams.Y, 0.0f);
            Vector3 Blend(Vector3 up, Vector3 down) { return up + (down - up) * t; }
            Vector3 V(Color4 c) { return new Vector3(c.Red, c.Green, c.Blue); }
            Vector3 W(Vector4 c) { return new Vector3(c.X, c.Y, c.Z); }
            var natural = Blend(V(g.Params.LightNaturalAmbUp), V(g.Params.LightNaturalAmbDown));
            var dirAmb = V(g.Params.LightDirAmbColour) * Math.Max(Math.Min(MathCompat.Dot(n, W(g.DirAmbDir)), 1.0f), 0.0f);
            var artif = interior ? Blend(W(g.ArtificialIntUp), W(g.ArtificialIntDown)) : Blend(V(g.Params.LightArtificialAmbUp), V(g.Params.LightArtificialAmbDown));
            float natF = vcR + g.AmbParams.Z;
            natF *= natF;
            float artF = vcG * vcG;
            return (natural + dirAmb) * natF + artif * artF;
        }
    }
}
