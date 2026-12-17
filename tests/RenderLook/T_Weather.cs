using CodeWalker.World;
using System;
using System.IO;
using System.Xml;

namespace RenderLookTests
{
    static partial class Program
    {
        const string UserResource = @"C:\Users\Yaroslav\Desktop\work\apps\modules\streams\map\stalker-new\stalker-graphics";

        static void RegisterWeather()
        {
            Register("ResourceParse", T_ResourceParse);
            Register("ResourceMissing", T_ResourceMissing);
            Register("ResourceRealFolder", T_ResourceRealFolder);
            Register("OverrideUsed", T_OverrideUsed);
            Register("ModifierApply", T_ModifierApply);
            Register("ModifierFileReplaces", T_ModifierFileReplaces);
            Register("LookFallback", T_LookFallback);
        }

        static string TempDir()
        {
            var d = Path.Combine(Path.GetTempPath(), "rl_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        static string MakeResource()
        {
            var d = TempDir();
            Directory.CreateDirectory(Path.Combine(d, "data", "weather"));
            File.WriteAllText(Path.Combine(d, "stream.toml"),
                "# a comment\nfiles = []\n\n[meta]\n'data/mods.xml' = 'TIMECYCLEMOD_FILE'\n\n[overrides]\n" +
                "'COMMON:/DATA/TIMECYCLE/W_OVERCAST.XML' = 'data/weather/w_overcast.xml' # trailing\n" +
                "\"commoncrc:/data/clouds.xml\" = 'data/clouds.xml'\n");
            File.WriteAllText(Path.Combine(d, "data", "weather", "w_overcast.xml"),
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<timecycle_keyframe_data version=\"1.000000\">\n" +
                "  <cycle name=\"OVERCAST\" regions=\"1\">\n    <region name=\"GLOBAL\">\n" +
                "      <postfx_exposure> -1 -1 -1 -1 -1 -1 -1 -1 -1 -1 -1 -1 -1</postfx_exposure>\n" +
                "    </region>\n  </cycle>\n</timecycle_keyframe_data>\n");
            File.WriteAllText(Path.Combine(d, "data", "mods.xml"),
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<timecycle_modifier_data version=\"1.000000\">\n" +
                "  <modifier name=\"stalker_default\" numMods=\"1\" userFlags=\"0\">\n" +
                "    <postfx_exposure>-0.900 0.000</postfx_exposure>\n  </modifier>\n</timecycle_modifier_data>\n");
            return d;
        }

        static void T_ResourceParse()
        {
            var d = MakeResource();
            var r = WeatherResource.Load(d);
            Check("resource-error-null", r.Error == null, r.Error);
            Check("resource-one-override", r.TimecycleOverrides.Count == 1, r.TimecycleOverrides.Count.ToString());
            string p;
            Check("resource-override-key", r.TimecycleOverrides.TryGetValue("W_OVERCAST.XML", out p));
            Check("resource-override-path", p != null && Path.IsPathRooted(p) && p.EndsWith(@"data\weather\w_overcast.xml", StringComparison.OrdinalIgnoreCase), p);
            Check("resource-one-modfile", r.TimecycleModFiles.Count == 1 && r.TimecycleModFiles[0].EndsWith(@"data\mods.xml", StringComparison.OrdinalIgnoreCase));
        }

        static void T_ResourceMissing()
        {
            var r = WeatherResource.Load(@"Z:\nope\nothing");
            Check("missing-error", r.Error != null);
            Check("missing-empty", r.TimecycleOverrides.Count == 0 && r.TimecycleModFiles.Count == 0);
            var d = TempDir();
            File.WriteAllText(Path.Combine(d, "stream.toml"), "[overrides\n'COMMON:/DATA/TIMECYCLE/W_RAIN.XML' = ");
            var r2 = WeatherResource.Load(d);
            Check("broken-toml-no-throw", r2 != null && r2.TimecycleOverrides.Count == 0);
        }

        static void T_ResourceRealFolder()
        {
            if (!Directory.Exists(UserResource)) { Console.WriteLine("SKIP resource-real (no folder)"); return; }
            var r = WeatherResource.Load(UserResource);
            Check("real-7-overrides", r.TimecycleOverrides.Count == 7, r.TimecycleOverrides.Count.ToString());
            Check("real-1-modfile", r.TimecycleModFiles.Count == 1);
            Check("real-files-exist", File.Exists(r.TimecycleOverrides["W_OVERCAST.XML"]) && File.Exists(r.TimecycleModFiles[0]));
        }

        static void T_OverrideUsed()
        {
            var r = WeatherResource.Load(MakeResource());
            int calls = 0;
            Func<string, XmlDocument> fake = (f) => { calls++; var x = new XmlDocument(); x.LoadXml("<rpf/>"); return x; };
            var doc = WeatherType.LoadTimecycleXml("common:/data/timecycle/w_overcast.xml", r, fake);
            Check("override-from-disk", doc?.DocumentElement?.Name == "timecycle_keyframe_data" && calls == 0, doc?.DocumentElement?.Name);
            var doc2 = WeatherType.LoadTimecycleXml("common:/data/timecycle/w_extrasunny.xml", r, fake);
            Check("no-override-uses-rpf", doc2?.DocumentElement?.Name == "rpf" && calls > 0);
            var doc3 = WeatherType.LoadTimecycleXml("common:/data/timecycle/w_overcast.xml", null, fake);
            Check("null-resource-uses-rpf", doc3?.DocumentElement?.Name == "rpf");
        }

        static TimecycleMod MakeMod(string name, string key, float v1)
        {
            var x = new XmlDocument();
            x.LoadXml("<modifier name=\"" + name + "\" numMods=\"1\" userFlags=\"0\"><" + key + ">" +
                v1.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 0.000</" + key + "></modifier>");
            var m = new TimecycleMod();
            m.Init(x.DocumentElement);
            return m;
        }

        static void T_ModifierApply()
        {
            var mod = MakeMod("stalker_default", "postfx_exposure", -0.9f);
            Check("mod-full", Math.Abs(Weather.ApplyModifier(0.3f, mod, "postfx_exposure", 1.0f) - (-0.9f)) < 1e-6f);
            Check("mod-half", Math.Abs(Weather.ApplyModifier(0.3f, mod, "postfx_exposure", 0.5f) - (-0.3f)) < 1e-6f);
            Check("mod-other-key", Weather.ApplyModifier(0.3f, mod, "postfx_gamma", 1.0f) == 0.3f);
            Check("mod-null", Weather.ApplyModifier(0.3f, null, "postfx_exposure", 1.0f) == 0.3f);
        }

        static void T_ModifierFileReplaces()
        {
            var d = MakeResource();
            var mods = new TimecycleMods();
            var van = MakeMod("stalker_default", "postfx_exposure", 2.0f);
            mods.Dict[van.nameHash] = van;
            mods.LoadFile(Path.Combine(d, "data", "mods.xml"));
            Check("modfile-replaces", mods.Dict.Count == 1 && Math.Abs(mods.Dict[van.nameHash].Dict["postfx_exposure"].value1 - (-0.9f)) < 1e-6f);
            mods.LoadFile(@"Z:\nope.xml");
            Check("modfile-missing-no-throw", mods.Dict.Count == 1);
        }

        static WeatherType MakeWeatherType(string name, string regionXml)
        {
            var x = new XmlDocument();
            x.LoadXml("<cycle name=\"" + name + "\" regions=\"1\">" + regionXml + "</cycle>");
            var wt = new WeatherType { Name = name };
            wt.TimeCycleData = new WeatherCycleKeyframeData();
            wt.TimeCycleData.Init(x.DocumentElement);
            return wt;
        }

        static void T_LookFallback()
        {
            var tc = new Timecycle { CurrentSampleIndex = 0, CurrentSampleBlend = 1.0f };
            var w = new Weather { Timecycle = tc };
            var sunny = MakeWeatherType("EXTRASUNNY", "<region name=\"GLOBAL\"><postfx_exposure>0.5 0.5</postfx_exposure><fog_start>10 10</fog_start></region>");
            var custom = MakeWeatherType("OVERCAST", "<region name=\"GLOBAL\"><fog_start>20 20</fog_start></region>");
            w.WeatherTypes["EXTRASUNNY"] = sunny;
            w.WeatherTypes["OVERCAST"] = custom;
            w.CurrentWeatherType = custom; w.NextWeatherType = custom;
            w.CurrentWeatherRegion = custom.GetRegion("GLOBAL"); w.NextWeatherRegion = w.CurrentWeatherRegion;
            Check("look-own-key", Math.Abs(w.GetLookValue("fog_start") - 20) < 1e-5f);
            Check("look-fallback-extrasunny", Math.Abs(w.GetLookValue("postfx_exposure") - 0.5f) < 1e-5f, w.GetLookValue("postfx_exposure").ToString());
            w.ActiveModifier = MakeMod("m", "fog_start", 5.0f);
            Check("look-modifier", Math.Abs(w.GetLookValue("fog_start") - 5) < 1e-5f);
            Check("look-no-modifier-in-dynamic", Math.Abs(w.GetDynamicValue("fog_start") - 20) < 1e-5f);
            Check("look-rgb", Math.Abs(w.GetLookRGB("fog_start", "postfx_exposure", "nothing").Y - 0.5f) < 1e-5f);
        }
    }
}
