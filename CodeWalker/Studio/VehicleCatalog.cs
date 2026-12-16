using System;
using System.Collections.Generic;
using System.Linq;
using CodeWalker.GameFiles;

namespace CodeWalker.Studio
{
    public class VehicleEntry
    {
        public string Name;          //model name, lower case
        public string Make;          //display make ("Truffade"), falls back to the raw key
        public string DisplayName;   //display name ("Adder"), falls back to gameName
        public string VehicleClass;  //"VC_SUPER" etc, may be empty
        public string Source;        //"game" for now: VehiclesInitDict doesn't record which archive an entry came from
    }

    /// <summary>
    /// The list of vehicles the browser shows. Built once on the data loop from the shared cache's
    /// VehiclesInitDict, published as an immutable snapshot so the UI thread never waits for it.
    /// </summary>
    public class VehicleCatalog
    {
        private static readonly IReadOnlyList<VehicleEntry> Empty = new VehicleEntry[0];

        private readonly GameFileCache gfc;
        private readonly object sync = new object();
        private volatile IReadOnlyList<VehicleEntry> entries = Empty;
        private volatile bool ready;
        private bool scheduled;
        private bool waitingForCache;

        public VehicleCatalog(GameFileCache gfc) { this.gfc = gfc; }

        public IReadOnlyList<VehicleEntry> Entries { get { return entries; } }
        public bool Ready { get { return ready; } }
        public Action<string> ErrorLog;
        /// <summary>Raised (on a data loop thread) each time a new snapshot is published.</summary>
        public event Action Updated;

        /// <summary>Starts building when the cache is ready (immediately, or when it fires Inited). Safe to call repeatedly.</summary>
        public void BuildAsync(DataLoop loop)
        {
            var part = loop.Partition("studio-catalog");
            lock (sync)
            {
                if (ready || scheduled) return;
                if (!gfc.IsInited)
                {
                    if (waitingForCache) return;
                    waitingForCache = true;
                    Action onInited = null;
                    onInited = () => { gfc.Inited -= onInited; lock (sync) { waitingForCache = false; } BuildAsync(loop); };
                    gfc.Inited += onInited;
                    if (!gfc.IsInited) return;     //the cache may have finished between the check and the subscription
                    gfc.Inited -= onInited;
                    waitingForCache = false;
                }
                scheduled = true;
            }
            part.Post(Build, "studio-catalog-build");
        }

        /// <summary>Replaces the list directly (used for hand-made lists, e.g. in tests, and later for non-game sources).</summary>
        public void Publish(IReadOnlyList<VehicleEntry> list)
        {
            entries = list ?? Empty;
            lock (sync) { scheduled = false; ready = true; }
            var h = Updated;
            if (h != null) h();
        }

        private void Build()
        {
            var list = new List<VehicleEntry>();
            try
            {
                var dict = gfc.VehiclesInitDict;
                if (dict != null)
                {
                    foreach (var vid in dict.Values.ToList())
                    {
                        if (vid == null || string.IsNullOrEmpty(vid.modelName)) continue;
                        list.Add(new VehicleEntry
                        {
                            Name = vid.modelName.ToLowerInvariant(),
                            Make = Text(vid.vehicleMakeName),
                            DisplayName = Text(vid.gameName),
                            VehicleClass = vid.vehicleClass ?? "",
                            Source = "game",
                        });
                    }
                }
            }
            catch (Exception ex) { ErrorLog?.Invoke("VehicleCatalog: " + ex.Message); }

            list = list.GroupBy(e => e.Name).Select(g => g.First()).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
            Publish(list);
        }

        private static string Text(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            var s = GlobalText.TryGetString(JenkHash.GenHash(key.ToLowerInvariant()));
            return (string.IsNullOrEmpty(s) || s == "NULL") ? key : s;
        }

        public static IEnumerable<VehicleEntry> Filter(IEnumerable<VehicleEntry> all, string text, string vehicleClass)
        {
            text = (text ?? "").Trim();
            bool anyText = text.Length > 0;
            bool anyClass = !string.IsNullOrEmpty(vehicleClass);
            return all.Where(e =>
                (!anyClass || string.Equals(e.VehicleClass, vehicleClass, StringComparison.OrdinalIgnoreCase)) &&
                (!anyText || Has(e.Name, text) || Has(e.Make, text) || Has(e.DisplayName, text)));
        }

        private static bool Has(string s, string t) { return (s != null) && (s.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0); }
    }
}
