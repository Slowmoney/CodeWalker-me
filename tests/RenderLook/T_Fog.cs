using CodeWalker.Rendering;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterFog()
        {
            Register("FogZeroDensity", T_FogZeroDensity);
            Register("FogStart", T_FogStart);
            Register("FogMonotonic", T_FogMonotonic);
            Register("FogColours", T_FogColours);
            Register("FogLayout", T_FogLayout);
        }

        //w_extrasunny GLOBAL 13:00
        static Dictionary<string, float> NoonFog()
        {
            return new Dictionary<string, float>
            {
                { "fog_start", 0 }, { "fog_density", 5 }, { "fog_falloff", 7 }, { "fog_base_height", 0 }, { "fog_alpha", 1 }, { "fog_hdr", 24 },
                { "fog_col_r", 0.9097f }, { "fog_col_g", 0.8726f }, { "fog_col_b", 0.7173f },
                { "fog_east_col_r", 0.2664f }, { "fog_east_col_g", 0.4114f }, { "fog_east_col_b", 0.6768f },
                { "fog_near_col_r", 0.5635f }, { "fog_near_col_g", 0.7554f }, { "fog_near_col_b", 1.0f },
                { "fog_moon_col_r", 0.4070f }, { "fog_moon_col_g", 0.5635f }, { "fog_moon_col_b", 0.8394f },
                { "fog_sun_lighting_calc_pow", 8 }, { "fog_moon_lighting_calc_pow", 18 },
                { "fog_haze_col_r", 0.0165f }, { "fog_haze_col_g", 0.0555f }, { "fog_haze_col_b", 0.1587f },
                { "fog_haze_density", 6 }, { "fog_haze_alpha", 1 }, { "fog_haze_hdr", 30 }, { "fog_haze_start", 500 },
            };
        }

        static Vector3 Sun45 => MathCompat.Normalize(new Vector3(1, 0, 1));
        static Vector3 MoonDown => -Vector3.UnitZ;

        static void T_FogZeroDensity()
        {
            var d = NoonFog();
            d["fog_density"] = 0;
            d["fog_haze_density"] = 0; //the haze is a separate key with its own density
            var v = GameLookParams.ComputeFog(Tc(d), Sun45, MoonDown, 50.0f);
            bool ok = true;
            foreach (var dist in new[] { 1.0f, 100.0f, 1000.0f, 10000.0f, 50000.0f })
            {
                ok &= GameLookReference.Fog(new Vector3(dist, 0, -20), v).W == 0;
                ok &= GameLookReference.Fog(new Vector3(0, dist, 30), v).W == 0;
            }
            Check("fog-zero-density", ok);
        }

        static void T_FogStart()
        {
            var d = NoonFog();
            d["fog_start"] = 300;
            var v = GameLookParams.ComputeFog(Tc(d), Sun45, MoonDown, 50.0f);
            Check("fog-before-start", GameLookReference.Fog(new Vector3(250, 0, 0), v).W == 0, GameLookReference.Fog(new Vector3(250, 0, 0), v).W.ToString());
            Check("fog-after-start", GameLookReference.Fog(new Vector3(2000, 0, 0), v).W > 0);
        }

        static void T_FogMonotonic()
        {
            var v = GameLookParams.ComputeFog(Tc(NoonFog()), Sun45, MoonDown, 50.0f);
            foreach (var dir in new[] { new Vector3(1, 0, 0), MathCompat.Normalize(new Vector3(0, 1, -0.05f)), MathCompat.Normalize(new Vector3(-1, 1, 0.2f)) })
            {
                float last = -1;
                bool ok = true;
                for (float dist = 0; dist <= 20000; dist += 50)
                {
                    float a = GameLookReference.Fog(dir * dist, v).W;
                    ok &= (a >= last - 1e-6f) && (a >= 0) && (a <= 1);
                    last = Math.Max(last, a);
                }
                Check("fog-monotonic " + dir.ToString(), ok && (last > 0.3f), last.ToString());
            }
            //denser below the camera than above it, at the same distance
            float down = GameLookReference.Fog(MathCompat.Normalize(new Vector3(1, 0, -0.04f)) * 1500, v).W;
            float up = GameLookReference.Fog(MathCompat.Normalize(new Vector3(1, 0, 0.3f)) * 1500, v).W;
            Check("fog-height", down > up, down + " " + up);
        }

        static void T_FogColours()
        {
            var v = GameLookParams.ComputeFog(Tc(NoonFog()), Sun45, MoonDown, 50.0f);
            Check("fog-col-sun", NearV(Rgb(v.FogColour), new Vector3(0.9097f, 0.8726f, 0.7173f) * 24, 1e-3f), Rgb(v.FogColour).ToString());
            Check("fog-col-haze", Near(v.FogColour.W, 0.0165f * 30, 1e-4f) && Near(v.FogColourE.W, 0.0555f * 30, 1e-4f) && Near(v.FogColourN.W, 0.1587f * 30, 1e-4f));
            Check("fog-sun-dir", NearV(Rgb(v.FogSun), Sun45) && Near(v.FogSun.W, 8));
            //looking far into a low sun the colour goes to fog_col, far away from it to fog_east_col
            //(haze_alpha 0: the game mixes the haze colour in by haze_alpha, whatever the haze density)
            var d = NoonFog();
            d["fog_haze_alpha"] = 0;
            v = GameLookParams.ComputeFog(Tc(d), Vector3.UnitX, MoonDown, 50.0f);
            var tosun = GameLookReference.Fog(Vector3.UnitX * 100000, v);
            var away = GameLookReference.Fog(new Vector3(-1, 0, 0) * 100000, v);
            Check("fog-towards-sun", NearV(Rgb(tosun), Rgb(v.FogColour), 1e-2f), Rgb(tosun).ToString());
            Check("fog-away", NearV(Rgb(away), Rgb(v.FogColourE), 1e-2f), Rgb(away).ToString());
            //close by: the near colour
            var near = GameLookReference.Fog(new Vector3(-1, 0, 0) * 0.5f, v);
            Check("fog-near-col", NearV(Rgb(near), Rgb(v.FogColourN), 1e-2f), Rgb(near).ToString());
        }

        static void T_FogLayout()
        {
            Check("fog-vars-size", System.Runtime.InteropServices.Marshal.SizeOf<GameLookFogVars>() == 9 * 16, System.Runtime.InteropServices.Marshal.SizeOf<GameLookFogVars>().ToString());
        }
    }
}
