using System.Numerics;
using CodeWalker.Mathematics;
using System;

namespace CodeWalker.Rendering
{
    /// <summary>
    /// The pixel formula of GameLookFinalPS in C#, step for step, so the GPU pass can be checked against it.
    /// Keep the two in step. Noise is left out (the shader's grain is random by design; tests run with noise off).
    /// </summary>
    public static class GameLookReference
    {
        /// <param name="hdr">scene colour (linear, unexposed)</param>
        /// <param name="bloom">bloom texture value (exposed, like the game's)</param>
        /// <param name="exposure">exposure multiplier, 2^EV</param>
        public static Vector3 Pixel(Vector3 hdr, Vector3 bloom, Vector2 uv, float exposure, GameLookPSVars v)
        {
            //bloom: the texture holds exposed values, the whole sum is exposed below
            var c = hdr + bloom * (1.0f / exposure) * v.BloomParams.Y * 0.25f;

            //vignette
            float dx = uv.X - 0.5f, dy = uv.Y - 0.5f;
            float vg = Sat(Sat(Pow(1.0f - (dx * dx + dy * dy), v.VignettingParams.Y) + v.VignettingParams.X) * v.VignettingParams.Z);
            var vc = new Vector3(v.VignettingColor.X, v.VignettingColor.Y, v.VignettingColor.Z);
            c *= MathCompat.Lerp(vc, Vector3.One, vg);

            //gradient filter (a separate pass in the game, here before the exposure)
            if ((((int)v.Misc.W) & 2) != 0) c *= Gradient(uv.Y, v);

            c = MathCompat.Min(c, new Vector3(65504.0f)) * exposure;
            c = MathCompat.Max(c, Vector3.Zero);

            //Hable
            c = new Vector3(Filmic(c.X, v), Filmic(c.Y, v), Filmic(c.Z, v));

            //saturation
            float lum = MathCompat.Dot(c, new Vector3(0.2125f, 0.7154f, 0.0721f));
            c = MathCompat.Lerp(new Vector3(lum), c, v.Misc.X);

            //shadows / highlights tint
            var shift = new Vector3(v.ColorShiftLowLum.X, v.ColorShiftLowLum.Y, v.ColorShiftLowLum.Z);
            var corr = new Vector3(v.ColorCorrectHighLum.X, v.ColorCorrectHighLum.Y, v.ColorCorrectHighLum.Z);
            float ts = Sat(lum / v.ColorShiftLowLum.W);
            var tint = MathCompat.Lerp(shift, corr, ts);
            float w = 1.0f - v.ColorCorrectHighLum.W;
            float k = Sat((lum - w) / Math.Max(1.0f - w, 0.01f));
            var tinted = c * tint;
            c = Sat(MathCompat.Lerp(tinted, c, k));

            //gamma
            c = new Vector3(Pow(c.X, v.Misc.Y), Pow(c.Y, v.Misc.Y), Pow(c.Z, v.Misc.Y));
            return MathCompat.Min(c, Vector3.One);
        }

        /// <summary>The game look's fog (LightPS.hlsli GameLookFog): xyz = fog colour, w = how much of it covers the pixel.</summary>
        /// <param name="camRel">pixel position - camera position (world axes)</param>
        /// <summary>
        /// The game's lamp falloff (point/spot/capsule .fxc PS_*CM_*): x / (k + (1 - k) x), x = saturate(1 - d^2 / R^2).
        /// k is deferredLightParams[7].x, set on the CPU; here it is the light's falloff exponent (a reconstruction, see LightPS.hlsli).
        /// </summary>
        public static float Attenuation(float dist, float falloff, float exponent)
        {
            float x = 1.0f - (dist * dist) / Math.Max(falloff * falloff, 1e-6f);
            x = Math.Max(0.0f, Math.Min(1.0f, x));
            float k = Math.Max(exponent, 1e-4f);
            return x / (k + (1.0f - k) * x);
        }

