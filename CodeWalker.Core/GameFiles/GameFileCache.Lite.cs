using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace CodeWalker.GameFiles
{
    /// <summary>
    /// "Lite" mode: lets the model viewer show textures without building the whole game file cache.
    /// Texture dictionaries are found (1) next to the model that is being viewed, (2) through the saved
    /// <see cref="TxdIndex"/> and (3) for vehicles, in the base game's vehshare dictionaries. Only the
    /// archives that actually hold a needed dictionary are opened.
    /// </summary>
    public partial class GameFileCache
    {
        /// <summary>True when texture dictionaries can be resolved (lite mode, or the full cache once it is loaded).</summary>
        public volatile bool LiteReady;

        private TxdIndex liteIndex;
        private readonly object liteSync = new object();
        private readonly Dictionary<uint, RpfFileEntry> liteExtra = new Dictionary<uint, RpfFileEntry>();   //dictionaries beside the viewed model
        private readonly Dictionary<uint, uint> liteExtraHd = new Dictionary<uint, uint>();                 //"name" -> "name+hi" beside the viewed model
        private readonly HashSet<uint> liteVehicleTxds = new HashSet<uint>();                               //vehicle dictionaries beside the model (parent: vehshare)
        private readonly Dictionary<string, RpfFile> liteRpfs = new Dictionary<string, RpfFile>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Dictionary<uint, RpfFileEntry>> liteTxdByRpf = new Dictionary<string, Dictionary<uint, RpfFileEntry>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<uint, RpfFileEntry> liteResolved = new Dictionary<uint, RpfFileEntry>();
        private bool liteResidentsStarted;
        private RpfManager liteRpfMan;

        /// <summary>True once the time of day / weather settings can be read in lite mode (see <see cref="ContentRpfMan"/>).</summary>
        public volatile bool LiteDataReady;

        /// <summary>
        /// The archive manager to read general game data (time.xml, weather.xml...) from. The full cache has its own;
        /// in lite mode it's a small one that only knows common.rpf and update.rpf.
        /// </summary>
        public RpfManager ContentRpfMan
        {
            get { return (IsInited && (RpfMan != null)) ? RpfMan : (liteRpfMan ?? RpfMan); }
        }

        private static readonly string[] vehshareNames = { "vehshare_worn", "vehshare_army", "vehshare_truck", "vehshare" }; //later ones win when a texture name repeats
        private static readonly uint vehshareHash = JenkHash.GenHash("vehshare");
        private const string vehshareRpf = "x64e.rpf\\levels\\gta5\\vehicles.rpf";


        /// <summary>True when a saved texture index for this game is available.</summary>
        public bool LiteHasIndex
        {
            get { return liteIndex != null; }
        }


        /// <summary>Makes texture lookups work without the full cache. Cheap: reads the saved index if there is one.</summary>
        public void InitLite(Action<string> updateStatus, Action<string> errorLog)
        {
            lock (liteSync)
            {
                if (LiteReady || IsInited) return;
                if (UpdateStatus == null) UpdateStatus = updateStatus ?? (s => { });
                if (ErrorLog == null) ErrorLog = errorLog ?? (s => { });
                try
                {
                    liteIndex = TxdIndex.Load(GTAFolder, GTAGen9);
                }
                catch
                {
                    liteIndex = null;
                }
                if (!IsInited) EnableDlc = true; //read the updated versions of time.xml and weather.xml, like the explorer's full cache does
                LiteReady = true;
            }
            Task.Run(() => LiteInitData());
        }

        //opens common.rpf and update.rpf only, which is enough for the time of day, weather and sky settings
        private void LiteInitData()
        {
            try
            {
                var list = new List<RpfFile>();
                lock (liteSync)
                {
                    foreach (var root in new[] { "common.rpf", "update\\update.rpf" })
                    {
                        var top = LiteOpenRpf(root);
                        if (top != null) LiteCollect(top, list);
                    }
                }
                var man = new RpfManager();
                man.Init(list, GTAGen9);
                liteRpfMan = man;
                LiteDataReady = true;
            }
            catch (Exception ex)
            {
                ErrorLog?.Invoke("Couldn't read the time and weather settings: " + ex.Message);
            }
        }
        private static void LiteCollect(RpfFile rpf, List<RpfFile> list)
        {
            list.Add(rpf);
            if (rpf.Children == null) return;
            foreach (var c in rpf.Children) LiteCollect(c, list);
        }


        /// <summary>
        /// Registers the texture dictionaries that sit in the same folder as the model being viewed
        /// ("name.ytd", "name+hi.ytd" and so on), so they are found even without an index.
        /// </summary>
        public void LiteAddSiblings(RpfFileEntry model)
        {
            var dir = model?.Parent;
            if (dir?.Files == null) return;
            bool vehicle = (model.Path ?? "").IndexOf("vehicle", StringComparison.OrdinalIgnoreCase) >= 0;
            bool startResidents = false;
            lock (liteSync)
            {
                foreach (var f in dir.Files)
                {
                    if (!f.NameLower.EndsWith(".ytd")) continue;
                    uint fh = LiteShortHash(f);
                    liteExtra[fh] = f;
                    var sn = f.GetShortNameLower();
                    if (sn.EndsWith("+hi"))
                    {
                        liteExtraHd[JenkHash.GenHash(sn.Substring(0, sn.Length - 3))] = fh;
                    }
                    else if (vehicle)
                    {
                        liteVehicleTxds.Add(fh);
                    }
                }
                if (vehicle && !liteResidentsStarted)
                {
                    liteResidentsStarted = true;
                    startResidents = true;
                }
            }
            if (startResidents)
            {
                Task.Run(() => LiteLoadResidents());
            }
        }


        /// <summary>The texture dictionary an archetype uses, from the saved index (0 if unknown).</summary>
        public uint TryGetLiteArchetypeTxd(uint archetypeHash)
        {
            uint txd = 0;
            var idx = liteIndex;
            if ((idx != null) && idx.ArchTxd.TryGetValue(archetypeHash, out txd)) return txd;
            return 0;
        }


        private void LiteLoadResidents()
        {
            try
            {
                //these are what every vehicle falls back on, and they get searched for textures by name
                foreach (var name in vehshareNames)
                {
                    var e = LiteFindYtdEntry(JenkHash.GenHash(name));
                    if (e == null) continue;
                    var ytd = new YtdFile(e);
                    if (LoadFile(ytd))
                    {
                        AddTextureLookups(ytd);
                    }
                }
            }
            catch (Exception ex)
            {
                ErrorLog?.Invoke("Couldn't load the shared vehicle textures: " + ex.Message);
            }
        }


        private RpfFileEntry LiteFindYtdEntry(uint hash)
        {
            lock (liteSync)
            {
                RpfFileEntry e;
                if (liteExtra.TryGetValue(hash, out e)) return e;
                if (liteResolved.TryGetValue(hash, out e)) return e;

                int ri;
                var idx = liteIndex;
                if ((idx != null) && idx.Ytds.TryGetValue(hash, out ri) && (ri >= 0) && (ri < idx.RpfPaths.Length))
                {
                    e = LiteLookupInRpf(idx.RpfPaths[ri], hash);
                }
                if ((e == null) && IsVehshare(hash))
                {
                    e = LiteLookupInRpf(vehshareRpf, hash); //no index yet: the base game's vehicle archive
                }
                liteResolved[hash] = e; //null is remembered too, so a missing dictionary isn't searched for every frame
                return e;
            }
        }
        //archives that were read without the RpfManager don't have their entries' name hashes filled in yet (it does that for the whole game)
        private static uint LiteShortHash(RpfFileEntry e)
        {
            if (e.ShortNameHash == 0)
            {
                var n = e.NameLower ?? "";
                int ind = n.LastIndexOf('.');
                e.ShortNameHash = JenkHash.GenHash((ind > 0) ? n.Substring(0, ind) : n);
            }
            return e.ShortNameHash;
        }
        private static bool IsVehshare(uint hash)
        {
            foreach (var n in vehshareNames)
            {
                if (JenkHash.GenHash(n) == hash) return true;
            }
            return false;
        }


        private RpfFileEntry LiteLookupInRpf(string path, uint hash)
        {
            try
            {
                var rpf = LiteOpenRpf(path);
                if (rpf?.AllEntries == null) return null;
                Dictionary<uint, RpfFileEntry> d;
                if (!liteTxdByRpf.TryGetValue(path, out d))
                {
                    d = new Dictionary<uint, RpfFileEntry>();
                    foreach (var en in rpf.AllEntries)
                    {
                        var fe = en as RpfFileEntry;
                        if ((fe != null) && fe.NameLower.EndsWith(".ytd"))
                        {
                            d[LiteShortHash(fe)] = fe;
                        }
                    }
                    liteTxdByRpf[path] = d;
                }
                RpfFileEntry res;
                d.TryGetValue(hash, out res);
                return res;
            }
            catch (Exception ex)
            {
                ErrorLog?.Invoke(path + ": " + ex.Message);
                return null;
            }
        }


        //opens the archive at a path like "update\update.rpf\dlc_patch\x\y.rpf", reading only its top level archive (and the ones inside it)
        private RpfFile LiteOpenRpf(string path)
        {
            RpfFile rpf;
            if (liteRpfs.TryGetValue(path, out rpf)) return rpf;

            int i = path.IndexOf(".rpf", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            string root = path.Substring(0, i + 4);
            if (!liteRpfs.ContainsKey(root))
            {
                RpfFile top = null;
                var full = Path.Combine(GTAFolder ?? "", root);
                if (File.Exists(full))
                {
                    try
                    {
                        top = new RpfFile(full, root);
                        top.ScanStructure(null, s => { });
                        if (top.LastException != null) top = null;
                    }
                    catch (Exception ex)
                    {
                        ErrorLog?.Invoke(root + ": " + ex.Message);
                        top = null;
                    }
                }
                liteRpfs[root] = top;
                if (top != null) LiteRegisterRpf(top);
            }
            liteRpfs.TryGetValue(path, out rpf);
            return rpf;
        }
        private void LiteRegisterRpf(RpfFile rpf)
        {
            if (!liteRpfs.ContainsKey(rpf.Path)) liteRpfs[rpf.Path] = rpf;
            if (rpf.Children == null) return;
            foreach (var c in rpf.Children)
            {
                LiteRegisterRpf(c);
            }
        }


        private uint LiteGetParent(uint hash)
        {
            var idx = liteIndex;
            uint p;
            if ((idx != null) && idx.Parents.TryGetValue(hash, out p)) return p;
            lock (liteSync)
            {
                if (liteVehicleTxds.Contains(hash) && (hash != vehshareHash)) return vehshareHash; //vehicles all share "vehshare"
            }
            return 0;
        }
        private uint LiteGetHd(uint hash)
        {
            uint hd;
            var idx = liteIndex;
            if ((idx != null) && idx.Hd.TryGetValue(hash, out hd)) return hd;
            lock (liteSync)
            {
                if (liteExtraHd.TryGetValue(hash, out hd)) return hd;
            }
            return hash;
        }



        //writes the texture index once the full cache has been built, so next time it can be used instead of scanning the game
        private void SaveTxdIndexAsync()
        {
            Task.Run(() =>
            {
                try
                {
                    var key = TxdIndex.ComputeKey(GTAFolder, GTAGen9);
                    if (key == null) return;
                    if (TxdIndex.IsCurrent(key)) return;
                    var idx = BuildTxdIndex(key);
                    if (idx == null) return;
                    idx.Save();
                    UpdateStatus?.Invoke("Texture index saved (" + idx.Ytds.Count + " texture dictionaries)");
                }
                catch (Exception ex)
                {
                    ErrorLog?.Invoke("Couldn't save the texture index: " + ex.Message);
                }
            });
        }
        private TxdIndex BuildTxdIndex(string key)
        {
            var ytds = YtdDict;
            if ((ytds == null) || string.IsNullOrEmpty(GTAFolder)) return null;
            var gameRoot = GTAFolder.TrimEnd('\\', '/') + "\\";

            var idx = new TxdIndex();
            idx.Key = key;
            var paths = new List<string>();
            var pathIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var kvp in ytds)
            {
                var rpf = kvp.Value?.File;
                if (rpf == null) continue;

                //the path of the archive relative to the game folder (the explorer can also hold archives from other folders)
                var top = rpf;
                while (top.Parent != null) top = top.Parent;
                var phys = top.FilePath;
                if (string.IsNullOrEmpty(phys) || !phys.StartsWith(gameRoot, StringComparison.OrdinalIgnoreCase)) continue;
                var rel = phys.Substring(gameRoot.Length);
                if (rel.StartsWith("mods\\", StringComparison.OrdinalIgnoreCase)) continue;
                if (!rpf.Path.StartsWith(top.Path, StringComparison.OrdinalIgnoreCase)) continue;
                rel += rpf.Path.Substring(top.Path.Length);

                int pi;
                if (!pathIndex.TryGetValue(rel, out pi))
                {
                    pi = paths.Count;
                    paths.Add(rel);
                    pathIndex[rel] = pi;
                }
                idx.Ytds[kvp.Key] = pi;
            }
            idx.RpfPaths = paths.ToArray();

            var parents = textureParents;
            if (parents != null)
            {
                foreach (var kvp in parents) idx.Parents[kvp.Key] = kvp.Value;
            }
            var hd = hdtexturelookup;
            if (hd != null)
            {
                foreach (var kvp in hd) idx.Hd[kvp.Key] = kvp.Value;
            }
            foreach (var kvp in archetypeDict)
            {
                uint txd = (kvp.Value != null) ? (uint)kvp.Value.TextureDict.Hash : 0u;
                if ((txd != 0) && (txd != kvp.Key)) idx.ArchTxd[kvp.Key] = txd;
            }
            return idx;
        }

    }
}
