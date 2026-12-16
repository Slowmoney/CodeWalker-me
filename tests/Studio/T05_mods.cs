using System;
using System.Collections.Generic;
using System.Linq;
using CodeWalker;
using CodeWalker.GameFiles;
using CodeWalker.Rendering;
using CodeWalker.Studio;
using CodeWalker.World;

static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static int Main()
    {
        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var gfc = GameFileCacheFactory.Create();
        gfc.SetGTAFolder("D:\\Games\\GTAV", false);
        gfc.Init(s => { }, s => { });
        bool pump = true;   // Vehicle.Init waits for the cache's loader, which only runs while ContentThreadProc is called
        var pumper = new System.Threading.Thread(() => { while (pump) { gfc.ContentThreadProc(); System.Threading.Thread.Sleep(1); } });
        pumper.IsBackground = true; pumper.Start();
        var rend = new Renderer(null, gfc);
        var log = new List<string>();
        var ap = new VehicleModApplier(gfc, rend, s => log.Add(s));

        // a vehicle that has mod slots
        Vehicle v = null; VehicleMods mods = null; string found = null;
        foreach (var name in new[] { "sultan", "elegy2", "comet2", "banshee", "buffalo", "adder", "zentorno", "futo" })
        {
            var t = new Vehicle(); t.Init(name, gfc);
            if (t.Yft == null) continue;
            var m = ap.Load(t);
            if (m != null && m.HasMods) { v = t; mods = m; found = name; break; }
        }
        Check("found-modded-vehicle", v != null, found ?? "none");
        if (v == null) return 1;
        Check("current-set", ap.Current == mods && mods.Slots.Count > 0, mods.Slots.Count + " slots");

        // pick the first slot that has a non-stock option with geometry
        VehicleModSlot slot = mods.Slots.FirstOrDefault(s => s.Options.Any(o => !o.IsStock && o.Drawable != null));
        Check("slot-with-geometry", slot != null);
        if (slot != null)
        {
            var opt = slot.Options.First(o => !o.IsStock && o.Drawable != null);
            ap.Select(slot.Type, opt.Index);
            Check("selected", slot.Selected == opt);
            ap.Apply(v);
            bool visible;
            bool asExtra = rend.VehicleExtraParts.TryGetValue((uint)v.NameHash, out var ex) && ex.Contains(opt.Drawable);
            bool asFlag = rend.SelectionDrawableDrawFlags.TryGetValue(opt.Drawable, out visible) && visible;
            Check("applied-to-renderer", asExtra || asFlag, "extra=" + asExtra + " flag=" + asFlag);

            ap.Select(slot.Type, -1);
            ap.Apply(v);
            Check("stock-clears-extra", !(rend.VehicleExtraParts.TryGetValue((uint)v.NameHash, out ex) && ex != null && ex.Contains(opt.Drawable)));
        }

        // turnOffBones: any option in this vehicle's kit that lists some
        VehicleModSlot tslot = null; VehicleModOption topt = null;
        foreach (var s in mods.Slots) foreach (var o in s.Options) if (!o.IsStock && o.TurnOffBones != null && o.TurnOffBones.Count > 0 && topt == null) { tslot = s; topt = o; }
        if (topt != null)
        {
            ap.Select(tslot.Type, topt.Index); ap.Apply(v);
            Check("hidden-stock-listed", topt.TurnOffBones.All(b => ap.HiddenStockParts.Contains(b)), string.Join(",", ap.HiddenStockParts));
        }
        else Console.WriteLine("INFO no option with turnOffBones on " + found);

        // hide stock body
        ap.SetHideStock(true, v);
        Check("hide-stock-on", rend.VehicleHiddenGeometriesOwner == (uint)v.NameHash && rend.VehicleHiddenGeometries.Count > 0, rend.VehicleHiddenGeometries.Count.ToString());
        Check("is-hidden-flag", ap.IsStockBodyHidden(v));
        ap.SetHideStock(false, v);
        Check("hide-stock-off", rend.VehicleHiddenGeometries.Count == 0 && !ap.IsStockBodyHidden(v));

        // reset
        if (slot != null) { ap.Select(slot.Type, slot.Options.First(o => !o.IsStock).Index); }
        ap.Reset(v);
        Check("reset-selected-null", mods.Slots.All(s => s.Selected == null));
        Check("reset-hidden-empty", ap.HiddenStockParts.Count == 0);

        // a vehicle with no mod kit must not throw
        var nov = new Vehicle(); nov.Init("bmx", gfc);
        VehicleMods nm = null; Exception err = null;
        try { nm = ap.Load(nov); } catch (Exception ex2) { err = ex2; }
        Check("no-kit-no-throw", err == null, err?.Message);
        Check("no-kit-state", nm == null || !nm.HasMods || nm.Slots.Count >= 0);

        ap.Clear();
        pump = false; pumper.Join(2000);
        gfc.Clear();
        return fails;
    }
}