        /// <summary>The game's spot cone: linear in the cosine between the inner and outer angles (radians).</summary>
        public static float SpotCone(float cosAngle, float inner, float outer)
        {
            float ci = (float)Math.Cos(inner), co = (float)Math.Cos(outer);
            float s = 1.0f / Math.Max(ci - co, 1e-4f);
            return Math.Max(0.0f, Math.Min(1.0f, (cosAngle - co) * s));
        }

        public static Vector4 Fog(Vector3 camRel, GameLookFogVars f)
        {
            float d = camRel.Length();
            float ds = Math.Max(d - f.FogParams0.X, 0.0f);
            float k = (d > 0) ? ds / d * camRel.Z : 0.0f;
            float y = k * f.FogParams2.Z;
            float h = (Math.Abs(k) > 0.01f) ? (1.0f - (float)Math.Exp(-y)) / y : 1.0f;
            float a = 1.0f - Math.Min((float)Math.Exp(Math.Min(h * ds * f.FogParams1.W, 1.0f)), 1.0f);
            a *= f.FogParams2.Y;
            Vector3 dir = (d > 0) ? camRel / d : Vector3.Zero;
            float sun = (float)Math.Pow(Math.Max(Math.Min(MathCompat.Dot(dir, new Vector3(f.FogSun.X, f.FogSun.Y, f.FogSun.Z)), 1.0f), 1e-6f), f.FogSun.W);
            float moon = (float)Math.Pow(Math.Max(Math.Min(MathCompat.Dot(dir, new Vector3(f.FogMoon.X, f.FogMoon.Y, f.FogMoon.Z)), 1.0f), 1e-6f), f.FogMoon.W);
            float hz = (1.0f - a) * f.FogParams1.Y;
            float haze = 1.0f - (float)Math.Exp(Math.Max(ds - f.FogParams2.X, 0.0f) * f.FogParams1.X);
            float alpha = Math.Max(Math.Min(hz * haze + a, 1.0f), 0.0f);
            float t2 = 1.0f - (float)Math.Exp(-ds * f.FogParams1.Z);
            Vector3 V(Vector4 c) { return new Vector3(c.X, c.Y, c.Z); }
            var col = MathCompat.Lerp(V(f.FogColourE), V(f.FogColourMoon), moon);
            col = MathCompat.Lerp(col, V(f.FogColour), sun);
            col = MathCompat.Lerp(V(f.FogColourN), col, t2);
            var hazecol = new Vector3(f.FogColour.W, f.FogColourE.W, f.FogColourN.W);
            col = MathCompat.Lerp(col, hazecol, hz);
            return new Vector4(col, alpha);
        }

        public static Vector3 Gradient(float y, GameLookPSVars v)
        {
            var top = new Vector3(v.GradTop.X, v.GradTop.Y, v.GradTop.Z);
            var mid = new Vector3(v.GradMiddle.X, v.GradMiddle.Y, v.GradMiddle.Z);
            var bot = new Vector3(v.GradBottom.X, v.GradBottom.Y, v.GradBottom.Z);
            float m = Math.Max(Math.Min(v.GradMidpoints.Y, 0.999f), 0.001f);
            if (y < m) return MathCompat.Lerp(top, mid, y / m);
            return MathCompat.Lerp(mid, bot, (y - m) / (1.0f - m));
        }

        private static float Filmic(float x, GameLookPSVars v)
        {
            float A = v.Filmic0.X, B = v.Filmic0.Y;
            float num = x * (A * x + v.Filmic1.X) + v.Filmic1.Y;
            float den = x * (A * x + B) + v.Filmic1.Z;
            return Sat((num / den - v.Filmic1.W) * v.Filmic0.Z);
        }

        private static float Pow(float a, float b) { return (a <= 0) ? 0 : (float)Math.Pow(a, b); }
        private static float Sat(float a) { return (a < 0) ? 0 : (a > 1) ? 1 : a; }
        private static Vector3 Sat(Vector3 a) { return new Vector3(Sat(a.X), Sat(a.Y), Sat(a.Z)); }
    }
}
