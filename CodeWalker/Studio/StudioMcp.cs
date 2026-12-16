using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CodeWalker.Mcp;

namespace CodeWalker.Studio
{
    /// <summary>
    /// MCP tools for the Studio window: look at its state, open it, pick a vehicle, set a variant (paint, mods, wheels, LOD, view mode...).
    /// They only read and write StudioState and call SelectVehicle, the same things the panels do; every call runs on the UI thread.
    /// </summary>
    public static class StudioMcp
    {
        /// <param name="get">The open Studio window, or null.</param>
        /// <param name="open">Opens (or brings forward) the window and returns it; runs on the UI thread itself.</param>
        /// <param name="ui">Runs a function on the UI thread and returns its result.</param>
        public static void Register(McpServer mcp, Func<StudioForm> get, Func<StudioForm> open, Func<Func<object>, object> ui)
        {
            Func<string, string, Dictionary<string, object>> S = McpSchema.Prop;

            mcp.AddTool("studio_state",
                "State of the Studio window (vehicle viewer): whether it is open, the selected vehicle and whether it has loaded, paint ids, mod selection, wheel, " +
                "detail level, view mode, hidden parts, how many vehicles the catalog lists, and warnings found while resolving the mod kit.",
                McpSchema.Obj(), a => Safe(() => McpToolResult.FromJson(ui(() => StateOf(get())))));

            mcp.AddTool("studio_open",
                "Open the Studio window (or bring it forward) and return its state. The window shares CodeWalker's game cache. Use screenshot(window='Studio') to see it.",
                McpSchema.Obj(), a => Safe(() => McpToolResult.FromJson(ui(() => StateOf(open())))));

            mcp.AddTool("studio_select_vehicle",
                "Show a vehicle in the Studio window by model name (e.g. adder, sultan). Waits until the model has loaded (wait_ms, default 20000). " +
                "The paint / mods / wheel choices are cleared when the model changes; the view mode and detail level stay.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "name", S("string", "Vehicle model name") },
                    { "wait_ms", S("integer", "How long to wait for the load (default 20000, max 60000)") },
                }, "name"), a => Safe(() => Select(get, ui, a)));

            mcp.AddTool("studio_set",
                "Set one variant value in the Studio window. key: primary | secondary | pearl | wheel | interior | dash (paint id from the game's colour table, or none), " +
                "livery (index), wheelindex (position in the wheel list, or none), mod:<slot number> (option index, or none = stock), lod (hi | base), hidestock (true|false), " +
                "finish (Classic|Matte|Chrome|Worn|Metal), mode (Solid|Wireframe|Material|Rendered). Returns the new state, or an error text and changes nothing.",
                McpSchema.Obj(new Dictionary<string, object> {
                    { "key", S("string", "What to set (see the tool description)") },
                    { "value", S("string", "The new value; 'none' clears an id") },
                }, "key", "value"), a => Safe(() => Set(get, ui, a)));
        }

        private static McpToolResult Safe(Func<McpToolResult> f)
        {
            try { return f(); }
            catch (Exception ex) { return McpToolResult.Error(ex.Message); }
        }

        private static McpToolResult Select(Func<StudioForm> get, Func<Func<object>, object> ui, McpArgs a)
        {
            string name = (a.GetString("name") ?? "").Trim();
            if (name.Length == 0) return McpToolResult.Error("name is required (a vehicle model name such as adder)");
            int wait = Math.Max(1000, Math.Min(60000, a.GetInt("wait_ms", 20000)));
            var f = get();
            if (f == null) return McpToolResult.Error("The Studio window is not open; call studio_open first");

            string lower = name.ToLowerInvariant();
            var done = new ManualResetEvent(false);
            string failure = null;
            Action<CodeWalker.World.Vehicle> loaded = v => { if (string.Equals(v?.Name, lower, StringComparison.OrdinalIgnoreCase)) done.Set(); };
            Action<string, string> failed = (n, why) => { if (string.Equals(n, lower, StringComparison.OrdinalIgnoreCase)) { failure = why; done.Set(); } };
            f.VehicleLoaded += loaded;
            f.VehicleLoadFailed += failed;
            try
            {
                ui(() => { f.SelectVehicle(lower); return null; });
                if (!done.WaitOne(wait)) return McpToolResult.Error("Timed out after " + wait + " ms waiting for " + name + " to load");
                if (failure != null) return McpToolResult.Error(name + ": " + failure);
            }
            finally { f.VehicleLoaded -= loaded; f.VehicleLoadFailed -= failed; }
            return McpToolResult.FromJson(ui(() => StateOf(f)));
        }

        private static McpToolResult Set(Func<StudioForm> get, Func<Func<object>, object> ui, McpArgs a)
        {
            string key = a.GetString("key");
            string value = a.GetString("value");
            if (string.IsNullOrWhiteSpace(key)) return McpToolResult.Error("key is required");
            var f = get();
            if (f == null) return McpToolResult.Error("The Studio window is not open; call studio_open first");

            string error = null;
            var result = ui(() =>
            {
                string err;
                if (!f.State.TrySet(key, value ?? "", out err)) { error = err; return null; }
                return StateOf(f);
            });
            if (error != null) return McpToolResult.Error(error);
            return McpToolResult.FromJson(result);
        }

        /// <summary>What studio_state reports. Call on the UI thread.</summary>
        public static Dictionary<string, object> StateOf(StudioForm f)
        {
            if (f == null || f.IsDisposed) return new Dictionary<string, object> { { "open", false } };
            var d = f.State.ToDictionary();
            d["open"] = true;
            var v = f.CurrentVehicle;
            d["vehicleLoaded"] = v?.Name;
            d["vehicleMeta"] = v?.InitData != null;
            d["catalogReady"] = f.Catalog.Ready;
            d["catalogCount"] = f.Catalog.Entries.Count;
            d["wheelCount"] = f.Wheels.Count;
            d["status"] = f.StatusText;
            var warnings = new List<string>();
            var mods = f.Mods.Current;
            if (mods != null) warnings.AddRange(mods.Warnings);
            d["warnings"] = warnings;
            d["modSlots"] = (mods == null) ? new List<object>() : mods.Slots.Select(s => (object)new Dictionary<string, object> {
                { "type", (int)s.Type }, { "name", s.Name }, { "options", s.Options.Count(o => !o.IsStock) } }).ToList();
            d["hiddenStockParts"] = f.Mods.HiddenStockParts.ToList();
            return d;
        }
    }
}
