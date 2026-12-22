using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace CodeWalker.Project
{
    /// <summary>One order file of interiors (content.xml: INTERIOR_PROXY_ORDER_FILE)</summary>
    public class MloProxyOrder
    {
        public string Path;
        public int StartFrom = -1;
        public List<string> Names = new List<string>();
    }

    /// <summary>
    /// What the game reads of a DLC besides the map files themselves: _manifest.ymf and content.xml. The project doesn't hold them, so they are
    /// looked for next to the project's files (the folder and the 4 folders above it).
    /// </summary>
    public class MloSources
    {
        public List<YmfFile> Manifests = new List<YmfFile>();
        public List<string> ManifestPaths = new List<string>();
        public List<string> ContentPaths = new List<string>();
        public Dictionary<uint, string> RequestedYtyps = new Dictionary<uint, string>();   //DLC_ITYP_REQUEST: ytyp name hash -> content.xml
        public List<MloProxyOrder> ProxyOrders = new List<MloProxyOrder>();
        public HashSet<uint> TimecycleMods = new HashSet<uint>();   //the modifiers of the TIMECYCLEMOD_FILE files of the DLC (and timecycle_mods*.xml next to the project)

        private void ReadTimecycle(string path)
        {
            try { ReadTimecycleDoc(XDocument.Load(path)); }
            catch (Exception) { }
        }

        private void ReadTimecycleDoc(XDocument doc)
        {
            foreach (var m in doc.Descendants("modifier"))
            {
                var nm = m.Attribute("name")?.Value;
                if (!string.IsNullOrWhiteSpace(nm)) TimecycleMods.Add(JenkHash.GenHash(nm.Trim().ToLowerInvariant()));
            }
        }

        private static XDocument ParseBytes(byte[] data)
        {
            using (var ms = new MemoryStream(data)) return XDocument.Load(ms);
        }

        /// <summary>
        /// What the project's own archives hold: a DLC is made of archives (dlc.rpf with content.xml, the nested ones with _manifest.ymf, the timecycle files...),
        /// and the game reads all of it. The project's files are inside them, so they are looked into too.
        /// </summary>
        public void AddFromRpfs(IEnumerable<string> projectPaths)
        {
            var rpfs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in projectPaths)
            {
                string rpf, inner;
                if (!string.IsNullOrEmpty(p) && ProjectRpf.TrySplit(p, out rpf, out inner)) rpfs.Add(rpf);
            }
            foreach (var rpf in rpfs)
            {
                List<string> found;
                try
                {
                    found = ProjectRpf.EnumerateFiles(rpf, n =>
                        n.Equals("_manifest.ymf", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".meta", StringComparison.OrdinalIgnoreCase));
                }
                catch (Exception) { continue; }
                var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   //this archive's files by name (the order files are looked for next to content.xml)
                foreach (var vp in found)
                {
                    string name = Path.GetFileName(vp);
                    if (!byName.ContainsKey(name)) byName[name] = vp;
                    if (name.Equals("_manifest.ymf", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            var ymf = new YmfFile();
                            ymf.Load(ProjectRpf.ReadAllBytes(vp), null);
                            if (ymf.Pso != null) { Manifests.Add(ymf); ManifestPaths.Add(vp); }
                        }
                        catch (Exception) { }
                    }
                    else if (name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && ((vp.IndexOf("\\timecycle\\", StringComparison.OrdinalIgnoreCase) >= 0) || name.StartsWith("timecycle_mods", StringComparison.OrdinalIgnoreCase)))
                    {
                        try { ReadTimecycleDoc(ParseBytes(ProjectRpf.ReadAllBytes(vp))); } catch (Exception) { }
                    }
                }
                foreach (var vp in found.Where(v => Path.GetFileName(v).Equals("content.xml", StringComparison.OrdinalIgnoreCase)))
                {
                    try
                    {
                        ReadContentDoc(ParseBytes(ProjectRpf.ReadAllBytes(vp)), vp, name =>
                        {
                            string fp;
                            if (!byName.TryGetValue(name, out fp)) return null;
                            try { return Tuple.Create(fp, ParseBytes(ProjectRpf.ReadAllBytes(fp))); } catch (Exception) { return null; }
                        });
                    }
                    catch (Exception) { }
                }
            }
        }

        public static MloSources Find(IEnumerable<string> filePaths)
        {
            var s = new MloSources();
            var dirs = new List<string>();
            foreach (var f in filePaths)
            {
                if (string.IsNullOrEmpty(f)) continue;
                string d = null;
                try { d = Path.GetDirectoryName(f); } catch (Exception) { }
                for (int i = 0; (i < 5) && !string.IsNullOrEmpty(d); i++)
                {
                    if (!dirs.Contains(d, StringComparer.OrdinalIgnoreCase)) dirs.Add(d);
                    try { d = Path.GetDirectoryName(d); } catch (Exception) { d = null; }
                }
            }
            foreach (var d in dirs)
            {
                try
                {
                    var mf = Path.Combine(d, "_manifest.ymf");
                    if (File.Exists(mf))
                    {
                        var ymf = new YmfFile();
                        ymf.Load(File.ReadAllBytes(mf), null);
                        if (ymf.Pso != null) { s.Manifests.Add(ymf); s.ManifestPaths.Add(mf); }
                    }
                }
                catch (Exception) { }
                try
                {
                    var cf = Path.Combine(d, "content.xml");
                    if (File.Exists(cf)) { s.ReadContent(cf, dirs); }
                }
                catch (Exception) { }
            }
            foreach (var d in dirs)
            {
                try { foreach (var f in Directory.GetFiles(d, "timecycle_mods*.xml")) s.ReadTimecycle(f); } catch (Exception) { }
            }
            return s;
        }

        private void ReadContent(string path, List<string> dirs)
        {
            ReadContentDoc(XDocument.Load(path), path, name =>
            {
                foreach (var d in dirs)
                {
                    var p = System.IO.Path.Combine(d, name);
                    if (!File.Exists(p)) continue;
                    try { return Tuple.Create(p, XDocument.Load(p)); } catch (Exception) { return null; }
                }
                return null;
            });
        }

        //find(file name) gives the path and the parsed document of a file that content.xml names (null: not found)
        private void ReadContentDoc(XDocument doc, string path, Func<string, Tuple<string, XDocument>> find)
        {
            ContentPaths.Add(path);
            foreach (var item in doc.Descendants("Item"))
            {
                var fn = item.Element("filename")?.Value;
                var ft = item.Element("fileType")?.Value;
                if (string.IsNullOrWhiteSpace(fn) || string.IsNullOrWhiteSpace(ft)) continue;
                fn = fn.Trim(); ft = ft.Trim();
                var shortName = fn.Replace('\\', '/');
                shortName = shortName.Substring(shortName.LastIndexOf('/') + 1);
                if (ft == "DLC_ITYP_REQUEST")
                {
                    var h = JenkHash.GenHash(System.IO.Path.GetFileNameWithoutExtension(shortName).ToLowerInvariant());
                    RequestedYtyps[h] = path;
                }
                else if (ft == "TIMECYCLEMOD_FILE")
                {
                    var f = find(shortName);
                    if (f != null) ReadTimecycleDoc(f.Item2);
                }
                else if (ft == "INTERIOR_PROXY_ORDER_FILE")
                {
                    var f = find(shortName);
                    if (f == null) continue;
                    try
                    {
                        var po = new MloProxyOrder { Path = f.Item1 };
                        var sf = f.Item2.Descendants("startFrom").FirstOrDefault();
                        int v;
                        if ((sf != null) && int.TryParse(sf.Attribute("value")?.Value ?? sf.Value, out v)) po.StartFrom = v;
                        foreach (var it in f.Item2.Descendants("Item")) if (!string.IsNullOrWhiteSpace(it.Value)) po.Names.Add(it.Value.Trim());
                        ProxyOrders.Add(po);
                    }
                    catch (Exception) { }
                }
            }
        }
    }

    public static partial class ProjectDiagnostics
    {
        private const int MinProxyStart = 475;

        private static string HashName(uint h) { return JenkIndex.GetString(h); }

        private static MloArchetype FindMlo(uint hash, List<YtypFile> ytyps, GameFileCache cache)
        {
            foreach (var y in ytyps)
            {
                if (y.AllArchetypes == null) continue;
                foreach (var a in y.AllArchetypes)
                {
                    var m = a as MloArchetype;
                    if ((m != null) && (m.Hash.Hash == hash)) return m;
                }
            }
            if ((cache != null) && cache.IsInited) return cache.GetArchetype(hash) as MloArchetype;
            return null;
        }

        private static YtypFile FindYtyp(uint hash, List<YtypFile> ytyps, GameFileCache cache)
        {
            foreach (var y in ytyps) if (y.NameHash == hash) return y;
            YtypFile r = null;
            if ((cache != null) && cache.IsInited && (cache.YtypDict != null)) cache.YtypDict.TryGetValue(hash, out r);
            return r;
        }

        //the room ids the collision polygons of a bounds use
        private static void ScanRoomIds(Bounds b, HashSet<int> used, ref int polygons, int depth = 0)
        {
            if ((b == null) || (depth > 8)) return;
            var comp = b as BoundComposite;
            if (comp != null)
            {
                var ch = comp.Children?.data_items;
                if (ch != null) foreach (var c in ch) ScanRoomIds(c, used, ref polygons, depth + 1);
                return;
            }
            var g = b as BoundGeometry;
            if ((g == null) || (g.Materials == null)) return;
            var idx = g.PolygonMaterialIndices;
            if (idx != null)
            {
                var seen = new HashSet<int>();
                foreach (var i in idx) seen.Add(i);
                polygons += idx.Length;
                foreach (var i in seen) if (i < g.Materials.Length) used.Add(g.Materials[i].RoomId);
            }
        }

        /// <summary>The checks of interiors (MLO): everything the game needs to build an interior out of a CMloInstanceDef</summary>
        public static List<ProjectProblem> CheckMlo(List<YmapFile> ymaps, List<YtypFile> ytyps, ProjectFileSet files, GameFileCache cache, Action<string> progress, Func<bool> cancelled)
        {
            var res = new List<ProjectProblem>();
            var src = files?.Mlo ?? new MloSources();
            var manifests = new List<YmfFile>(src.Manifests);
            if ((cache != null) && cache.IsInited && (cache.AllManifests != null))
                foreach (var m in cache.AllManifests) if ((m != null) && (m.Pso != null) && !manifests.Contains(m)) manifests.Add(m);
            bool haveManifest = manifests.Count > 0;

            //the interiors of the project: instances in the ymaps
            var instances = new List<KeyValuePair<YmapFile, YmapEntityDef>>();
            foreach (var y in ymaps)
            {
                if (y.AllEntities == null) continue;
                foreach (var e in y.AllEntities) if ((e != null) && (e.MloInstance != null)) instances.Add(new KeyValuePair<YmapFile, YmapEntityDef>(y, e));
            }
            if (instances.Count == 0) return res;

            if (!haveManifest)
                res.Add(new ProjectProblem { Check = "mlo.manifest", Severity = ProblemSeverity.Info, File = "", Name = "", Text = "no _manifest.ymf was found next to the project files (or in the loaded game files): the manifest checks (mlo.manifest, mlo.interior-data, the Interiors entry) were skipped. Put the DLC's _manifest.ymf and content.xml in the folder of the project's files to have them checked" });

            var seenMlo = new HashSet<uint>();
            var seenMloNames = new HashSet<uint>();
            int n = 0, maxRooms = 0;
            string firstMlo = "";
            Vector3? firstPos = null;
            foreach (var kv in instances)
            {
                if ((cancelled != null) && cancelled()) break;
                var ymap = kv.Key; var ent = kv.Value;
                uint archHash = ent._CEntityDef.archetypeName.Hash;
                string archName = HashName(archHash);
                string yname = ShortName(ymap);
                uint ymapHash = YmapHash(ymap);
                progress?.Invoke("Checking the interior " + archName + " (" + (++n) + " of " + instances.Count + ")...");
                Func<string, ProblemSeverity, string, ProjectProblem> mk = (check, sev, text) =>
                    new ProjectProblem { Check = check, Severity = sev, File = yname, Name = archName, Position = ent.Position, Text = text, Target = ent };

                var mlo = FindMlo(archHash, ytyps, cache);
                var mloYtyp = mlo?.Ytyp;

                //-- the manifest: the ymap has to be in imapDependencies_2 with the ytyp of the interior
                if (haveManifest)
                {
                    var deps = manifests.Where(m => m.imapDependencies2 != null).SelectMany(m => m.imapDependencies2).Where(d => d.Dep.imapName == ymapHash).ToList();
                    if (deps.Count == 0)
                        res.Add(mk("mlo.manifest", ProblemSeverity.Error, "the ymap " + yname + " isn't in imapDependencies_2 of any _manifest.ymf: the game doesn't create the interior from its CMloInstanceDef (in the release build it skips the instance without a message)"));
                    else
                    {
                        var typs = deps.Where(d => d.itypDepArray != null).SelectMany(d => d.itypDepArray).Select(h => h.Hash).Distinct().ToList();
                        if (typs.Count == 0)
                            res.Add(mk("mlo.manifest", ProblemSeverity.Error, "the manifest entry of " + yname + " has no ytyp (itypDepArray is empty): the interior isn't created"));
                        else
                        {
                            var found = new List<YtypFile>();
                            int missing = 0;
                            foreach (var t in typs) { var y = FindYtyp(t, ytyps, cache); if (y != null) found.Add(y); else missing++; }
                            bool has = found.Any(y => (y.AllArchetypes != null) && y.AllArchetypes.Any(a => (a is MloArchetype) && (a.Hash.Hash == archHash)));
                            if (!has && (found.Count > 0) && (missing == 0))
                                res.Add(mk("mlo.manifest-ytyp", ProblemSeverity.Error, "none of the ytyps in the manifest entry of " + yname + " (" + string.Join(", ", typs.Select(HashName)) + ") has a CMloArchetypeDef named " + archName));
                            if ((mloYtyp != null) && has && (typs.Count > 1))
                                res.Add(mk("mlo.archetype-permanent", ProblemSeverity.Info, "the manifest entry of " + yname + " lists " + typs.Count + " ytyps (" + string.Join(", ", typs.Select(HashName)) + "): working interiors list only the ytyp of the interior itself"));
                        }
                    }
                }

                if (mlo == null)
                {
                    if (seenMlo.Add(archHash))
                        res.Add(mk("mlo.manifest-ytyp", ProblemSeverity.Error, "no ytyp in the project or the game files has the CMloArchetypeDef " + archName + ": the interior has no archetype to be created from"));
                    continue;
                }

                //-- the rest is per interior, not per instance
                if (!seenMlo.Add(archHash)) continue;
                int rooms;
                Func<string, ProblemSeverity, string, ProjectProblem> mka = (check, sev, text) =>
                    new ProjectProblem { Check = check, Severity = sev, File = (mloYtyp != null) ? ShortName(mloYtyp) : yname, Name = archName, Position = ent.Position, Text = text, Target = mlo };

                if (mloYtyp != null)
                {
                    string req;
                    if (src.RequestedYtyps.TryGetValue(mloYtyp.NameHash, out req))
                        res.Add(mka("mlo.archetype-permanent", ProblemSeverity.Warning, "the ytyp " + ShortName(mloYtyp) + " is loaded at start as DLC_ITYP_REQUEST in " + Path.GetFileName(req) + ": an interior's archetype shouldn't be a permanent ytyp; mark it INTERIOR_DATA in itypDependencies_2 instead"));

                    if (haveManifest)
                    {
                        var itd = manifests.Where(m => m.itypDependencies2 != null).SelectMany(m => m.itypDependencies2).Where(d => d.Dep.itypName == mloYtyp.NameHash).ToList();
                        if (itd.Count == 0)
                            res.Add(mka("mlo.interior-data", ProblemSeverity.Warning, "the ytyp " + ShortName(mloYtyp) + " isn't in itypDependencies_2 of any _manifest.ymf: working interiors list their ytyp there (INTERIOR_DATA)"));
                        else if (itd.All(d => d.Dep.manifestFlags != 0))
                            res.Add(mka("mlo.interior-data", ProblemSeverity.Info, "the ytyp " + ShortName(mloYtyp) + " is in itypDependencies_2 with flags " + itd[0].Dep.manifestFlags + "; in working interiors the entry has flags 0 (INTERIOR_DATA)"));
                    }
                }

                rooms = mlo.rooms?.Length ?? 0;
                if (rooms > maxRooms) maxRooms = rooms;
                seenMloNames.Add(archHash);
                if (firstMlo.Length == 0) { firstMlo = archName; firstPos = ent.Position; }

                //-- portals
                var portals = mlo.portals;
                if (portals != null)
                {
                    for (int i = 0; i < portals.Length; i++)
                    {
                        var p = portals[i]._Data;
                        if ((p.roomFrom >= rooms) || (p.roomTo >= rooms))
                            res.Add(mka("mlo.portals", ProblemSeverity.Warning, "portal " + i + " goes from room " + p.roomFrom + " to room " + p.roomTo + ", but the interior has " + rooms + " rooms"));
                    }
                }

                //-- the order of the interiors
                if (src.ProxyOrders.Count > 0)
                {
                    bool inOrder = src.ProxyOrders.Any(po => po.Names.Any(nm => string.Equals(nm, archName, StringComparison.OrdinalIgnoreCase) || string.Equals(nm, Path.GetFileNameWithoutExtension(yname), StringComparison.OrdinalIgnoreCase)));
                    if (!inOrder)
                        res.Add(mk("mlo.proxy-order", ProblemSeverity.Info, "the interior isn't in the INTERIOR_PROXY_ORDER_FILE (" + string.Join(", ", src.ProxyOrders.Select(po => Path.GetFileName(po.Path))) + ")"));
                }
            }

            //-- the collision of the interiors. The game finds it through Interiors of the manifest: Name is the ybn, Bounds lists the ybn
            //   (in a working interior the ybn's name has nothing to do with the name of the MLO)
            if (seenMlo.Count > 0)
            {
                var interiors = manifests.Where(m => m.Interiors != null).SelectMany(m => m.Interiors).ToList();
                var ybns = files?.Ybn ?? new List<YbnFile>();
                Func<YbnFile, uint> ybnHash = yb => JenkHash.GenHash(Path.GetFileNameWithoutExtension(ShortName(yb)).ToLowerInvariant());
                if (haveManifest && (interiors.Count == 0))
                    res.Add(new ProjectProblem { Check = "mlo.bounds", Severity = ProblemSeverity.Warning, File = "", Name = firstMlo, Position = firstPos, Text = "no _manifest.ymf has an Interiors entry: the game doesn't know the collision (ybn) of the interior, so the collision inside it doesn't work (a working interior's manifest has Name = its ybn and Bounds = [that ybn])" });
                else if (!haveManifest && (ybns.Count == 0))
                    res.Add(new ProjectProblem { Check = "mlo.bounds", Severity = ProblemSeverity.Warning, File = "", Name = firstMlo, Position = firstPos, Text = "the project has no ybn: the collision inside the interior won't work" });

                //the ybns of the interiors: the ones the manifest lists; without a manifest the ones named like an MLO
                var roomYbns = new List<YbnFile>();
                foreach (var yb in ybns)
                {
                    uint h = ybnHash(yb);
                    var entry = interiors.FirstOrDefault(i => (i.Interior.Name == h) || ((i.Bounds != null) && i.Bounds.Any(x => x.Hash == h)));
                    if (entry != null)
                    {
                        roomYbns.Add(yb);
                        if ((entry.Interior.Name != h) || (entry.Bounds == null) || !entry.Bounds.Any(x => x.Hash == h))
                            res.Add(new ProjectProblem { Check = "mlo.bounds", Severity = ProblemSeverity.Info, File = ShortName(yb), Name = Path.GetFileNameWithoutExtension(ShortName(yb)), Target = yb, Text = "in the Interiors entry of the manifest the ybn isn't both its Name and in its Bounds (a working interior has Name = the ybn and Bounds = [the ybn])" });
                    }
                    else if ((interiors.Count == 0) && seenMloNames.Contains(h)) roomYbns.Add(yb);
                }
                foreach (var yb in roomYbns)
                {
                    if (yb.Bounds == null) continue;
                    var used = new HashSet<int>();
                    int polys = 0;
                    ScanRoomIds(yb.Bounds, used, ref polys);
                    if (polys == 0) continue;
                    string yn = Path.GetFileNameWithoutExtension(ShortName(yb));
                    if ((maxRooms > 1) && !used.Any(r => r != 0))
                        res.Add(new ProjectProblem { Check = "mlo.room-id", Severity = ProblemSeverity.Warning, File = ShortName(yb), Name = yn, Target = yb, Text = "no collision polygon has a RoomID (all are room 0, the limbo) but the interior has up to " + maxRooms + " rooms: the game finds the player's room by the polygon under the feet" });
                    else if (used.Max() >= maxRooms)
                        res.Add(new ProjectProblem { Check = "mlo.room-id", Severity = ProblemSeverity.Warning, File = ShortName(yb), Name = yn, Target = yb, Text = "the collision uses RoomID " + used.Max() + " but the interiors have at most " + maxRooms + " rooms (0 to " + (maxRooms - 1) + ")" });
                }
            }

            //-- the order files themselves
            foreach (var po in src.ProxyOrders)
            {
                if ((po.StartFrom >= 0) && (po.StartFrom < MinProxyStart))
                    res.Add(new ProjectProblem { Check = "mlo.proxy-order", Severity = ProblemSeverity.Error, File = Path.GetFileName(po.Path), Name = "startFrom", Text = "startFrom is " + po.StartFrom + ", it has to be at least " + MinProxyStart + ": the game exits with an error" });
            }
            for (int i = 0; i < src.ProxyOrders.Count; i++)
                for (int j = i + 1; j < src.ProxyOrders.Count; j++)
                {
                    var a = src.ProxyOrders[i]; var b = src.ProxyOrders[j];
                    if ((a.StartFrom < 0) || (b.StartFrom < 0)) continue;
                    if ((a.StartFrom < b.StartFrom + b.Names.Count) && (b.StartFrom < a.StartFrom + a.Names.Count))
                        res.Add(new ProjectProblem { Check = "mlo.proxy-order", Severity = ProblemSeverity.Error, File = Path.GetFileName(a.Path), Name = Path.GetFileName(b.Path), Text = "the ranges of the two order files overlap (" + a.StartFrom + ".." + (a.StartFrom + a.Names.Count - 1) + " and " + b.StartFrom + ".." + (b.StartFrom + b.Names.Count - 1) + "): the game exits with an error" });
                }
            return res;
        }
    }
}
