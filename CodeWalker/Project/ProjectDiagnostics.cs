using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CodeWalker.Project
{
    public enum ProblemSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2,
    }

    public class ProjectProblem
    {
        public string Check;               //"lod.parent-index", "assets.texture"...
        public ProblemSeverity Severity;
        public string File;                //file name the problem is in
        public string Name;                //entity / archetype / texture
        public Vector3? Position;          //where it is (GTA coordinates), when it has a place
        public string Text;
        public object Target;              //what selecting the problem should show: an entity, an archetype, a file

        public override string ToString()
        {
            return Severity + " [" + Check + "] " + File + " " + Name + ": " + Text;
        }
    }

    /// <summary>
    /// Checks of the project's map files. Everything here only reads the (loaded) project files; it can run on any thread as long as
    /// the files aren't being edited at the same time.
    /// </summary>
    public static partial class ProjectDiagnostics
    {
        /// <summary>How long the last Run took, in total and per check ("12.3 s: lod 0.1, assets 9.0...")</summary>
        public static volatile string LastTimings = "";

        public static readonly string[] AllChecks = { "lod", "assets", "duplicates", "textures", "collision", "lights", "bounds", "mlo", "ydd", "lodmesh" };

        /// <summary>What runs when no checks are named: everything but the geometry of the LODs, which opens the models of all the LOD parents and their children (slow)</summary>
        public static readonly string[] DefaultChecks = AllChecks.Where(c => c != "lodmesh").ToArray();

        /// <summary>Runs the named checks (all of them when null). progress(text) reports what it is doing.</summary>
        public static List<ProjectProblem> Run(IEnumerable<YmapFile> ymaps, IEnumerable<YtypFile> ytyps, GameFileCache cache, IEnumerable<string> checks, Action<string> progress, Func<bool> cancelled, ProjectFileSet files = null)
        {
            files = files ?? new ProjectFileSet();
            var wanted = new HashSet<string>(checks ?? DefaultChecks, StringComparer.OrdinalIgnoreCase);
            var ymapList = ymaps?.ToList() ?? new List<YmapFile>();
            var ytypList = ytyps?.ToList() ?? new List<YtypFile>();
            var res = new List<ProjectProblem>();

            var sw = new System.Diagnostics.Stopwatch();
            var total = System.Diagnostics.Stopwatch.StartNew();
            var times = new List<string>();
            bool stop() { return (cancelled != null) && cancelled(); }
            void timed(string name, string what, Action work)
            {
                if (!wanted.Contains(name) || stop()) return;
                progress?.Invoke(what);
                sw.Restart();
                work();
                times.Add(name + " " + sw.Elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            }
            timed("lod", "Checking the LOD hierarchy of " + ymapList.Count + " ymaps...", () =>
            {
                res.AddRange(CheckLod(ymapList, h => FindParentYmap(h, cache)));
                res.AddRange(CheckLodExtra(ymapList, files, cache, h => FindParentYmap(h, cache), progress, cancelled));
            });
            timed("assets", "Looking for missing archetypes, models and texture dictionaries...", () => { if ((cache != null) && cache.IsInited) res.AddRange(CheckAssets(ymapList, ytypList, cache, progress, cancelled)); });
            timed("duplicates", "Looking for duplicate entities and z-fighting...", () => res.AddRange(CheckDuplicates(ymapList, cache, progress, cancelled)));
            timed("textures", "Checking textures and texture dictionaries...", () => res.AddRange(CheckTextures(ytypList, files, cache, progress, cancelled)));
            timed("collision", "Checking collision...", () => res.AddRange(CheckCollision(ymapList, ytypList, files, cache, progress, cancelled)));
            timed("lights", "Checking lights and vertex lighting...", () => res.AddRange(CheckLights(ymapList, cache, progress, cancelled)));
            timed("bounds", "Checking extents and bounding boxes...", () => res.AddRange(CheckBounds(ymapList, ytypList, cache, progress, cancelled)));
            timed("mlo", "Checking interiors (MLO)...", () =>
            {
                res.AddRange(CheckMlo(ymapList, ytypList, files, cache, progress, cancelled));
                res.AddRange(CheckMloExtra(ymapList, ytypList, files, cache, progress, cancelled));
            });
            timed("ydd", "Checking the drawable dictionaries...", () => res.AddRange(CheckYdd(ytypList, files, cache, progress, cancelled)));
            timed("lodmesh", "Checking the geometry of the LODs...", () => res.AddRange(CheckLodMesh(ymapList, cache, h => FindParentYmap(h, cache), progress, cancelled)));
            LastTimings = total.Elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s: " + string.Join(", ", times);
            return res;
        }

        public static string ShortName(GameFile f)
        {
            string n = f.RpfFileEntry?.Name;
            if (string.IsNullOrEmpty(n)) n = f.Name;
            return n ?? "";
        }
        private static uint YmapHash(YmapFile y)
        {
            string n = ShortName(y);
            return JenkHash.GenHash(Path.GetFileNameWithoutExtension(n).ToLowerInvariant());
        }
        private static YmapFile FindParentYmap(uint hash, GameFileCache cache)
        {
            if ((cache == null) || !cache.IsInited || (hash == 0)) return null;
            var y = cache.GetYmap(hash);
            return ((y != null) && (y.AllEntities != null)) ? y : null;
        }

        // ---------------------------------------------------------------------------------------------------------------- LOD

        /// <summary>The LOD hierarchy of the ymaps: the parent of every entity that has one, and what the parents say about their children</summary>
        public static List<ProjectProblem> CheckLod(List<YmapFile> ymaps, Func<uint, YmapFile> findGameYmap)
        {
            var res = new List<ProjectProblem>();
            var byHash = new Dictionary<uint, YmapFile>();
            foreach (var y in ymaps) byHash[YmapHash(y)] = y;

            Func<YmapFile, YmapFile> parentOf = y =>
            {
                uint ph = y._CMapData.parent.Hash;
                if (ph == 0) return null;
                YmapFile p;
                if (byHash.TryGetValue(ph, out p)) return p;
                return findGameYmap?.Invoke(ph);
            };

            var children = new Dictionary<YmapEntityDef, List<YmapEntityDef>>();
            var warnedParent = new HashSet<YmapFile>();

            foreach (var y in ymaps)
            {
                var ents = y.AllEntities;
                if (ents == null) continue;
                string yname = ShortName(y);
                YmapFile pymap = parentOf(y);
                uint phash = y._CMapData.parent.Hash;

                foreach (var e in ents)
                {
                    var def = e._CEntityDef;
                    int pind = def.parentIndex;
                    string ename = e.Name;
                    Action<string, ProblemSeverity, string> add = (check, sev, text) =>
                        res.Add(new ProjectProblem { Check = check, Severity = sev, File = yname, Name = ename, Position = e.Position, Text = text, Target = e });

                    if (pind < 0)
                    {
                        if (e.LodInParentYmap) add("lod.flag", ProblemSeverity.Info, "the 'LOD in parent ymap' flag (8) is set but the entity has no parent (parentIndex " + pind + ")");
                        if ((def.lodLevel != rage__eLodType.LODTYPES_DEPTH_HD) && (def.lodLevel != rage__eLodType.LODTYPES_DEPTH_ORPHANHD) && (def.numChildren == 0))
                            add("lod.no-children", ProblemSeverity.Info, "a " + LodName(def.lodLevel) + " entity with no children (numChildren 0): it never hides anything");
                        continue;
                    }

                    //where the parent is
                    YmapEntityDef parent = null;
                    YmapFile parentFile = null;
                    if (e.LodInParentYmap)
                    {
                        if (phash == 0)
                        {
                            add("lod.parent-index", ProblemSeverity.Error, "the entity's parent is in the parent ymap (flag 8), but this ymap has no parent");
                            continue;
                        }
                        if ((pymap == null) || (pymap.AllEntities == null))
                        {
                            if (warnedParent.Add(y))
                                res.Add(new ProjectProblem { Check = "lod.parent-ymap", Severity = ProblemSeverity.Warning, File = yname, Name = ChildName(phash), Text = "the parent ymap isn't in the project or the game files (or isn't loaded): its entities' LOD parents can't be checked", Target = y });
                            continue;
                        }
                        if (pind >= pymap.AllEntities.Length)
                        {
                            add("lod.parent-index", ProblemSeverity.Error, "parentIndex " + pind + " is outside the parent ymap " + ShortName(pymap) + " (it has " + pymap.AllEntities.Length + " entities)");
                            continue;
                        }
                        parent = pymap.AllEntities[pind];
                        parentFile = pymap;
                    }
                    else
                    {
                        if (pind >= ents.Length)
                        {
                            add("lod.parent-index", ProblemSeverity.Error, "parentIndex " + pind + " is outside this ymap (it has " + ents.Length + " entities)" + ((phash != 0) ? "; if the parent is in the parent ymap the 'LOD in parent ymap' flag (8) is missing" : ""));
                            continue;
                        }
                        parent = ents[pind];
                        parentFile = y;
                        if (parent == e)
                        {
                            add("lod.parent-index", ProblemSeverity.Error, "the entity is its own parent");
                            continue;
                        }
                    }

                    List<YmapEntityDef> kids;
                    if (!children.TryGetValue(parent, out kids)) { kids = new List<YmapEntityDef>(); children[parent] = kids; }
                    kids.Add(e);

                    //the level: the parent has to be a coarser one
                    var plevel = parent._CEntityDef.lodLevel;
                    if (def.lodLevel == rage__eLodType.LODTYPES_DEPTH_ORPHANHD)
                    {
                        add("lod.level", ProblemSeverity.Warning, "an ORPHANHD entity has a parent (" + parent.Name + ", " + LodName(plevel) + ")");
                    }
                    else if ((plevel == rage__eLodType.LODTYPES_DEPTH_ORPHANHD) || (LodRank(plevel) <= LodRank(def.lodLevel)))
                    {
                        string hint = "";
                        if (!e.LodInParentYmap && (phash != 0)) hint = " (if the parent is in the parent ymap, the 'LOD in parent ymap' flag (8) is missing)";
                        add("lod.level", ProblemSeverity.Error, LodName(def.lodLevel) + " entity's parent " + parent.Name + " (index " + pind + (e.LodInParentYmap ? " of " + ShortName(parentFile) : "") + ") is " + LodName(plevel) + ", it has to be coarser" + hint);
                    }

                    //the distances: the parent shows from its childLodDist outwards, the children have to reach exactly that far
                    float cdist = def.lodDist;
                    float pchild = parent._CEntityDef.childLodDist;
                    if (pchild < 0)
                    {
                        float pl = parent._CEntityDef.lodDist;
                        pchild = (pl > 0) ? pl * 0.5f : 0;
                    }
                    if ((cdist > 0) && (pchild > 0))
                    {
                        if (cdist > (pchild * 1.05f) + 1f)
                            add("lod.dist-overlap", ProblemSeverity.Warning, "lodDist " + F(cdist) + " is more than the parent's childLodDist " + F(pchild) + ": between the two both the parent and this entity are drawn");
                        else if (cdist < pchild * 0.8f)
                            add("lod.dist-gap", ProblemSeverity.Warning, "lodDist " + F(cdist) + " is much less than the parent's childLodDist " + F(pchild) + ": between the two neither is drawn (a hole)");
                    }
                }
            }

            //what the parents say about their children (only the parents that are in the project: the game's own ymaps are not checked,
            //and the project may hold just some of their children)
            var projectYmaps = new HashSet<YmapFile>(ymaps);
            foreach (var kv in children)
            {
                var p = kv.Key;
                var kids = kv.Value;
                if ((p.Ymap == null) || !projectYmaps.Contains(p.Ymap)) continue;
                string pfile = (p.Ymap != null) ? ShortName(p.Ymap) : "";
                uint declared = p._CEntityDef.numChildren;
                if (declared != kids.Count)
                {
                    res.Add(new ProjectProblem
                    {
                        Check = "lod.num-children",
                        Severity = ProblemSeverity.Warning,
                        File = pfile,
                        Name = p.Name,
                        Position = p.Position,
                        Target = p,
                        Text = "numChildren is " + declared + ", the project has " + kids.Count + " entit" + (kids.Count == 1 ? "y" : "ies") + " that use it as the LOD parent",
                    });
                }
                var kidYmaps = kids.Select(k => k.Ymap).Where(m => m != null).Distinct().ToList();
                if (kidYmaps.Count > 1)
                {
                    res.Add(new ProjectProblem
                    {
                        Check = "lod.children-split",
                        Severity = ProblemSeverity.Warning,
                        File = pfile,
                        Name = p.Name,
                        Position = p.Position,
                        Target = p,
                        Text = "its " + kids.Count + " children are in " + kidYmaps.Count + " different ymaps (" + string.Join(", ", kidYmaps.Take(4).Select(ShortName)) + (kidYmaps.Count > 4 ? ", ..." : "") + "): the parent is only hidden once all of them are loaded",
                    });
                }
            }

            return res;
        }

        private static string ChildName(uint hash)
        {
            var s = JenkIndex.TryGetString(hash);
            return string.IsNullOrEmpty(s) ? "hash_" + hash.ToString("X8") : s;
        }
        private static string F(float v) { return v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture); }

        private static int LodRank(rage__eLodType t)
        {
            //coarser = bigger; ORPHANHD sits next to HD, SLOD4 is the coarsest
            switch (t)
            {
                case rage__eLodType.LODTYPES_DEPTH_HD: return 0;
                case rage__eLodType.LODTYPES_DEPTH_ORPHANHD: return 0;
                case rage__eLodType.LODTYPES_DEPTH_LOD: return 1;
                case rage__eLodType.LODTYPES_DEPTH_SLOD1: return 2;
                case rage__eLodType.LODTYPES_DEPTH_SLOD2: return 3;
                case rage__eLodType.LODTYPES_DEPTH_SLOD3: return 4;
                case rage__eLodType.LODTYPES_DEPTH_SLOD4: return 5;
            }
            return 0;
        }
        private static string LodName(rage__eLodType t)
        {
            switch (t)
            {
                case rage__eLodType.LODTYPES_DEPTH_HD: return "HD";
                case rage__eLodType.LODTYPES_DEPTH_LOD: return "LOD";
                case rage__eLodType.LODTYPES_DEPTH_SLOD1: return "SLOD1";
                case rage__eLodType.LODTYPES_DEPTH_SLOD2: return "SLOD2";
                case rage__eLodType.LODTYPES_DEPTH_SLOD3: return "SLOD3";
                case rage__eLodType.LODTYPES_DEPTH_SLOD4: return "SLOD4";
                case rage__eLodType.LODTYPES_DEPTH_ORPHANHD: return "ORPHANHD";
            }
            return t.ToString();
        }

        // ------------------------------------------------------------------------------------------------------------- assets

        private static List<ProjectProblem> CheckAssets(List<YmapFile> ymaps, List<YtypFile> ytyps, GameFileCache cache, Action<string> progress, Func<bool> cancelled)
        {
            var res = new List<ProjectProblem>();
            var lookup = new GameFileCacheAssetLookup(cache, ytyps);
            var archetypes = new List<Archetype>();
            var missing = MissingAssetScanner.Scan(ymaps, ytyps, lookup, archetypes);
            foreach (var m in missing)
            {
                var ent = m.Target as YmapEntityDef;
                var arch = m.Target as Archetype;
                var ytyp = m.Target as YtypFile;
                var p = new ProjectProblem
                {
                    Name = m.FileName,
                    Text = m.Detail,
                    Target = m.Target,
                    File = (ent?.Ymap != null) ? ShortName(ent.Ymap) : (arch?.Ytyp != null) ? ShortName(arch.Ytyp) : (ytyp != null) ? ShortName(ytyp) : "",
                };
                if (ent != null) p.Position = ent.Position;
                switch (m.Kind)
                {
                    case MissingKind.Archetype: p.Check = "assets.archetype"; p.Severity = ProblemSeverity.Error; p.Text = "no ytyp defines this archetype; " + m.Detail; break;
                    case MissingKind.Model: p.Check = "assets.model"; p.Severity = ProblemSeverity.Error; p.Text = "model not found; " + m.Detail; break;
                    case MissingKind.TextureDictionary: p.Check = "assets.txd"; p.Severity = ProblemSeverity.Warning; p.Text = "texture dictionary not found; " + m.Detail; break;
                    case MissingKind.YtypDependency: p.Check = "assets.ytyp-dependency"; p.Severity = ProblemSeverity.Warning; p.Text = "ytyp dependency not found; " + m.Detail; break;
                    default: continue;
                }
                res.Add(p);
            }

            if (!((cancelled != null) && cancelled()))
            {
                progress?.Invoke("Opening the project's models to look for missing textures...");
                var texs = MissingAssetScanner.ScanModelTextures(archetypes, cache, (d, t) => progress?.Invoke("Textures: model " + d + " / " + t), cancelled);
                foreach (var m in texs)
                {
                    var arch = m.Target as Archetype;
                    res.Add(new ProjectProblem
                    {
                        Check = "assets.texture",
                        Severity = ProblemSeverity.Warning,
                        File = (arch?.Ytyp != null) ? ShortName(arch.Ytyp) : "",
                        Name = m.FileName,
                        Text = "texture not found in the model, its txd, the txd's parents or the global lookup; " + m.Detail,
                        Target = m.Target,
                    });
                }
            }
            return res;
        }
    }
}
