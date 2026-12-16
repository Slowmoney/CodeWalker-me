using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodeWalker;
using CodeWalker.GameFiles;
using CodeWalker.Studio;
using CodeWalker.World;

static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static bool WaitFor(Func<bool> c, int ms) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { if (c()) return true; Thread.Sleep(50); } return c(); }
    static T OnUi<T>(Control c, Func<T> f) { T r = default(T); c.Invoke((Action)(() => { r = f(); })); return r; }
    static void OnUi(Control c, Action a) { c.Invoke(a); }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var gfc = GameFileCacheFactory.Create();
        gfc.SetGTAFolder("D:\\Games\\GTAV", false);
        gfc.Init(s => { }, s => { });
        bool pump = true;
        var pumper = new Thread(() => { while (pump) { gfc.ContentThreadProc(); Thread.Sleep(1); } }); pumper.IsBackground = true; pumper.Start();
        var loop = new DataLoop("t10", 4);
        var f = new StudioForm(gfc, loop);
        f.Shown += (s, e) => Task.Run(() =>
        {
            try
            {
                Thread.Sleep(3500);
                f.SelectVehicle("sultan");
                WaitFor(() => f.CurrentVehicle != null && f.CurrentVehicle.Name == "sultan", 30000);
                Thread.Sleep(1500);
                var mp = f.ModsPanel; var meta = f.MetaPanel;
                var mods = f.Mods.Current;
                Check("kit-resolved", mods != null && mods.Slots.Count > 0, mods == null ? "null" : mods.Slots.Count + " slots");
                Check("panel-one-group-per-slot", OnUi(f, () => mp.SlotCount) == mods.Slots.Count, OnUi(f, () => mp.SlotCount).ToString());

                var slot = mods.Slots.First(s => s.Options.Any(o => !o.IsStock && o.Drawable != null));
                var opt = slot.Options.First(o => !o.IsStock && o.Drawable != null);
                Check("stock-listed-first", OnUi(f, () => mp.OptionLabels((int)slot.Type)).FirstOrDefault() != null && OnUi(f, () => mp.StockFirst((int)slot.Type)));

                OnUi(f, () => mp.SelectOption((int)slot.Type, opt.Index));
                Check("state-written", f.State.ModSelection.TryGetValue((int)slot.Type, out var got) && got == opt.Index);
                Check("applier-selected", WaitFor(() => slot.Selected == opt, 4000));
                var v = f.CurrentVehicle;
                bool shown = WaitFor(() =>
                {
                    bool flag; List<DrawableBase> ex;
                    return (f.Renderer.SelectionDrawableDrawFlags.TryGetValue(opt.Drawable, out flag) && flag)
                        || (f.Renderer.VehicleExtraParts.TryGetValue((uint)v.NameHash, out ex) && ex.Contains(opt.Drawable));
                }, 4000);
                Check("renderer-shows-option", shown);

                OnUi(f, () => mp.SelectOption((int)slot.Type, -1));
                Check("stock-removes-state", !f.State.ModSelection.ContainsKey((int)slot.Type));
                Check("stock-clears-applier", WaitFor(() => slot.Selected == null, 4000));

                // an option that takes stock parts off
                VehicleModSlot tslot = null; VehicleModOption topt = null;
                foreach (var s in mods.Slots) { var o = s.Options.FirstOrDefault(x => !x.IsStock && x.TurnOffBones != null && x.TurnOffBones.Count > 0); if (o != null) { tslot = s; topt = o; break; } }
                Check("found-turnoff-option", topt != null);
                if (topt != null)
                {
                    OnUi(f, () => mp.SelectOption((int)tslot.Type, topt.Index));
                    Check("hidden-parts-listed", WaitFor(() => OnUi(f, () => mp.HiddenStockLines).Any(l => l.Contains(topt.TurnOffBones[0])), 4000), string.Join("|", OnUi(f, () => mp.HiddenStockLines)));
                    string text = OnUi(f, () => { meta.Rebuild(); return meta.Text; });
                    Check("meta-has-model-name", text.Contains(topt.ModelName), topt.ModelName);
                    Check("meta-has-bone", string.IsNullOrEmpty(topt.BoneName) || text.Contains(topt.BoneName), topt.BoneName);
                    Check("meta-explains-hidden-part", text.Contains(topt.TurnOffBones[0]) && text.Contains("←"), "");
                }

                // Review focus 3: a part that is only a hash, or missing
                var other = mods.Slots.FirstOrDefault(s => s != tslot && s != slot && s.Options.Any(o => !o.IsStock && o.Drawable != null));
                var broken = mods.Slots.FirstOrDefault(s => s != tslot && s != other && s.Options.Any(o => !o.IsStock));
                if (other != null && broken != null)
                {
                    var bo = broken.Options.First(o => !o.IsStock);
                    var oo = other.Options.First(o => !o.IsStock && o.Drawable != null);
                    bo.Drawable = null; bo.ModelName = "0x1A2B3C4D"; bo.Label = null;
                    mods.Warnings.Add("part 0x1A2B3C4D has no name and no model");
                    OnUi(f, () => mp.Rebuild());
                    Check("warning-shown", OnUi(f, () => mp.WarningLines).Any(l => l.Contains("0x1A2B3C4D")));
                    bool threw = false;
                    try { OnUi(f, () => { mp.SelectOption((int)broken.Type, bo.Index); mp.SelectOption((int)other.Type, oo.Index); }); } catch { threw = true; }
                    Check("broken-part-does-not-throw", !threw);
                    Check("other-slot-still-works", WaitFor(() => other.Selected == oo, 4000));
                    Check("render-survives-broken-part", f.CurrentVehicle != null && f.Renderer != null);
                }
                else Check("two-more-slots-available", false, "vehicle has too few slots for this check");

                // reset
                OnUi(f, () => mp.ResetAll());
                Check("reset-clears-state", f.State.ModSelection.Count == 0 && !f.State.HideStockBody);
                Check("reset-clears-applier", WaitFor(() => mods.Slots.All(s => s.Selected == null), 4000));
                Check("reset-clears-hidden", WaitFor(() => f.Mods.HiddenStockParts.Count == 0, 4000));
            }
            catch (Exception ex) { Check("exception", false, ex.ToString()); }
            finally { f.BeginInvoke((Action)(() => f.Close())); }
        });
        Application.Run(f);
        pump = false; loop.Dispose();
        return fails;
    }
}
