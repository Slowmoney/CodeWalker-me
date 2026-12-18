using CodeWalker.Properties;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace CodeWalker.Rendering.Ray
{
    /// <summary>
    /// The «Ray» mode's settings. Changes go through TrySet (the Graphics form and the MCP render_look tool use it, by way of
    /// RenderLookSettings), which returns true only for a valid value; Changed fires once per real change.
    /// </summary>
    public class RaySettings
    {
        /// <summary>Path length: bounces after the first hit.</summary>
        public int Bounces = 6;
        /// <summary>Scene radius around the camera, metres.</summary>
        public float Radius = 1500;
        public bool AutoExposure = true;
        /// <summary>EV100 used when AutoExposure is off (the last fixed value is kept while auto is on).</summary>
        public float ExposureEV = 12;
        /// <summary>Multiplier of every lamp's intensity (tuned on a night frame, Task 9).</summary>
        public float LampScale = 1;
        /// <summary>Radiance of emissive shaders = albedo × this (the data has no multiplier; tuned on a night frame).</summary>
        public float EmissiveScale = 1;
        /// <summary>GPU time per window frame spent on new samples, ms.</summary>
        public float BudgetMs = 12;
        /// <summary>GPU memory the Ray scene may use, MB; 0 = half the free video memory.</summary>
        public int MemoryMB = 0;
        /// <summary>Share of the image spread as glow (before exposure, the total kept), 0..1.</summary>
        public float Bloom = 0.04f;
        /// <summary>Haze density, 1/m; below 0 = by weather (RaySky.HazeDensity).</summary>
        public float Haze = -1;

        public event Action Changed;

        public static readonly string[] Keys = { "bounces", "radius", "exposure", "lampscale", "emissivescale", "budget", "memory", "bloom", "haze" };

        public static bool IsKey(string key)
        {
            return Array.IndexOf(Keys, (key ?? "").Trim().ToLowerInvariant()) >= 0;
        }

        public bool TrySet(string key, string value, out string error)
        {
            error = null;
            value = (value ?? "").Trim();
            float f;
            bool changed;
            switch ((key ?? "").Trim().ToLowerInvariant())
            {
                case "bounces":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int b) || (b < 2) || (b > 16))
                    {
                        error = "\"" + value + "\" must be a whole number from 2 to 16";
                        return false;
                    }
                    changed = b != Bounces; Bounces = b; break;
                case "radius":
                    if (!TryRange(value, 100, 5000, out f, out error)) return false;
                    changed = f != Radius; Radius = f; break;
                case "exposure":
                    if (string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase))
                    {
                        changed = !AutoExposure; AutoExposure = true; break;
                    }
                    if (!TryRange(value, -10, 25, out f, out error))
                    {
                        error = "\"" + value + "\" must be \"auto\" or an EV100 number from -10 to 25";
                        return false;
                    }
                    changed = AutoExposure || (f != ExposureEV); AutoExposure = false; ExposureEV = f; break;
                case "lampscale":
                    if (!TryRange(value, 0.001f, 1000, out f, out error)) return false;
                    changed = f != LampScale; LampScale = f; break;
                case "emissivescale":
                    if (!TryRange(value, 0.001f, 1000, out f, out error)) return false;
                    changed = f != EmissiveScale; EmissiveScale = f; break;
                case "budget":
                    if (!TryRange(value, 2, 50, out f, out error)) return false;
                    changed = f != BudgetMs; BudgetMs = f; break;
                case "memory":
                    int mb;
                    if (string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase) || (value == "0")) mb = 0;
                    else if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out mb) || (mb < 256) || (mb > 65536))
                    {
                        error = "\"" + value + "\" must be \"auto\" or MB from 256 to 65536";
                        return false;
                    }
                    changed = mb != MemoryMB; MemoryMB = mb; break;
                case "bloom":
                    if (!TryRange(value, 0, 1, out f, out error)) return false;
                    changed = f != Bloom; Bloom = f; break;
                case "haze":
                    if (string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase)) f = -1;
                    else if (!TryRange(value, 0, 0.05f, out f, out error))
                    {
                        error = "\"" + value + "\" must be \"auto\" or a density (1/m) from 0 to 0.05";
                        return false;
                    }
                    changed = f != Haze; Haze = f; break;
                default:
                    error = "Unknown key \"" + key + "\". Keys: " + string.Join(", ", Keys);
                    return false;
            }
            if (changed) Changed?.Invoke();
            return true;
        }

        public void AddTo(Dictionary<string, object> d)
        {
            d["bounces"] = Bounces;
            d["radius"] = Radius;
            d["exposure"] = AutoExposure ? "auto" : ExposureEV.ToString(CultureInfo.InvariantCulture);
            d["lampscale"] = LampScale;
            d["emissivescale"] = EmissiveScale;
            d["budget"] = BudgetMs;
            d["memory"] = (MemoryMB == 0) ? "auto" : MemoryMB.ToString(CultureInfo.InvariantCulture);
            d["bloom"] = Bloom;
            d["haze"] = (Haze < 0) ? "auto" : Haze.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Reads the saved values; a broken saved value keeps the default.</summary>
        public void Load()
        {
            var d = Settings.Default;
            string err;
            var ic = CultureInfo.InvariantCulture;
            TrySet("bounces", d.RayBounces.ToString(ic), out err);
            TrySet("radius", d.RayRadius.ToString(ic), out err);
            TrySet("exposure", d.RayExposureEV.ToString(ic), out err);
            if (d.RayAutoExposure) TrySet("exposure", "auto", out err);
            TrySet("lampscale", d.RayLampScale.ToString(ic), out err);
            TrySet("emissivescale", d.RayEmissiveScale.ToString(ic), out err);
            TrySet("budget", d.RayBudgetMs.ToString(ic), out err);
            TrySet("memory", d.RayMemoryMB.ToString(ic), out err);
            TrySet("bloom", d.RayBloom.ToString(ic), out err);
            TrySet("haze", (d.RayHaze < 0) ? "auto" : d.RayHaze.ToString(ic), out err);
        }

        /// <summary>Copies the values into Settings.Default (the caller saves).</summary>
        public void Store()
        {
            var d = Settings.Default;
            d.RayBounces = Bounces;
            d.RayRadius = Radius;
            d.RayAutoExposure = AutoExposure;
            d.RayExposureEV = ExposureEV;
            d.RayLampScale = LampScale;
            d.RayEmissiveScale = EmissiveScale;
            d.RayBudgetMs = BudgetMs;
            d.RayMemoryMB = MemoryMB;
            d.RayBloom = Bloom;
            d.RayHaze = Haze;
        }

        private static bool TryRange(string value, float min, float max, out float result, out string error)
        {
            error = null;
            if (float.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out result) && !float.IsNaN(result) && (result >= min) && (result <= max)) return true;
            error = "\"" + value + "\" must be a number from " + min.ToString(CultureInfo.InvariantCulture) + " to " + max.ToString(CultureInfo.InvariantCulture);
            return false;
        }
    }
}
