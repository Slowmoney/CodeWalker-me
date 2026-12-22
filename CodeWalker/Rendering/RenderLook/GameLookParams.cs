using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Runtime.InteropServices;

namespace CodeWalker.Rendering
{
    /*
     What the game does, read from H:/modding/gta-shaders/common/win32_40_final/postfx.fxc_* (cb5 = postfx_cbuffer):

     VS_PassthroughComposite: o1.z = AdapLumSampler.x (the adapted exposure multiplier, already 2^EV), o1.w = 1 / o1.z.
     PS_CalculateExposure (ExposureParams0..3 = cb5[71..74]): EV = P0.x * lum^P0.y + P0.z + P0.w, clamped to [P1.x, P1.y],
       then stepped towards the previous value (adaptation); the composite gets exp2(EV). visualsettings.dat (update.rpf):
       Exposure.curve.scale -106.2, power 0.007, offset 104.7; the timecycle gives postfx_exposure (push), _min, _max.
     PS_Composite (the base variant), in order:
       1. scene (HDRSampler) x cb2[13].w, lerped with the DOF/motion blur texture (not done here)
       2. + bloom x (1/exposure) x BloomParams.y x 0.25 (the bloom texture holds exposed values; here it is unexposed, so no 1/exposure)
       3. vignette: v = sat(sat(pow(1 - |uv-0.5|^2, VP.y) + VP.x) * VP.z), colour x lerp(VignettingColor, 1, v)
       4. min 65504, x exposure, max 0
       5. Hable: (x(Ax+CB)+DE) / (x(Ax+B)+DF) - E/F, then sat(. x Filmic0.z); Filmic0 = (A, B, white scale), Filmic1 = (CB, DE, DF, E/F)
       6. lum = dot(c, 0.2125 0.7154 0.0721); c = lerp(lum, c, Desaturate)
       7. tint = lerp(ColorShiftLowLum.rgb, ColorCorrectHighLum.rgb, sat(lum / ColorShiftLowLum.w)); k = sat((lum - (1-CCHL.w)) / max(CCHL.w, 0.01));
          c = sat(lerp(c x tint, c, k))
       8. pow(c, Gamma), min 1; alpha = luma 0.299 0.587 0.114
     Variants: every Composite* has steps 1-8 (so the vignette is always there). *Noise adds film grain (NoiseParams: tex at uv x
       NoiseParams.w x (1.6, 0.9) + NoiseParams.xy, (a - 0.5) x NoiseParams.z added); *ExtraFX adds lens distortion, scanlines and
       noise; *HighDOF / *MB / *HH are depth of field, motion blur and heat haze. So the Post FX setting (Normal..Ultra) picks DOF,
       motion blur and bloom quality, not the colour steps: here it only rides along in BloomParams.w for the bloom pass.
     PS_GradientFilter is a separate full screen pass (top / middle / bottom colours by screen height, packed in the .w of
       cb5[51..55]); how the CPU packs the timecycle midpoints into those .w is not in the shaders, so GradMidpoints is our own
       3-stop gradient (approximation).
     Gamma: no timecycle key; it comes from the brightness slider. How the slider maps to Gamma isn't in the shaders either:
       approximation, Gamma = 1/2.2 at 0.5, the exponent's denominator linear from 2.6 (0) to 1.8 (1).
     Filmic curve: the timecycle has a dark and a bright set with their exposures and override_dark / override_bright;
       visualsettings.dat has the game's own sets (dark A .22 B .3 C .1 D .2 E 0 F .3 W 4 at exposure 3; bright the same with
       E .01 at exposure -0.5). Approximation: override (0..1) blends from the visualsettings set to the timecycle set, then the
       two sets blend by t = sat((EV - darkEV) / (brightEV - darkEV)).
    */

