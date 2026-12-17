using SharpDX;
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
            c *= Vector3.Lerp(vc, Vector3.One, vg);

            //gradient filter (a separate pass in the game, here before the exposure)
            if ((((int)v.Misc.W) & 2) != 0) c *= Gradient(uv.Y, v);

            c = Vector3.Min(c, new Vector3(65504.0f)) * exposure;
            c = Vector3.Max(c, Vector3.Zero);

            //Hable
            c = new Vector3(Filmic(c.X, v), Filmic(c.Y, v), Filmic(c.Z, v));

            //saturation
            float lum = Vector3.Dot(c, new Vector3(0.2125f, 0.7154f, 0.0721f));
            c = Vector3.Lerp(new Vector3(lum), c, v.Misc.X);

            //shadows / highlights tint
            var shift = new Vector3(v.ColorShiftLowLum.X, v.ColorShiftLowLum.Y, v.ColorShiftLowLum.Z);
            var corr = new Vector3(v.ColorCorrectHighLum.X, v.ColorCorrectHighLum.Y, v.ColorCorrectHighLum.Z);
            float ts = Sat(lum / v.ColorShiftLowLum.W);
            var tint = Vector3.Lerp(shift, corr, ts);
            float w = 1.0f - v.ColorCorrectHighLum.W;
            float k = Sat((lum - w) / Math.Max(1.0f - w, 0.01f));
            var tinted = c * tint;
            c = Sat(Vector3.Lerp(tinted, c, k));

            //gamma
            c = new Vector3(Pow(c.X, v.Misc.Y), Pow(c.Y, v.Misc.Y), Pow(c.Z, v.Misc.Y));
            return Vector3.Min(c, Vector3.One);
        }

        public static Vector3 Gradient(float y, GameLookPSVars v)
        {
            var top = new Vector3(v.GradTop.X, v.GradTop.Y, v.GradTop.Z);
            var mid = new Vector3(v.GradMiddle.X, v.GradMiddle.Y, v.GradMiddle.Z);
            var bot = new Vector3(v.GradBottom.X, v.GradBottom.Y, v.GradBottom.Z);
            float m = Math.Max(Math.Min(v.GradMidpoints.Y, 0.999f), 0.001f);
            if (y < m) return Vector3.Lerp(top, mid, y / m);
            return Vector3.Lerp(mid, bot, (y - m) / (1.0f - m));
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
