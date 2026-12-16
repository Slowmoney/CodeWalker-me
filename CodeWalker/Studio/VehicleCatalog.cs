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
        public string Source;        //"game" (VehiclesInitDict doesn't record which archive an entry came from) or "project" (a .yft of the open project)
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

        /// <summary>Model names of the vehicles in the open project (a pack opened in Project form). Read on the caller's thread by <see cref="RefreshProject"/>.</summary>
        public Func<IEnumerable<string>> ProjectSource;
        private IReadOnlyList<VehicleEntry> gameEntries = Empty;
        private string[] projectNames = new string[0];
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
            lock (sync)
            {
                gameEntries = list ?? Empty;
                entries = Combine();
                scheduled = false; ready = true;
            }
            var h = Updated;
            if (h != null) h();
        }

        /// <summary>
        /// Re-reads <see cref="ProjectSource"/> and adds the project's vehicles to the list (a name the game already has is not listed twice).
        /// Cheap; call it when the window comes to the front. Returns true when the project's vehicles changed. Raises Updated then.
        /// </summary>
        public bool RefreshProject()
        {
            var src = ProjectSource;
            if (src == null) return false;
            string[] names;
            try { names = (src() ?? new string[0]).Where(n => !string.IsNullOrEmpty(n)).Select(n => n.ToLowerInvariant()).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray(); }
            catch (Exception ex) { ErrorLog?.Invoke("Project vehicles: " + ex.Message); return false; }
            lock (sync)
            {
                if (names.SequenceEqual(projectNames)) return false;
                projectNames = names;
                if (!ready) return true;            //the first Publish takes them in
                entries = Combine();
            }
            var h = Updated;
            if (h != null) h();
            return true;
        }

        /// <summary>True when this model name is one of the open project's vehicles.</summary>
        public bool IsProject(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            lock (sync) return Array.IndexOf(projectNames, name.ToLowerInvariant()) >= 0;
        }

        private IReadOnlyList<VehicleEntry> Combine()      //call under sync
        {
            if (projectNames.Length == 0) return gameEntries;
            var have = new HashSet<string>(gameEntries.Select(e => e.Name), StringComparer.OrdinalIgnoreCase);
            var all = gameEntries.ToList();
            foreach (var n in projectNames)
                if (!have.Contains(n)) all.Add(new VehicleEntry { Name = n, Make = "(проект)", DisplayName = n, VehicleClass = "", Source = "project" });
            return all.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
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
