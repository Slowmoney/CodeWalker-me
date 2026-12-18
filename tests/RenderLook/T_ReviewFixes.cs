using CodeWalker.Rendering;
using CodeWalker.World;
using System;
using System.IO;

namespace RenderLookTests
{
    //Tests for the final review's findings (one per fix)
    static partial class Program
    {
        static void RegisterReviewFixes()
        {
            Register("ResourceDiagnostics", T_ResourceDiagnostics);
            Register("ShadowKernel", T_ShadowKernel);
            Register("SSAOActive", T_SSAOActive);
            Register("PostFxNote", T_PostFxNote);
        }

        //Review Focus 1: a bad resource says what is wrong
        static void T_ResourceDiagnostics()
        {
            var d = MakeResource();
            File.AppendAllText(Path.Combine(d, "stream.toml"), "'COMMON:/DATA/TIMECYCLE/W_RAIN.XML' = 'data/weather/w_rain.xml'\nthis line is not toml\n");
            var r = WeatherResource.Load(d);
            Check("diag-usable-no-error", r.Error == null, r.Error);
            Check("diag-missing-not-counted", r.TimecycleOverrides.Count == 1, r.TimecycleOverrides.Count.ToString());
            Check("diag-missing-warned", r.Warnings.Exists(w => w.Contains("w_rain.xml")), string.Join("; ", r.Warnings));
            Check("diag-bad-line-warned", r.Warnings.Exists(w => w.Contains("not toml")), string.Join("; ", r.Warnings));
            var s = WeatherResource.StatusText(r);
            Check("diag-status-counts", s.Contains("1 weather") && s.Contains("1 modifier"), s);
            Check("diag-status-warnings", s.Contains("w_rain.xml"), s);

            var e = TempDir();
            File.WriteAllText(Path.Combine(e, "stream.toml"), "[overrides]\n'COMMON:/DATA/TIMECYCLE/W_RAIN.XML' = 'data/w_rain.xml'\n");
            var r2 = WeatherResource.Load(e);
            Check("diag-nothing-usable-error", r2.Error != null && r2.TimecycleOverrides.Count == 0, r2.Error);
            Check("diag-status-error", WeatherResource.StatusText(r2).Contains(r2.Error ?? "?"));
            Check("diag-status-vanilla", WeatherResource.StatusText(null) == "Weather: vanilla");
        }

        //a softer shadow is a bigger kernel, never a step that leaves gaps between the bilinear compares
        static void T_ShadowKernel()
        {
            var k1 = Shadowmap.PcfKernel(1.0f);
            Check("kernel-default", k1.size == 3 && Near(k1.step, 1), k1.size + " " + k1.step);
            foreach (var r in new[] { 1.5f, 2.0f, 3.0f, 5.0f, 7.0f })
            {
                var k = Shadowmap.PcfKernel(r);
                Check("kernel-odd r" + r, (k.size % 2) == 1, k.size.ToString());
                Check("kernel-no-gaps r" + r, k.step <= 2.0f + 1e-5f, k.step.ToString());
                Check("kernel-radius r" + r, Near((k.size / 2) * k.step, r, 1e-4f), ((k.size / 2) * k.step).ToString());
            }
            Check("kernel-padding-default", Near(Shadowmap.BorderPadding(1.0f, 1024), 1.0f / 1024));
            Check("kernel-padding-wide", Near(Shadowmap.BorderPadding(3.0f, 1024), 3.0f / 1024));
        }

        //pow(0, 0) is NaN on the GPU: no AO when its strength is 0
        static void T_SSAOActive()
        {
            Check("ssao-active", SSAOPass.Active(AoQuality.High, 2));
            Check("ssao-off-quality", !SSAOPass.Active(AoQuality.Off, 2));
            Check("ssao-off-strength", !SSAOPass.Active(AoQuality.High, 0));
        }

        //Post FX quality has nothing to change yet (no DOF / motion blur): the window and MCP say so
        static void T_PostFxNote()
        {
            Check("postfx-note-label", GraphicsForm.PostFxLabel.Contains(RenderLookSettings.PostFxNote), GraphicsForm.PostFxLabel);
            Check("postfx-note-text", RenderLookSettings.PostFxNote.Contains("без эффекта"));
        }
    }
}
