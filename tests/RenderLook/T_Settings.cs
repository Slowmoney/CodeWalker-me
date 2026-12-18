using CodeWalker.Rendering;
using System;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterSettings()
        {
            Register("SettingsMode", T_SettingsMode);
            Register("SettingsValues", T_SettingsValues);
            Register("SettingsChanged", T_SettingsChanged);
            Register("SettingsModifier", T_SettingsModifier);
            Register("SettingsRay", T_SettingsRay);
        }

        static RenderLookSettings NewLook()
        {
            return new RenderLookSettings();
        }

        static void T_SettingsMode()
        {
            var s = NewLook();
            string err;
            Check("mode-default", s.Mode == RenderLookMode.Default && !s.ForcesDeferredHdr);
            Check("mode-game", s.TrySet("mode", "game", out err) && s.Mode == RenderLookMode.Game && s.ForcesDeferredHdr, err);
            Check("mode-case", s.TrySet("Mode", "DEFAULT", out err) && s.Mode == RenderLookMode.Default, err);
            Check("mode-rtx-rejected", !s.TrySet("mode", "rtx", out err) && !string.IsNullOrEmpty(err) && s.Mode == RenderLookMode.Default, err);
            Check("key-unknown", !s.TrySet("vignette", "1", out err) && !string.IsNullOrEmpty(err), err);
        }

        static void T_SettingsValues()
        {
            var s = NewLook();
            string err;
            Check("defaults-max", s.PostFx == PostFxQuality.Ultra && s.Ao == AoQuality.High && s.Brightness == 0.5f && s.ShadowSoftness == 1.0f);
            Check("postfx-veryhigh", s.TrySet("postfx", "veryhigh", out err) && s.PostFx == PostFxQuality.VeryHigh, err);
            Check("ao-off", s.TrySet("ao", "off", out err) && s.Ao == AoQuality.Off, err);
            Check("brightness-ok", s.TrySet("brightness", "0.25", out err) && s.Brightness == 0.25f, err);
            Check("brightness-over", !s.TrySet("brightness", "1.5", out err) && s.Brightness == 0.25f, err);
            Check("brightness-nan", !s.TrySet("brightness", "abc", out err));
            Check("shadow-ok", s.TrySet("shadowsoftness", "2.5", out err) && s.ShadowSoftness == 2.5f, err);
            Check("shadow-over", !s.TrySet("shadowsoftness", "3.5", out err));
            Check("resource-set", s.TrySet("resource", @"C:\x", out err) && s.ResourceFolder == @"C:\x");
            Check("resource-clear", s.TrySet("resource", "", out err) && s.ResourceFolder == "");
            var d = s.ToDictionary();
            Check("dict", (string)d["mode"] == "Default" && (string)d["postfx"] == "VeryHigh" && (string)d["ao"] == "Off" && (float)d["brightness"] == 0.25f);
        }

        static void T_SettingsChanged()
        {
            var s = NewLook();
            int n = 0;
            s.Changed += () => n++;
            string err;
            s.TrySet("mode", "game", out err);
            Check("changed-once", n == 1, n.ToString());
            s.TrySet("mode", "game", out err);
            Check("changed-same-value-silent", n == 1, n.ToString());
            s.TrySet("mode", "rtx", out err);
            Check("changed-rejected-silent", n == 1, n.ToString());
            s.TrySet("brightness", "0.7", out err);
            Check("changed-brightness", n == 2, n.ToString());
        }

        static void T_SettingsRay()
        {
            var s = NewLook();
            string err;
            Check("ray-mode", s.TrySet("mode", "ray", out err) && s.Mode == RenderLookMode.Ray && !s.ForcesDeferredHdr, err);
            var r = s.Ray;
            Check("ray-defaults", r.Bounces == 6 && r.Radius == 1500 && r.AutoExposure && r.ExposureEV == 12 && r.BudgetMs == 12 && r.LampScale > 0 && r.EmissiveScale > 0);
            Check("ray-bounces-low", !s.TrySet("bounces", "1", out err) && r.Bounces == 6 && !string.IsNullOrEmpty(err), err);
            Check("ray-bounces-ok", s.TrySet("bounces", "8", out err) && r.Bounces == 8, err);
            Check("ray-bounces-high", !s.TrySet("bounces", "17", out err) && r.Bounces == 8, err);
            Check("ray-exposure-number", s.TrySet("exposure", "11.5", out err) && !r.AutoExposure && r.ExposureEV == 11.5f, err);
            Check("ray-exposure-auto", s.TrySet("exposure", "auto", out err) && r.AutoExposure && r.ExposureEV == 11.5f, err);
            Check("ray-exposure-bad", !s.TrySet("exposure", "bright", out err) && r.AutoExposure, err);
            Check("ray-radius-far", !s.TrySet("radius", "99999", out err) && r.Radius == 1500, err);
            Check("ray-radius-ok", s.TrySet("radius", "800", out err) && r.Radius == 800, err);
            Check("ray-lampscale-zero", !s.TrySet("lampscale", "0", out err), err);
            Check("ray-emissive-ok", s.TrySet("emissivescale", "2", out err) && r.EmissiveScale == 2, err);
            Check("ray-budget-low", !s.TrySet("budget", "1", out err) && r.BudgetMs == 12, err);
            int n = 0;
            s.Changed += () => n++;
            s.TrySet("bounces", "4", out err);
            s.TrySet("bounces", "4", out err);
            Check("ray-changed-once", n == 1, n.ToString());
            var d = s.ToDictionary();
            Check("ray-dict", (string)d["mode"] == "Ray" && (int)d["bounces"] == 4 && (string)d["exposure"] == "auto" && (float)d["radius"] == 800, string.Join(",", d.Keys));
        }

        static void T_SettingsModifier()
        {
            var s = NewLook();
            string err;
            Check("modifier-set", s.TrySet("modifier", "stalker_default", out err) && s.Modifier == "stalker_default");
            s.ValidateModifier(new[] { "stalker_default", "other" });
            Check("modifier-known-kept", s.Modifier == "stalker_default");
            s.ValidateModifier(new[] { "other" });
            Check("modifier-stale-reset", s.Modifier == "", s.Modifier);
            Check("modifier-clear", s.TrySet("modifier", "", out err) && s.Modifier == "");
        }
    }
}
