using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CodeWalker.Project
{
    public enum MissingKind
    {
        Archetype,          //an entity uses an archetype that no ytyp (project or game) defines
        Model,              //an archetype's drawable / fragment / drawable dictionary isn't in the project or the game files
        TextureDictionary,  //an archetype's texture dictionary isn't in the project or the game files
        YtypDependency,     //a ytyp lists another ytyp it needs that isn't there
        Texture,            //a texture a model of the project asks for, found neither in the model, its txd, the txd's parents nor anywhere else
    }

    public class MissingAsset
    {
        public MissingKind Kind;
        public uint Hash;
        public string Name;       //name without extension, or hash_XXXXXXXX when the hash has no known name
        public string FileName;   //what to look for: "name.ydr", "name.ytd"...
        public string Detail;     //who needs it
        public int UseCount;      //entities (archetypes) or archetypes (models, texture dictionaries) that need it
        public object Target;     //first user of it: an entity, an archetype or a ytyp file, so selecting the entry can show it
        public List<string> UsedBy = new List<string>();
    }

    /// <summary>Where the scanner asks whether something exists: the project's own files first, then the game's.</summary>
    public interface IAssetLookup
    {
        Archetype GetArchetype(uint hash);
        bool HasFile(GameFileType type, uint hash);
        bool HasYtyp(uint nameHash);
    }

    public class GameFileCacheAssetLookup : IAssetLookup
    {
        private readonly GameFileCache cache;
        private readonly IEnumerable<YtypFile> projectYtyps;
        public GameFileCacheAssetLookup(GameFileCache cache, IEnumerable<YtypFile> projectYtyps)
        {
            this.cache = cache;
            this.projectYtyps = projectYtyps;
        }
        public Archetype GetArchetype(uint hash)
        {
            return cache.GetArchetype(hash);
        }
        public bool HasFile(GameFileType type, uint hash)
        {
            if (cache.HasProjectFile(hash, type)) return true;
            switch (type)
            {
                case GameFileType.Ydr: return cache.GetYdrEntry(hash) != null;
                case GameFileType.Yft: return cache.GetYftEntry(hash) != null;
                case GameFileType.Ydd: return cache.GetYddEntry(hash) != null;
                case GameFileType.Ytd: return cache.GetYtdEntry(hash) != null;
            }
            return false;
        }
        public bool HasYtyp(uint nameHash)
        {
            if ((cache.YtypDict != null) && cache.YtypDict.ContainsKey(nameHash)) return true;
            foreach (var y in projectYtyps) if (y.NameHash == nameHash) return true;
            return false;
        }
    }

    public static class MissingAssetScanner
    {
        private static string FileNameOf(GameFile f)
        {
            var n = f.RpfFileEntry?.Name;
            return string.IsNullOrEmpty(n) ? f.Name : n;
        }
        private static string NameOf(uint hash)
        {
            var s = JenkIndex.TryGetString(hash);
            return string.IsNullOrEmpty(s) ? "hash_" + hash.ToString("X8") : s;
        }

        /// <summary>What the project refers to that can't be found: archetypes used by entities of the project's ymaps, and the models and
        /// texture dictionaries of those archetypes and of the project's ytyp archetypes.</summary>
        public static List<MissingAsset> Scan(IEnumerable<YmapFile> ymaps, IEnumerable<YtypFile> ytyps, IAssetLookup lookup, List<Archetype> archetypesOut = null)
        {
            var res = new List<MissingAsset>();
            var missingArch = new Dictionary<uint, MissingAsset>();
            var resolved = new Dictionary<uint, Archetype>(); //archetypes that exist, looked up once each
            var missingModel = new Dictionary<ulong, MissingAsset>();
            var missingTxd = new Dictionary<uint, MissingAsset>();
            var seenArch = new HashSet<Archetype>();
            var archetypes = new List<Archetype>();

            Action<Archetype> addArch = null;
            addArch = a =>
            {
                if ((a == null) || !seenArch.Add(a)) return;
                archetypes.Add(a);
                var mlo = a as MloArchetype;
                if (mlo?.entities != null)
                {
                    foreach (var me in mlo.entities)
                    {
                        if (me == null) continue;
                        addArch(UseArchetype(me._Data.archetypeName.Hash, me, "interior of " + a.Name, lookup, missingArch, resolved));
                    }
                }
            };

            if (ytyps != null)
            {
                foreach (var ytyp in ytyps)
                {
                    if (ytyp?.AllArchetypes == null) continue;
                    foreach (var a in ytyp.AllArchetypes) addArch(a);
                }
            }
            if (ymaps != null)
            {
                foreach (var ymap in ymaps)
                {
                    if (ymap?.AllEntities == null) continue;
                    string ymapName = FileNameOf(ymap);
                    foreach (var ent in ymap.AllEntities)
                    {
                        if (ent == null) continue;
                        uint h = ent._CEntityDef.archetypeName.Hash;
                        //only whether it exists: the archetypes of the game's own map are not the project's to check (the ones of the
                        //project's ytyps are checked through the ytyps)
                        UseArchetype(h, ent, ymapName, lookup, missingArch, resolved);
                    }
                }
            }

            foreach (var a in archetypes)
            {
                var def = a._BaseArchetypeDef;
                uint asset = def.assetName.Hash;
                if (asset == 0) asset = a.Hash;
                GameFileType mtype;
                uint mhash;
                switch (def.assetType)
                {
                    case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_FRAGMENT: mtype = GameFileType.Yft; mhash = asset; break;
                    case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_DRAWABLEDICTIONARY: mtype = GameFileType.Ydd; mhash = def.drawableDictionary.Hash; break;
                    case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_DRAWABLE: mtype = GameFileType.Ydr; mhash = asset; break;
                    default: continue; //assetless / uninitialised archetypes have no model
                }
                bool haveModel = true;
                if (mhash != 0)
                {
                    haveModel = lookup.HasFile(mtype, mhash);
                    if (!haveModel && (mtype == GameFileType.Ydr)) haveModel = lookup.HasFile(GameFileType.Yft, mhash); //some drawables are fragments
                    if (!haveModel && (mtype == GameFileType.Yft)) haveModel = lookup.HasFile(GameFileType.Ydr, mhash);
                    if (!haveModel)
                    {
                        ulong key = ((ulong)mtype << 32) | mhash;
                        Add(missingModel, key, () => new MissingAsset
                        {
                            Kind = MissingKind.Model,
                            Hash = mhash,
                            Name = NameOf(mhash),
                            FileName = NameOf(mhash) + "." + mtype.ToString().ToLowerInvariant(),
                            Target = a,
                        }, a.Name);
                    }
                }

                uint txd = def.textureDictionary.Hash;
                if (txd != 0)
                {
                    bool embedded = haveModel && (txd == asset) && (mtype != GameFileType.Ydd); //a model's own textures live inside it
                    if (!embedded && !lookup.HasFile(GameFileType.Ytd, txd))
                    {
                        Add(missingTxd, txd, () => new MissingAsset
                        {
                            Kind = MissingKind.TextureDictionary,
                            Hash = txd,
                            Name = NameOf(txd),
                            FileName = NameOf(txd) + ".ytd",
                            Target = a,
                        }, a.Name);
                    }
                }
            }

            if (ytyps != null)
            {
                foreach (var ytyp in ytyps)
                {
                    if (ytyp?.Dependencies == null) continue;
                    foreach (var dep in ytyp.Dependencies)
                    {
                        if ((dep == 0) || lookup.HasYtyp(dep)) continue;
                        var ma = new MissingAsset
                        {
                            Kind = MissingKind.YtypDependency,
                            Hash = dep,
                            Name = NameOf(dep),
                            FileName = NameOf(dep) + ".ytyp",
                            Target = ytyp,
                            UseCount = 1,
                            Detail = "needed by " + FileNameOf(ytyp),
                        };
                        res.Add(ma);
                    }
                }
            }

            if (archetypesOut != null) archetypesOut.AddRange(archetypes);
            res.AddRange(missingArch.Values.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase));
            res.AddRange(missingModel.Values.OrderBy(m => m.FileName, StringComparer.OrdinalIgnoreCase));
            res.AddRange(missingTxd.Values.OrderBy(m => m.FileName, StringComparer.OrdinalIgnoreCase));
            foreach (var m in res)
            {
                if (m.Kind == MissingKind.Archetype) m.Detail = Describe(m, "entit", "y", "ies");
                else if (m.Kind != MissingKind.YtypDependency) m.Detail = Describe(m, "archetype", "", "s");
            }
            return res;
        }

        /// <summary>
        /// The textures that the project's own models ask for and can't get. Opens every model of the project that one of the archetypes uses
        /// (waiting for the cache to load them), so this belongs on a worker thread. progress(done, total) is called after each model.
        /// </summary>
        public static List<MissingAsset> ScanModelTextures(IEnumerable<Archetype> archetypes, GameFileCache cache, Action<int, int> progress, Func<bool> cancelled)
        {
            var groups = new Dictionary<string, List<Archetype>>();
            var order = new List<string>();
            var info = new Dictionary<string, Tuple<GameFileType, uint, uint>>();
            foreach (var a in archetypes)
            {
                var def = a._BaseArchetypeDef;
                uint asset = def.assetName.Hash;
                if (asset == 0) asset = a.Hash;
                GameFileType type;
                uint mhash;
                switch (def.assetType)
                {
                    case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_FRAGMENT: type = GameFileType.Yft; mhash = asset; break;
                    case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_DRAWABLEDICTIONARY: type = GameFileType.Ydd; mhash = def.drawableDictionary.Hash; break;
                    case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_DRAWABLE: type = GameFileType.Ydr; mhash = asset; break;
                    default: continue;
                }
                if (mhash == 0) continue;
                if (!cache.HasProjectFile(mhash, type))
                {
                    //a drawable may be a fragment and the other way round
                    if ((type == GameFileType.Ydr) && cache.HasProjectFile(mhash, GameFileType.Yft)) type = GameFileType.Yft;
                    else if ((type == GameFileType.Yft) && cache.HasProjectFile(mhash, GameFileType.Ydr)) type = GameFileType.Ydr;
                    else continue; //not the project's model: the game's models are not this project's problem
                }
                uint txd = def.textureDictionary.Hash;
                if (txd == 0) txd = asset;
                string key = type + ":" + mhash + ":" + txd;
                List<Archetype> l;
                if (!groups.TryGetValue(key, out l))
                {
                    l = new List<Archetype>();
                    groups[key] = l;
                    order.Add(key);
                    info[key] = Tuple.Create(type, mhash, txd);
                }
                l.Add(a);
            }

            var missing = new Dictionary<string, MissingAsset>(StringComparer.OrdinalIgnoreCase);

            void process(string key, GameFile model)
            {
                var inf = info[key];
                var users = groups[key];
                try
                {
                    var chain = ModelTextureResolver.GetTxdChain(inf.Item3, cache);
                    var ytds = new List<YtdFile>();
                    foreach (var h in chain)
                    {
                        YtdFile y = null;
                        if (cache.HasProjectFile(h, GameFileType.Ytd) || (cache.GetYtdEntry(h) != null)) y = (YtdFile)WaitFor(() => cache.GetYtd(h), cancelled);
                        ytds.Add(y);
                    }
                    foreach (var tx in ModelTextureResolver.Resolve(model, chain, ytds, cache))
                    {
                        if (!tx.Missing) continue;
                        MissingAsset m;
                        if (!missing.TryGetValue(tx.Name, out m))
                        {
                            m = new MissingAsset
                            {
                                Kind = MissingKind.Texture,
                                Hash = JenkHash.GenHash((tx.Name ?? "").ToLowerInvariant()),
                                Name = tx.Name,
                                FileName = tx.Name,
                                Target = users[0],
                            };
                            missing[tx.Name] = m;
                        }
                        m.UseCount++;
                        if (m.UsedBy.Count < 4) m.UsedBy.Add(users[0].Name + (chain.Count > 0 ? " [" + ModelTextureResolver.HashName(chain[0]) + ".ytd]" : ""));
                    }
                }
                catch (Exception)
                {
                    //a model that doesn't parse is a problem of its own: skip it
                }
            }

            PrefetchTxdChains(info.Values.Select(v => v.Item3), cache, cancelled);
            LoadInOrder(order, key => GetModel(cache, info[key].Item1, info[key].Item2), process, d => progress?.Invoke(d, order.Count), cancelled);
            var res = missing.Values.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var m in res) m.Detail = Describe(m, "model", "", "s");
            return res;
        }

        /// <summary>
        /// Gets the files one after another, in order, but with a window of them requested ahead. The cache's worker threads load them in parallel, so asking
        /// for a file, waiting for it and only then asking for the next leaves every worker but one idle (and every wait is a poll).
        /// get() returns the file (null: there is none), process() is called for the ones that arrived, in the order of the list;
        /// a file that takes over 20 s is skipped. progress(done) is called after each one.
        /// </summary>
        internal static void LoadInOrder<T>(IList<T> items, Func<T, GameFile> get, Action<T, GameFile> process, Action<int> progress, Func<bool> cancelled, int window = 32)
        {
            var active = new List<KeyValuePair<T, DateTime>>(); //the item, when it was first asked for
            int next = 0, done = 0;
            while ((next < items.Count) || (active.Count > 0))
            {
                if ((cancelled != null) && cancelled()) break;
                while ((active.Count < window) && (next < items.Count)) active.Add(new KeyValuePair<T, DateTime>(items[next++], DateTime.UtcNow));

                bool progressed = false;
                while (active.Count > 0)
                {
                    var head = active[0];
                    GameFile f = null;
                    try { f = get(head.Key); } catch (Exception) { }
                    bool give = (f == null) || ((DateTime.UtcNow - head.Value).TotalSeconds > 20); //not there at all, or taking too long
                    if (!give && !ModelTextureResolver.Ready(f)) break; //still loading: the others in the window keep loading meanwhile
                    active.RemoveAt(0);
                    if (!give)
                    {
                        try { process(head.Key, f); } catch (Exception) { } //a file that doesn't parse is a problem of its own: skip it
                    }
                    progress?.Invoke(++done);
                    progressed = true;
                }
                if (active.Count == 0) continue;
                //keep every request of the window alive (the cache only queues a few loads at a time, the rest has to ask again)
                for (int i = 1; i < active.Count; i++)
                {
                    try { get(active[i].Key); } catch (Exception) { }
                }
                if (!progressed) System.Threading.Thread.Sleep(2);
            }
        }

        /// <summary>
        /// Asks the cache for the texture dictionaries that the models use (and their parents) a window at a time, so that they load in parallel.
        /// Left to the models, each one is only asked for when the first model that needs it is looked at, and then waited for alone:
        /// with a few hundred big dictionaries that was most of the time of the whole check.
        /// </summary>
        internal static void PrefetchTxdChains(IEnumerable<uint> txds, GameFileCache cache, Func<bool> cancelled)
        {
            var seen = new HashSet<uint>();
            var list = new List<uint>();
            foreach (var txd in txds)
            {
                foreach (var h in ModelTextureResolver.GetTxdChain(txd, cache))
                {
                    if (!seen.Add(h)) continue;
                    if (cache.HasProjectFile(h, GameFileType.Ytd) || (cache.GetYtdEntry(h) != null)) list.Add(h);
                }
            }
            LoadInOrder(list, h => cache.GetYtd(h), (h, f) => { }, null, cancelled, 16);
        }

        internal static GameFile GetModel(GameFileCache cache, GameFileType type, uint hash)
        {
            switch (type)
            {
                case GameFileType.Ydr: return cache.GetYdr(hash);
                case GameFileType.Yft: return cache.GetYft(hash);
                case GameFileType.Ydd: return cache.GetYdd(hash);
            }
            return null;
        }

        //asks the cache for a file until it is loaded (it loads on its own thread); null when it takes too long
        internal static GameFile WaitFor(Func<GameFile> get, Func<bool> cancelled)
        {
            var started = DateTime.UtcNow;
            while (true)
            {
                var f = get();
                if (f == null) return null;
                if (ModelTextureResolver.Ready(f)) return f;
                if ((cancelled != null) && cancelled()) return null;
                if ((DateTime.UtcNow - started).TotalSeconds > 20) return null;
                System.Threading.Thread.Sleep(5);
            }
        }

        private static string Describe(MissingAsset m, string word, string one, string many)
        {
            string noun = (m.UseCount == 1) ? word + one : word + many;
            string first = string.Join(", ", m.UsedBy.Take(3));
            if (m.UseCount > 3) first += "...";
            return "used by " + m.UseCount + " " + noun + ((first.Length > 0) ? ": " + first : "");
        }

        private static void Add<TKey>(Dictionary<TKey, MissingAsset> dict, TKey key, Func<MissingAsset> create, string user)
        {
            MissingAsset m;
            if (!dict.TryGetValue(key, out m))
            {
                m = create();
                dict[key] = m;
            }
            m.UseCount++;
            if (m.UsedBy.Count < 4) m.UsedBy.Add(user);
        }

        //entity (ymap or interior) -> archetype; remembers the ones that don't exist. Returns the archetype when it does.
        private static Archetype UseArchetype(uint hash, object user, string where, IAssetLookup lookup, Dictionary<uint, MissingAsset> missing, Dictionary<uint, Archetype> resolved)
        {
            if (hash == 0) return null;
            MissingAsset m;
            if (missing.TryGetValue(hash, out m))
            {
                m.UseCount++;
                if ((m.UsedBy.Count < 4) && !m.UsedBy.Contains(where)) m.UsedBy.Add(where);
                return null;
            }
            Archetype arch;
            if (resolved.TryGetValue(hash, out arch)) return arch;
            arch = (user as YmapEntityDef)?.Archetype ?? lookup.GetArchetype(hash);
            if (arch != null)
            {
                resolved[hash] = arch;
                return arch;
            }
            missing[hash] = new MissingAsset
            {
                Kind = MissingKind.Archetype,
                Hash = hash,
                Name = NameOf(hash),
                FileName = NameOf(hash) + ".ytyp",
                Target = user,
                UseCount = 1,
                UsedBy = new List<string> { where },
            };
            return null;
        }
    }
}
