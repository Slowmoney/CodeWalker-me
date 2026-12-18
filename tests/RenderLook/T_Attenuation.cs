using CodeWalker.Rendering;
using System;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterAttenuation()
        {
            Register("Attenuation", T_Attenuation);
            Register("SpotCone", T_SpotCone);
        }

        static void T_Attenuation()
        {
            foreach (var k in new[] { 1.0f, 8.0f, 32.0f, 64.0f })
            {
                Check("atten-at-light k" + k, Near(GameLookReference.Attenuation(0, 10, k), 1));
                Check("atten-at-falloff k" + k, Near(GameLookReference.Attenuation(10, 10, k), 0));
                Check("atten-past-falloff k" + k, Near(GameLookReference.Attenuation(15, 10, k), 0));
                float prev = 2; bool mono = true;
                for (int i = 0; i <= 100; i++)
                {
                    float a = GameLookReference.Attenuation(i * 0.1f, 10, k);
                    if (a > prev + 1e-6f) mono = false;
                    prev = a;
                }
                Check("atten-monotonic k" + k, mono);
            }
            //the game's shape: x / (k + (1 - k) x), x = 1 - d^2 / R^2. k 1 = the plain quadratic window
            Check("atten-k1", Near(GameLookReference.Attenuation(5, 10, 1), 0.75f));
            Check("atten-k8", Near(GameLookReference.Attenuation(5, 10, 8), 0.75f / (8 - 7 * 0.75f)));
            Check("atten-steeper", GameLookReference.Attenuation(5, 10, 32) < GameLookReference.Attenuation(5, 10, 8));
        }

        static void T_SpotCone()
        {
            float inner = 0.3f, outer = 0.6f;
            Check("cone-inside", Near(GameLookReference.SpotCone((float)Math.Cos(0.1), inner, outer), 1));
            Check("cone-outside", Near(GameLookReference.SpotCone((float)Math.Cos(0.7), inner, outer), 0));
            //linear in the cosine between the two angles (the game: saturate(cos * scale + offset))
            float mid = ((float)Math.Cos(inner) + (float)Math.Cos(outer)) * 0.5f;
            Check("cone-linear-cos", Near(GameLookReference.SpotCone(mid, inner, outer), 0.5f));
        }
    }
}
