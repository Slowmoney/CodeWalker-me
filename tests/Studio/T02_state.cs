using System;
using System.Collections.Generic;
using CodeWalker.Studio;

static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static int Main()
    {
        var s = new StudioState();
        var names = new List<string>();
        s.Changed += (st, n) => names.Add(n);
        int v0 = s.Version;
        s.PrimaryColorId = 5;
        Check("changed-raised", names.Count == 1 && names[0] == "PrimaryColorId");
        Check("version-bumped", s.Version == v0 + 1);
        s.PrimaryColorId = 5;
        Check("same-value-silent", names.Count == 1 && s.Version == v0 + 1);

        s.VehicleName = "a"; s.PrimaryColorId = 12; s.LiveryIndex = 2; s.ModSelection[3] = 1; s.HiddenParts.Add("door_dside_f");
        s.HighDetail = false; s.RenderMode = StudioRenderMode.Wireframe;
        s.VehicleName = "b";
        Check("switch-clears-variant", s.PrimaryColorId == null && s.LiveryIndex == null && s.ModSelection.Count == 0 && s.HiddenParts.Count == 0);
        Check("switch-keeps-view", s.HighDetail == false && s.RenderMode == StudioRenderMode.Wireframe);

        string err;
        Check("trySet-primary", s.TrySet("primary", "12", out err) && s.PrimaryColorId == 12, err);
        Check("trySet-bad", !s.TrySet("primary", "zz", out err) && !string.IsNullOrEmpty(err) && s.PrimaryColorId == 12, err);
        Check("trySet-unknown-key", !s.TrySet("nope", "1", out err) && !string.IsNullOrEmpty(err), err);
        Check("trySet-mode", s.TrySet("mode", "Wireframe", out err) && s.RenderMode == StudioRenderMode.Wireframe, err);
        Check("trySet-mod", s.TrySet("mod:5", "2", out err) && s.ModSelection[5] == 2, err);
        Check("trySet-mod-stock", s.TrySet("mod:5", "-1", out err) && !s.ModSelection.ContainsKey(5), err);
        Check("trySet-finish", s.TrySet("finish", "Matte", out err) && s.PrimaryFinish == PaintFinish.Matte, err);
        var d = s.ToDictionary();
        Check("dict-vehicle", d.ContainsKey("vehicle") && (string)d["vehicle"] == "b");
        s.ResetVariant();
        Check("reset", s.PrimaryColorId == null && s.ModSelection.Count == 0 && s.VehicleName == "b");
        return fails;
    }
}
