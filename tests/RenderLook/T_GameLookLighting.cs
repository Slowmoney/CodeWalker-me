using CodeWalker.Rendering;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterGameLookLighting()
        {
            Register("LightSun", T_LightSun);
            Register("LightArtificialSets", T_LightArtificialSets);
            Register("LightNaturalBlend", T_LightNaturalBlend);
            Register("LightDirAmbOnce", T_LightDirAmbOnce);
            Register("LightVertexFactors", T_LightVertexFactors);
            Register("LightShadowStep", T_LightShadowStep);
        }

        //w_extrasunny GLOBAL, between samples 10:00 and 13:00, rounded
        static Dictionary<string, float> NoonLight()
        {
            return new Dictionary<string, float>
            {
                { "light_dir_col_r", 1.0f }, { "light_dir_col_g", 0.9f }, { "light_dir_col_b", 0.7f }, { "light_dir_mult", 40.0f },
                { "light_directional_amb_col_r", 1.0f }, { "light_directional_amb_col_g", 0.9f }, { "light_directional_amb_col_b", 0.7f },
                { "light_directional_amb_intensity", 2.0f }, { "light_directional_amb_intensity_mult", 1.0f }, { "light_directional_amb_bounce_enabled", 1.0f },
                { "light_amb_down_wrap", 0.3f },
                { "light_natural_amb_down_col_r", 0.4f }, { "light_natural_amb_down_col_g", 0.7f }, { "light_natural_amb_down_col_b", 0.95f }, { "light_natural_amb_down_intensity", 4.0f },
                { "light_natural_amb_up_col_r", 0.98f }, { "light_natural_amb_up_col_g", 0.85f }, { "light_natural_amb_up_col_b", 0.58f }, { "light_natural_amb_up_intensity", 3.0f },
                { "light_natural_amb_up_intensity_mult", 1.0f }, { "light_natural_push", 0.0f },
                { "light_artificial_int_down_col_r", 1 }, { "light_artificial_int_down_col_g", 1 }, { "light_artificial_int_down_col_b", 1 }, { "light_artificial_int_down_intensity", 0.5f },
                { "light_artificial_int_up_col_r", 1 }, { "light_artificial_int_up_col_g", 1 }, { "light_artificial_int_up_col_b", 1 }, { "light_artificial_int_up_intensity", 0.25f },
                { "light_artificial_ext_down_col_r", 1 }, { "light_artificial_ext_down_col_g", 0.2328f }, { "light_artificial_ext_down_col_b", 0.0021f }, { "light_artificial_ext_down_intensity", 0.1f },
                { "light_artificial_ext_up_col_r", 1 }, { "light_artificial_ext_up_col_g", 0.2328f }, { "light_artificial_ext_up_col_b", 0.0063f }, { "light_artificial_ext_up_intensity", 0.2f },
                { "dir_shadow_softness", 0.0f },
            };
        }

        static bool NearV(Vector3 a, Vector3 b, float eps = 1e-5f) { return Near(a.X, b.X, eps) && Near(a.Y, b.Y, eps) && Near(a.Z, b.Z, eps); }
        static Vector3 Rgb(Color4 c) { return new Vector3(c.Red, c.Green, c.Blue); }
        static Vector3 Rgb(Vector4 c) { return new Vector3(c.X, c.Y, c.Z); }

        static void T_LightSun()
        {
            var d = NoonLight();
            var g = GameLookLighting.Compute(Tc(d), Vector3.UnitZ, 1.0f);
            Check("sun-col-x-mult", NearV(Rgb(g.Params.LightDirColour), new Vector3(40.0f, 36.0f, 28.0f), 1e-4f), Rgb(g.Params.LightDirColour).ToString());
            Check("sun-dir-kept", NearV(g.Params.LightDir, Vector3.UnitZ));
            d["light_dir_mult"] = 0.0f;
            g = GameLookLighting.Compute(Tc(d), Vector3.UnitZ, 1.0f);
            Check("sun-mult-zero", Rgb(g.Params.LightDirColour) == Vector3.Zero, Rgb(g.Params.LightDirColour).ToString());
        }

        static void T_LightArtificialSets()
        {
            var d = NoonLight();
            var g = GameLookLighting.Compute(Tc(d), Vector3.UnitZ, 1.0f);
            //outside: the _ext_ set (also what the forward shaders get), inside: the _int_ set
            Check("art-ext-up", NearV(Rgb(g.Params.LightArtificialAmbUp), new Vector3(0.2f, 0.2328f * 0.2f, 0.0063f * 0.2f)), Rgb(g.Params.LightArtificialAmbUp).ToString());
            Check("art-ext-down", NearV(Rgb(g.Params.LightArtificialAmbDown), new Vector3(0.1f, 0.02328f, 0.00021f)));
            Check("art-int-up", NearV(Rgb(g.ArtificialIntUp), new Vector3(0.25f)), Rgb(g.ArtificialIntUp).ToString());
            Check("art-int-down", NearV(Rgb(g.ArtificialIntDown), new Vector3(0.5f)));
            //a floor (normal up) lit only by the artificial ambient (vertex R 0, G 1)
            var n = Vector3.UnitZ;
            Check("art-ambient-ext", NearV(GameLookLighting.Ambient(g, n, 0, 1, false), new Vector3(0.1f, 0.02328f, 0.00021f)), GameLookLighting.Ambient(g, n, 0, 1, false).ToString());
            Check("art-ambient-int", NearV(GameLookLighting.Ambient(g, n, 0, 1, true), new Vector3(0.5f)), GameLookLighting.Ambient(g, n, 0, 1, true).ToString());
        }

        static void T_LightNaturalBlend()
        {
            var d = NoonLight();
            d["light_directional_amb_intensity"] = 0; //natural only
            var g = GameLookLighting.Compute(Tc(d), Vector3.UnitZ, 1.0f);
            var down = new Vector3(0.4f, 0.7f, 0.95f) * 4.0f;
            var up = new Vector3(0.98f, 0.85f, 0.58f) * 3.0f;
            Check("nat-floor-down", NearV(GameLookLighting.Ambient(g, Vector3.UnitZ, 1, 0, false), down, 1e-4f), GameLookLighting.Ambient(g, Vector3.UnitZ, 1, 0, false).ToString());
            Check("nat-ceiling-up", NearV(GameLookLighting.Ambient(g, -Vector3.UnitZ, 1, 0, false), up, 1e-4f));
            //the down light wraps past the horizon to n.z = -wrap
            Check("nat-wrap-edge", NearV(GameLookLighting.Ambient(g, new Vector3(0.9539392f, 0, -0.3f), 1, 0, false), up, 1e-4f));
            var t = 0.3f / 1.3f; //a wall: (0 + wrap) / (1 + wrap)
            Check("nat-wall", NearV(GameLookLighting.Ambient(g, Vector3.UnitX, 1, 0, false), up + (down - up) * t, 1e-4f), GameLookLighting.Ambient(g, Vector3.UnitX, 1, 0, false).ToString());
        }

        static void T_LightDirAmbOnce()
        {
            var d = NoonLight();
            var sun = MathCompat.Normalize(new Vector3(1, 0, 1));
            var g = GameLookLighting.Compute(Tc(d), sun, 1.0f);
            var diramb = new Vector3(1.0f, 0.9f, 0.7f) * 2.0f;
            Check("diramb-flat-for-forward", NearV(Rgb(g.Params.LightDirAmbColour), diramb, 1e-4f), Rgb(g.Params.LightDirAmbColour).ToString());
            Check("diramb-dir", NearV(Rgb(g.DirAmbDir), sun));
            d["light_directional_amb_intensity"] = 0;
            var g0 = GameLookLighting.Compute(Tc(d), sun, 1.0f);
            //facing the sun: natural + the whole directional ambient, once
            var a = GameLookLighting.Ambient(g, sun, 1, 0, false) - GameLookLighting.Ambient(g0, sun, 1, 0, false);
            Check("diramb-facing", NearV(a, diramb, 1e-4f), a.ToString());
            //facing away: none of it
            var b = GameLookLighting.Ambient(g, -sun, 1, 0, false) - GameLookLighting.Ambient(g0, -sun, 1, 0, false);
            Check("diramb-away", NearV(b, Vector3.Zero, 1e-4f), b.ToString());
            //it rides on the natural factor (vertex R): R 0 = no directional ambient
            Check("diramb-natural-factor", NearV(GameLookLighting.Ambient(g, sun, 0, 0, false), Vector3.Zero));
        }

        static void T_LightVertexFactors()
        {
            var d = NoonLight();
            var g = GameLookLighting.Compute(Tc(d), Vector3.UnitZ, 1.0f);
            var full = GameLookLighting.Ambient(g, Vector3.UnitZ, 1, 0, true);
            var half = GameLookLighting.Ambient(g, Vector3.UnitZ, 0.5f, 0, true);
            //the game stores sqrt(x/2) in the G-buffer and decodes ((g)^2*2)^2: the vertex colour counts squared
            Check("vc-squared", NearV(half, full * 0.25f, 1e-4f), half.ToString() + " " + full.ToString());
            d["light_natural_push"] = 0.2f;
            g = GameLookLighting.Compute(Tc(d), Vector3.UnitZ, 1.0f);
            var pushed = GameLookLighting.Ambient(g, Vector3.UnitZ, 0, 0, true);
            Check("vc-push", NearV(pushed, full * 0.04f, 1e-4f), pushed.ToString());
        }

        static void T_LightShadowStep()
        {
            Check("shadow-step-hard", Near(GameLookLighting.ShadowStepScale(0, 1), 1));
            Check("shadow-step-soft", Near(GameLookLighting.ShadowStepScale(1, 1), 3));
            Check("shadow-step-setting", Near(GameLookLighting.ShadowStepScale(1, 0.5f), 2));
            Check("shadow-step-off", Near(GameLookLighting.ShadowStepScale(1, 0), 1));
            var d = NoonLight();
            d["dir_shadow_softness"] = 0.5f;
            var g = GameLookLighting.Compute(Tc(d), Vector3.UnitZ, 1.0f);
            Check("shadow-step-in-params", Near(g.AmbParams.W, 2), g.AmbParams.W.ToString());
        }
    }
}
