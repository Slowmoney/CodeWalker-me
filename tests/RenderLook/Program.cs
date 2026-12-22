using System;
using System.Collections.Generic;
using System.Linq;

namespace RenderLookTests
{
    // Runs the render look tests: `dotnet run --project tests/RenderLook -- [part of a test name]`.
    // Every test is a static method registered in Tests; the exit code is the number of failed checks.
    static partial class Program
    {
        static int fails = 0;

        public static void Check(string name, bool ok, string info = "")
        {
            Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(info) ? "" : " " + info));
            if (!ok) fails++;
        }

        static readonly Dictionary<string, Action> Tests = new Dictionary<string, Action>();

        static void Register(string name, Action test) { Tests[name] = test; }

        static int Main(string[] args)
        {
            RegisterAll();
            var filter = args.Length > 0 ? args[0] : "";
            var run = Tests.Where(t => t.Key.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (run.Count == 0) { Console.WriteLine("FAIL no test matches \"" + filter + "\""); return 1; }
            foreach (var t in run)
            {
                try { t.Value(); }
                catch (Exception ex) { Check(t.Key, false, "threw " + ex.GetType().Name + ": " + ex.Message + " at " + FirstOwnFrame(ex)); }
            }
            Console.WriteLine(fails == 0 ? "ALL PASS (" + run.Count + " tests)" : fails + " FAILED");
            return fails;
        }

        /// <summary>The first stack frame in CodeWalker or the tests (skips Vortice/SharpGen), to see which call threw.</summary>
        static string FirstOwnFrame(Exception ex)
        {
            foreach (var line in (ex.StackTrace ?? "").Split('\n'))
            {
                var l = line.Trim();
                if (l.Contains("CodeWalker") || l.Contains("RenderLookTests")) return l;
            }
            return "?";
        }

        static void RegisterAll()
        {
            Register("Harness", T_Harness);
            RegisterWeather();
            RegisterSettings();
            RegisterGameLookParams();
            RegisterGpu();
            RegisterGameLookLighting();
            RegisterFog();
            RegisterGpuSSAO();
            RegisterAttenuation();
            RegisterReviewFixes();
            RegisterVectorText();
            RegisterRayDevice();
            RegisterRayOutput();
            RegisterRayGeometry();
            RegisterRayAccel();
            RegisterRayScene();
            RegisterRayMaterials();
            RegisterRaySky();
            RegisterRayIntegrator();
            RegisterRayLights();
            RegisterRayAlpha();
            RegisterRayWow();
            RegisterRayCapture();
            RegisterDocking();
            RegisterFolderDialog();
            RegisterBrowseForm();
        }

        static void T_Harness()
        {
            Check("harness", true);
        }
    }
}