    /// <summary>The game look's final pass constants (cbuffer GameLookVars, b1 in GameLookFinalPS). 16-byte rows, same order as the cbuffer.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct GameLookPSVars
    {
        public Vector4 Filmic0;             //A, B, white scale (1/Hable(W)), 0
        public Vector4 Filmic1;             //C*B, D*E, D*F, E/F
        public Vector4 BloomParams;         //x bright pass threshold, y bloom intensity, z threshold width, w Post FX quality (PostFxQuality)
        public Vector4 VignettingParams;    //x 1 - intensity, y radius (power), z 1 + contrast
        public Vector4 VignettingColor;
        public Vector4 ColorCorrectHighLum; //rgb correct colour, w correct cutoff
        public Vector4 ColorShiftLowLum;    //rgb shift colour, w shift cutoff
        public Vector4 GradTop;
        public Vector4 GradMiddle;
        public Vector4 GradBottom;
        public Vector4 GradMidpoints;       //x top-middle, y middle, z middle-bottom
        public Vector4 NoiseParams;         //x amount, y size, z time
        public Vector4 Misc;                //x Desaturate, y Gamma, z exposure EV, w flags: 1 vignette, 2 gradient, 4 noise
        public Vector4 ExposureParams;      //x min EV, y max EV, z push (postfx_exposure)
    }

    /// <summary>
    /// The game look's fog constants (cbuffer GameLookFogVars, b3 in the light shaders), laid out like the game's
    /// globalFogParams[5] + globalFogColor/E/N/Moon (postfx.fxc PS_DepthEffects). See ComputeFog.
    /// </summary>
    public struct GameLookFogVars
    {
        public Vector4 FogParams0; //x: fog_start
        public Vector4 FogParams1; //x: -haze density, y: fog_haze_alpha, z: near-to-far colour rate, w: -fog density at the camera's height
        public Vector4 FogParams2; //x: fog_haze_start, y: fog_alpha, z: height falloff
        public Vector4 FogMoon; //xyz: towards the moon, w: fog_moon_lighting_calc_pow
        public Vector4 FogSun; //xyz: towards the sun, w: fog_sun_lighting_calc_pow
        public Vector4 FogColour; //rgb: fog_col * fog_hdr (towards the sun), w: haze r
        public Vector4 FogColourE; //rgb: fog_east_col * fog_hdr (away from the sun), w: haze g
        public Vector4 FogColourN; //rgb: fog_near_col * fog_hdr (close by), w: haze b
        public Vector4 FogColourMoon; //rgb: fog_moon_col * fog_hdr (towards the moon)
    }

    public static class GameLookParams
    {
        /*
         Fog: the game blends a full-screen fog over the lit scene (postfx.fxc PS_DepthEffects, the branch without fog rays), per pixel,
         v = pixel - camera (world axes), d = |v|:
           ds    = max(d - start, 0);  k = ds / d * v.z;  y = k * falloff
           h     = |k| > 0.01 ? (1 - e^-y) / y : 1                       (exponential height fog integrated along the ray)
           a     = (1 - min(e^min(h * ds * P1.w, 1), 1)) * fog_alpha       (P1.w < 0)
           hz    = (1 - a) * haze_alpha;  haze = 1 - e^(max(ds - haze_start, 0) * P1.x)
           alpha = sat(hz * haze + a)
           col   = lerp(near, lerp(lerp(east, moon, sat(v.moon)^moonpow), fogcol, sat(v.sun)^sunpow), 1 - e^(-ds * P1.z))
           col   = lerp(col, hazecol, hz);   scene = lerp(scene, col, alpha)
         The CPU side that turns the timecycle keys into these constants is not available; the unit scales below are a reconstruction
         (to be checked against the game's own screenshots): density and haze density per 10 km, falloff per km, and the density taken
         at the camera's height over fog_base_height (the shader's integral is relative to the camera).
        */
        public const float FogDensityScale = 1.0f / 10000.0f;
        public const float FogHazeDensityScale = 1.0f / 10000.0f;
        public const float FogFalloffScale = 1.0f / 1000.0f;
        public const float FogNearFarRate = 1.0f / 500.0f;

