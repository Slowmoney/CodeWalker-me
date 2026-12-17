using CodeWalker.Rendering;
using System;
using System.Collections.Generic;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterGameLookParams()
        {
            Register("ParamsHable", T_ParamsHable);
            Register("ParamsFilmic", T_ParamsFilmic);
            Register("ParamsColour", T_ParamsColour);
            Register("ParamsFlags", T_ParamsFlags);
            Register("ParamsExposure", T_ParamsExposure);
            Register("ParamsGamma", T_ParamsGamma);
            Register("ParamsLayout", T_ParamsLayout);
        }

        //vanilla update.rpf w_extrasunny.xml, region GLOBAL, sample 6
        static Dictionary<string, float> ExtraSunny()
        {
            return new Dictionary<string, float>
            {
                { "postfx_exposure", 0.0f }, { "postfx_exposure_min", -3.5f }, { "postfx_exposure_max", 5.0f },
                { "postfx_bright_pass_thresh_width", 1.2979f }, { "postfx_bright_pass_thresh", 1.3975f }, { "postfx_intensity_bloom", 0.2f },
                { "postfx_correct_col_r", 1 }, { "postfx_correct_col_g", 1 }, { "postfx_correct_col_b", 1 }, { "postfx_correct_cutoff", 0 },
                { "postfx_shift_col_r", 1 }, { "postfx_shift_col_g", 1 }, { "postfx_shift_col_b", 1 }, { "postfx_shift_cutoff", 0.4434f },
                { "postfx_desaturation", 1.0f }, { "postfx_noise", 0 }, { "postfx_noise_size", 1 },
                { "postfx_tonemap_filmic_override_dark", 0 }, { "postfx_tonemap_filmic_exposure_dark", 1.0f },
                { "postfx_tonemap_filmic_a", 0.22f }, { "postfx_tonemap_filmic_b", 0.2996f }, { "postfx_tonemap_filmic_c", 0.1f },
                { "postfx_tonemap_filmic_d", 0.2f }, { "postfx_tonemap_filmic_e", 0.01f }, { "postfx_tonemap_filmic_f", 0.2996f }, { "postfx_tonemap_filmic_w", 4.0f },
                { "postfx_tonemap_filmic_override_bright", 0 }, { "postfx_tonemap_filmic_exposure_bright", -2.0f },
                { "postfx_tonemap_filmic_a_bright", 0.22f }, { "postfx_tonemap_filmic_b_bright", 0.2996f }, { "postfx_tonemap_filmic_c_bright", 0.1f },
                { "postfx_tonemap_filmic_d_bright", 0.2f }, { "postfx_tonemap_filmic_e_bright", 0.01f }, { "postfx_tonemap_filmic_f_bright", 0.2996f }, { "postfx_tonemap_filmic_w_bright", 4.0f },
                { "postfx_vignetting_intensity", 0 }, { "postfx_vignetting_radius", 10 }, { "postfx_vignetting_contrast", 0 },
                { "postfx_vignetting_col_r", 0 }, { "postfx_vignetting_col_g", 0 }, { "postfx_vignetting_col_b", 0 },
                { "postfx_grad_top_col_r", 1 }, { "postfx_grad_top_col_g", 1 }, { "postfx_grad_top_col_b", 1 },
                { "postfx_grad_middle_col_r", 1 }, { "postfx_grad_middle_col_g", 1 }, { "postfx_grad_middle_col_b", 1 },
                { "postfx_grad_bottom_col_r", 1 }, { "postfx_grad_bottom_col_g", 1 }, { "postfx_grad_bottom_col_b", 1 },
                { "postfx_grad_midpoint", 0.5f }, { "postfx_grad_top_middle_midpoint", 0.5f }, { "postfx_grad_middle_bottom_midpoint", 0.5f },
            };
        }

        static Func<string, float> Tc(Dictionary<string, float> d) { return k => d.TryGetValue(k, out var v) ? v : 0.0f; }

        static bool Near(float a, float b, float eps = 1e-5f) { return Math.Abs(a - b) <= eps; }

        static void T_ParamsHable()
        {
            Check("hable-zero", GameLookParams.Hable(0, 0.22f, 0.3f, 0.1f, 0.2f, 0.0f, 0.3f) == 0);
            //x=1 by hand: (0.22+0.03)+0 / (0.22+0.3)+0.06 = 0.25/0.58
            Check("hable-one", Near(GameLookParams.Hable(1, 0.22f, 0.3f, 0.1f, 0.2f, 0.0f, 0.3f), 0.25f / 0.58f));
            Check("hable-e-offset", Near(GameLookParams.Hable(0, 0.22f, 0.3f, 0.1f, 0.2f, 0.01f, 0.3f), 0.0f));
        }

        static void T_ParamsFilmic()
        {
            var tc = ExtraSunny();
            var s = new RenderLookSettings();
            //override 1: the timecycle's own curve
            tc["postfx_tonemap_filmic_override_dark"] = 1; tc["postfx_tonemap_filmic_override_bright"] = 1;
            var p = GameLookParams.Compute(Tc(tc), s, 0.0f);
            float E = 0.01f, F = 0.2996f;
            Check("filmic1-w", Near(p.Filmic1.W, E / F), p.Filmic1.W.ToString());
            float h = GameLookParams.Hable(4.0f, 0.22f, 0.2996f, 0.1f, 0.2f, 0.01f, 0.2996f);
            Check("filmic0-white", Near(p.Filmic0.Z * h, 1.0f), (p.Filmic0.Z * h).ToString());
            Check("filmic-coeffs", Near(p.Filmic0.X, 0.22f) && Near(p.Filmic0.Y, 0.2996f) && Near(p.Filmic1.X, 0.1f * 0.2996f) && Near(p.Filmic1.Y, 0.2f * 0.01f) && Near(p.Filmic1.Z, 0.2f * 0.2996f));
            //override 0: the game's visualsettings.dat curve (dark E = 0 at exposure >= 3, bright E = 0.01 at <= -0.5)
            tc["postfx_tonemap_filmic_override_dark"] = 0; tc["postfx_tonemap_filmic_override_bright"] = 0;
            var dark = GameLookParams.Compute(Tc(tc), s, 5.0f);
            var bright = GameLookParams.Compute(Tc(tc), s, -3.0f);
            Check("filmic-vs-dark", Near(dark.Filmic1.W, 0.0f) && Near(dark.Filmic0.Y, 0.3f), dark.Filmic1.W.ToString());
            Check("filmic-vs-bright", Near(bright.Filmic1.W, 0.01f / 0.3f), bright.Filmic1.W.ToString());
        }

        static void T_ParamsColour()
        {
            var tc = ExtraSunny();
            tc["postfx_desaturation"] = 0.62f;
            tc["postfx_correct_col_r"] = 0.9f; tc["postfx_correct_cutoff"] = 0.3f;
            tc["postfx_shift_col_b"] = 1.1f;
            tc["postfx_intensity_bloom"] = 0.35f;
            tc["postfx_vignetting_intensity"] = 0.4f; tc["postfx_vignetting_contrast"] = 0.5f; tc["postfx_vignetting_col_g"] = 0.2f;
            var p = GameLookParams.Compute(Tc(tc), new RenderLookSettings(), 0.0f);
            Check("desat", Near(p.Misc.X, 0.62f));
            Check("correct", Near(p.ColorCorrectHighLum.X, 0.9f) && Near(p.ColorCorrectHighLum.W, 0.3f));
            Check("shift", Near(p.ColorShiftLowLum.Z, 1.1f) && Near(p.ColorShiftLowLum.W, 0.4434f));
            Check("bloom", Near(p.BloomParams.X, 1.3975f) && Near(p.BloomParams.Y, 0.35f) && Near(p.BloomParams.Z, 1.2979f));
            Check("vignette", Near(p.VignettingParams.X, 0.6f) && Near(p.VignettingParams.Y, 10) && Near(p.VignettingParams.Z, 1.5f) && Near(p.VignettingColor.Y, 0.2f));
        }

        static void T_ParamsFlags()
        {
            var tc = ExtraSunny();
            var s = new RenderLookSettings();
            var p = GameLookParams.Compute(Tc(tc), s, 0.0f);
            Check("flags-vanilla-none", p.Misc.W == 0, p.Misc.W.ToString()); //no vignette, white gradient, no noise
            tc["postfx_vignetting_intensity"] = 0.3f; tc["postfx_grad_top_col_r"] = 0.8f; tc["postfx_noise"] = 0.1f;
            p = GameLookParams.Compute(Tc(tc), s, 0.0f);
            Check("flags-all", p.Misc.W == 7, p.Misc.W.ToString());
            //every Composite variant of postfx.fxc has the vignette and a Noise twin; Post FX quality picks DOF / motion blur / bloom
            //quality, so Normal keeps the same flags
            string err; s.TrySet("postfx", "normal", out err);
            var pn = GameLookParams.Compute(Tc(tc), s, 0.0f);
            Check("flags-normal-same", pn.Misc.W == 7, pn.Misc.W.ToString());
            Check("postfx-quality-in-bloom-w", pn.BloomParams.W == (float)PostFxQuality.Normal && p.BloomParams.W == (float)PostFxQuality.Ultra);
        }

        static void T_ParamsExposure()
        {
            //visualsettings.dat: EV = -106.2 * lum^0.007 + 104.7, + postfx_exposure, clamped to [min, max]
            Check("ev-lum1", Near(GameLookParams.ExposureEV(1.0f, 0, -3.5f, 5), -1.5f, 1e-3f), GameLookParams.ExposureEV(1.0f, 0, -3.5f, 5).ToString());
            float ev01 = -106.2f * (float)Math.Pow(0.1, 0.007) + 104.7f;
            Check("ev-lum01", Near(GameLookParams.ExposureEV(0.1f, 0, -3.5f, 5), ev01, 1e-3f));
            Check("ev-push", Near(GameLookParams.ExposureEV(1.0f, 0.5f, -3.5f, 5), -1.0f, 1e-3f));
            Check("ev-clamp", GameLookParams.ExposureEV(1e-9f, 0, -3.5f, 5) <= 5 && GameLookParams.ExposureEV(1e9f, 0, -3.5f, 5) >= -3.5f);
            var p = GameLookParams.Compute(Tc(ExtraSunny()), new RenderLookSettings(), 1.25f);
            Check("ev-into-misc", Near(p.Misc.Z, 1.25f) && Near(p.ExposureParams.X, -3.5f) && Near(p.ExposureParams.Y, 5) && Near(p.ExposureParams.Z, 0));
        }

        static void T_ParamsGamma()
        {
            var s = new RenderLookSettings();
            string err;
            Check("gamma-default", Near(GameLookParams.Compute(Tc(ExtraSunny()), s, 0).Misc.Y, 1 / 2.2f));
            s.TrySet("brightness", "0", out err);
            Check("gamma-dark", Near(GameLookParams.Compute(Tc(ExtraSunny()), s, 0).Misc.Y, 1 / 2.6f));
            s.TrySet("brightness", "1", out err);
            Check("gamma-bright", Near(GameLookParams.Compute(Tc(ExtraSunny()), s, 0).Misc.Y, 1 / 1.8f));
        }

        static void T_ParamsLayout()
        {
            int size = System.Runtime.InteropServices.Marshal.SizeOf<GameLookPSVars>();
            Check("layout-size", size == 14 * 16, size.ToString());
            Check("layout-misc", System.Runtime.InteropServices.Marshal.OffsetOf<GameLookPSVars>("Misc").ToInt32() == 12 * 16);
        }
    }
}
