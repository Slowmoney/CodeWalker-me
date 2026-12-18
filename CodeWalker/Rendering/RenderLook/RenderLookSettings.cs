using CodeWalker.Properties;
using CodeWalker.Rendering.Ray;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CodeWalker.Rendering
{
    /// <summary>How the world is drawn as a whole. Separate from WorldRenderMode (a debug view of one channel). New looks go at the end.</summary>
    public enum RenderLookMode { Default, Game, Ray }

    /// <summary>The game's "Post FX" setting: which postfx parts are on.</summary>
    public enum PostFxQuality { Normal, High, VeryHigh, Ultra }

    /// <summary>The game's "Ambient Occlusion" setting.</summary>
    public enum AoQuality { Off, Normal, High }

    /// <summary>
    /// The render look and its in-game-style graphics settings. Changes go through TrySet (the UI and the MCP tool use it),
    /// Changed fires once per real change.
    /// </summary>
    public class RenderLookSettings
    {
        /// <summary>
        /// Post FX quality is kept for later: in the game it picks depth of field, motion blur and bloom quality, none of which
        /// the game look draws yet (every Composite variant has the same colour steps), so it changes nothing in the picture.
        /// </summary>
        public const string PostFxNote = "(пока без эффекта: нет DOF и размытия движения)";

        public RenderLookMode Mode = RenderLookMode.Default;
        public PostFxQuality PostFx = PostFxQuality.Ultra;
        public AoQuality Ao = AoQuality.High;
        /// <summary>The game's brightness slider, 0..1 (0.5 = the game's default).</summary>
        public float Brightness = 0.5f;
        /// <summary>Multiplier of the timecycle's shadow softness, 0..3.</summary>
        public float ShadowSoftness = 1.0f;
        /// <summary>Resource folder with the map's own weather (stream.toml); "" = vanilla only.</summary>
        public string ResourceFolder = "";
        /// <summary>Timecycle modifier name; "" = none.</summary>
        public string Modifier = "";
        /// <summary>The «Ray» mode's own settings; its keys are set through TrySet too.</summary>
        public readonly RaySettings Ray = new RaySettings();

        public event Action Changed;

        public RenderLookSettings()
        {
            Ray.Changed += () => Changed?.Invoke();
        }

        /// <summary>The game look needs deferred shading and HDR on.</summary>
        public bool ForcesDeferredHdr => Mode == RenderLookMode.Game;

        public static readonly string[] Keys = { "mode", "postfx", "ao", "brightness", "shadowsoftness", "modifier", "resource", "bounces", "radius", "exposure", "lampscale", "emissivescale", "budget" };

        /// <summary>Sets one value by key (case-insensitive). False with an error text when the key or the value is not valid; nothing changes then.</summary>
        public bool TrySet(string key, string value, out string error)
        {
            error = null;
            value = (value ?? "").Trim();
            if (RaySettings.IsKey(key)) return Ray.TrySet(key, value, out error); //fires Changed through Ray.Changed
            bool changed;
            switch ((key ?? "").Trim().ToLowerInvariant())
            {
                case "mode":
                    {
                        RenderLookMode m;
                        if (!TryEnum(value, out m, out error)) return false;
                        changed = m != Mode; Mode = m; break;
                    }
                case "postfx":
                    {
                        PostFxQuality q;
                        if (!TryEnum(value, out q, out error)) return false;
                        changed = q != PostFx; PostFx = q; break;
                    }
                case "ao":
                    {
                        AoQuality q;
                        if (!TryEnum(value, out q, out error)) return false;
                        changed = q != Ao; Ao = q; break;
                    }
                case "brightness":
                    {
                        float f;
                        if (!TryRange(value, 0.0f, 1.0f, out f, out error)) return false;
                        changed = f != Brightness; Brightness = f; break;
                    }
                case "shadowsoftness":
                    {
                        float f;
                        if (!TryRange(value, 0.0f, 3.0f, out f, out error)) return false;
                        changed = f != ShadowSoftness; ShadowSoftness = f; break;
                    }
                case "modifier":
                    changed = value != Modifier; Modifier = value; break;
                case "resource":
                    changed = value != ResourceFolder; ResourceFolder = value; break;
                default:
                    error = "Unknown key \"" + key + "\". Keys: " + string.Join(", ", Keys);
                    return false;
            }
            if (changed) Changed?.Invoke();
            return true;
        }

        /// <summary>A saved modifier name that the loaded weather doesn't have (another resource, a renamed modifier) is dropped.</summary>
        public void ValidateModifier(IEnumerable<string> known)
        {
            if (string.IsNullOrEmpty(Modifier)) return;
            if ((known != null) && known.Any(k => string.Equals(k, Modifier, StringComparison.OrdinalIgnoreCase))) return;
            Modifier = "";
            Changed?.Invoke();
        }

        public Dictionary<string, object> ToDictionary()
        {
            var d = new Dictionary<string, object>
            {
                { "mode", Mode.ToString() },
                { "postfx", PostFx.ToString() },
                { "ao", Ao.ToString() },
                { "brightness", Brightness },
                { "shadowsoftness", ShadowSoftness },
                { "modifier", Modifier },
                { "resource", ResourceFolder },
            };
            Ray.AddTo(d);
            return d;
        }

        /// <summary>Reads the saved values; a broken saved value keeps the default.</summary>
        public static RenderLookSettings FromSettings()
        {
            var s = new RenderLookSettings();
            var d = Settings.Default;
            string err;
            s.TrySet("mode", d.RenderLookMode, out err);
            s.TrySet("postfx", d.LookPostFx, out err);
            s.TrySet("ao", d.LookAo, out err);
            s.TrySet("brightness", d.LookBrightness.ToString(CultureInfo.InvariantCulture), out err);
            s.TrySet("shadowsoftness", d.LookShadowSoftness.ToString(CultureInfo.InvariantCulture), out err);
            s.TrySet("resource", d.WeatherResourceFolder, out err);
            s.TrySet("modifier", d.TimecycleModifier, out err);
            s.Ray.Load();
            return s;
        }

        public void Save()
        {
            var d = Settings.Default;
            d.RenderLookMode = Mode.ToString();
            d.LookPostFx = PostFx.ToString();
            d.LookAo = Ao.ToString();
            d.LookBrightness = Brightness;
            d.LookShadowSoftness = ShadowSoftness;
            d.WeatherResourceFolder = ResourceFolder ?? "";
            d.TimecycleModifier = Modifier ?? "";
            Ray.Store();
            d.Save();
        }

        private static bool TryEnum<T>(string value, out T result, out string error) where T : struct
        {
            error = null;
            if (!int.TryParse(value, out _) && Enum.TryParse(value, true, out result) && Enum.IsDefined(typeof(T), result)) return true;
            result = default(T);
            error = "\"" + value + "\" is not one of: " + string.Join(", ", Enum.GetNames(typeof(T))).ToLowerInvariant();
            return false;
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