        /// <summary>The game look's fog from the timecycle (tc), the sun and moon directions (towards them) and the camera's height.</summary>
        public static GameLookFogVars ComputeFog(Func<string, float> tc, Vector3 sunDir, Vector3 moonDir, float cameraZ)
        {
            var f = new GameLookFogVars();
            float falloff = Math.Max(tc("fog_falloff"), 0.0f) * FogFalloffScale;
            float density = Math.Max(tc("fog_density"), 0.0f) * FogDensityScale;
            float camh = cameraZ - tc("fog_base_height");
            density *= (float)Math.Exp(-falloff * camh);
            float haze = Math.Max(tc("fog_haze_density"), 0.0f) * FogHazeDensityScale;
            f.FogParams0 = new Vector4(Math.Max(tc("fog_start"), 0.0f), 0, 0, 0);
            f.FogParams1 = new Vector4(-haze, tc("fog_haze_alpha"), FogNearFarRate, -density);
            f.FogParams2 = new Vector4(Math.Max(tc("fog_haze_start"), 0.0f), tc("fog_alpha"), falloff, 0);
            f.FogMoon = new Vector4(moonDir, tc("fog_moon_lighting_calc_pow"));
            f.FogSun = new Vector4(sunDir, tc("fog_sun_lighting_calc_pow"));
            float hdr = tc("fog_hdr");
            float hhdr = tc("fog_haze_hdr");
            Vector3 Col(string p) { return new Vector3(tc(p + "_r"), tc(p + "_g"), tc(p + "_b")) * hdr; }
            f.FogColour = new Vector4(Col("fog_col"), tc("fog_haze_col_r") * hhdr);
            f.FogColourE = new Vector4(Col("fog_east_col"), tc("fog_haze_col_g") * hhdr);
            f.FogColourN = new Vector4(Col("fog_near_col"), tc("fog_haze_col_b") * hhdr);
            f.FogColourMoon = new Vector4(Col("fog_moon_col"), 0);
            return f;
        }

        public const float FlagVignette = 1, FlagGradient = 2, FlagNoise = 4;

        //visualsettings.dat (update.rpf/common/data)
        public const float ExposureCurveScale = -106.2f, ExposureCurvePower = 0.007f, ExposureCurveOffset = 104.7f;
        private static readonly float[] VsDark = { 0.22f, 0.3f, 0.10f, 0.2f, 0.0f, 0.3f, 4.0f };
        private static readonly float[] VsBright = { 0.22f, 0.3f, 0.10f, 0.2f, 0.01f, 0.3f, 4.0f };
        private const float VsDarkExposure = 3.0f, VsBrightExposure = -0.5f;

        public static float Hable(float x, float A, float B, float C, float D, float E, float F)
        {
            return (x * (A * x + C * B) + D * E) / (x * (A * x + B) + D * F) - E / F;
        }

        /// <summary>The game's exposure curve: EV for an average scene luminance, plus the timecycle push, clamped.</summary>
        public static float ExposureEV(float luminance, float push, float min, float max)
        {
            float lum = Math.Max(luminance, 1e-6f);
            float ev = ExposureCurveScale * (float)Math.Pow(lum, ExposureCurvePower) + ExposureCurveOffset + push;
            return Math.Max(min, Math.Min(max, ev));
        }

        /// <summary>The final pass constants from the timecycle (tc = weather.GetLookValue) and the graphics settings.</summary>
        public static GameLookPSVars Compute(Func<string, float> tc, RenderLookSettings s, float currentExposureEV)
        {
            var p = new GameLookPSVars();

            //filmic
            string[] keys = { "a", "b", "c", "d", "e", "f", "w" };
            float od = Saturate(tc("postfx_tonemap_filmic_override_dark"));
            float ob = Saturate(tc("postfx_tonemap_filmic_override_bright"));
            float evDark = Lerp(VsDarkExposure, tc("postfx_tonemap_filmic_exposure_dark"), od);
            float evBright = Lerp(VsBrightExposure, tc("postfx_tonemap_filmic_exposure_bright"), ob);
            float t = (evBright != evDark) ? Saturate((currentExposureEV - evDark) / (evBright - evDark)) : 0.0f;
            var c = new float[7];
            for (int i = 0; i < 7; i++)
            {
                float dark = Lerp(VsDark[i], tc("postfx_tonemap_filmic_" + keys[i]), od);
                float bright = Lerp(VsBright[i], tc("postfx_tonemap_filmic_" + keys[i] + "_bright"), ob);
                c[i] = Lerp(dark, bright, t);
            }
            float A = c[0], B = c[1], C = c[2], D = c[3], E = c[4], F = Math.Max(c[5], 1e-4f), W = c[6];
            float white = Hable(W, A, B, C, D, E, F);
            p.Filmic0 = new Vector4(A, B, (white > 1e-6f) ? 1.0f / white : 1.0f, 0);
            p.Filmic1 = new Vector4(C * B, D * E, D * F, E / F);

            p.BloomParams = new Vector4(tc("postfx_bright_pass_thresh"), tc("postfx_intensity_bloom"), tc("postfx_bright_pass_thresh_width"), (float)s.PostFx);

            float vint = tc("postfx_vignetting_intensity");
            p.VignettingParams = new Vector4(1.0f - vint, tc("postfx_vignetting_radius"), 1.0f + tc("postfx_vignetting_contrast"), 0);
            p.VignettingColor = new Vector4(tc("postfx_vignetting_col_r"), tc("postfx_vignetting_col_g"), tc("postfx_vignetting_col_b"), 1);

            p.ColorCorrectHighLum = new Vector4(tc("postfx_correct_col_r"), tc("postfx_correct_col_g"), tc("postfx_correct_col_b"), tc("postfx_correct_cutoff"));
            p.ColorShiftLowLum = new Vector4(tc("postfx_shift_col_r"), tc("postfx_shift_col_g"), tc("postfx_shift_col_b"), tc("postfx_shift_cutoff"));

            p.GradTop = Rgb(tc, "postfx_grad_top_col_");
            p.GradMiddle = Rgb(tc, "postfx_grad_middle_col_");
            p.GradBottom = Rgb(tc, "postfx_grad_bottom_col_");
            p.GradMidpoints = new Vector4(tc("postfx_grad_top_middle_midpoint"), tc("postfx_grad_midpoint"), tc("postfx_grad_middle_bottom_midpoint"), 0);

            float noise = tc("postfx_noise");
            p.NoiseParams = new Vector4(noise, tc("postfx_noise_size"), 0, 0);

            float flags = 0;
            if (vint > 0) flags += FlagVignette;
            if (!IsWhite(p.GradTop) || !IsWhite(p.GradMiddle) || !IsWhite(p.GradBottom)) flags += FlagGradient;
            if (noise > 0) flags += FlagNoise;

            p.Misc = new Vector4(tc("postfx_desaturation"), BrightnessToGamma(s.Brightness), currentExposureEV, flags);
            p.ExposureParams = new Vector4(tc("postfx_exposure_min"), tc("postfx_exposure_max"), tc("postfx_exposure"), 0);
            return p;
        }

        /// <summary>Approximation (see the header): 0.5 → 1/2.2, 0 → 1/2.6, 1 → 1/1.8.</summary>
        public static float BrightnessToGamma(float brightness)
        {
            float b = Saturate(brightness);
            return 1.0f / Lerp(2.6f, 1.8f, b);
        }

        private static Vector4 Rgb(Func<string, float> tc, string prefix)
        {
            return new Vector4(tc(prefix + "r"), tc(prefix + "g"), tc(prefix + "b"), 1);
        }
        private static bool IsWhite(Vector4 v)
        {
            return (Math.Abs(v.X - 1) < 1e-4f) && (Math.Abs(v.Y - 1) < 1e-4f) && (Math.Abs(v.Z - 1) < 1e-4f);
        }
        private static float Lerp(float a, float b, float t) { return a + (b - a) * t; }
        private static float Saturate(float v) { return (v < 0) ? 0 : (v > 1) ? 1 : v; }
    }
}
