using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CodeWalker.Project
{
    // The checks that came out of real breakages of a map: the ydd dictionaries, the finer points of the LOD hierarchy, the ymap content flags
    // and the geometry of a LOD lying on the geometry of its children.
    //   ydd.sort ydd.entry                                        group "ydd"
    //   lod.flags lod.child-unloadable lod.siblings ymap.contentFlags    group "lod" (cheap: no model is opened)
    //   lod.coplanar                                              group "lodmesh" (opens the models of the parents and of their children)
    public static partial class ProjectDiagnostics
    {
        private static bool IsLodLevel(rage__eLodType t)
        {
            return (t != rage__eLodType.LODTYPES_DEPTH_HD) && (t != rage__eLodType.LODTYPES_DEPTH_ORPHANHD);
        }
        private static bool IsCoarser(rage__eLodType parent, rage__eLodType child)
        {
            return (parent != rage__eLodType.LODTYPES_DEPTH_ORPHANHD) && (LodRank(parent) > LodRank(child));
        }

        /// <summary>The LOD parent of an entity: in this ymap, or with the 'LOD in parent ymap' flag (8) in the parent ymap</summary>
        private static YmapEntityDef FindLodParent(YmapEntityDef e, YmapFile y, YmapFile parentYmap)
        {
            int pind = e._CEntityDef.parentIndex;
            if (pind < 0) return null;
            if (e.LodInParentYmap)
            {
                var pe = parentYmap?.AllEntities;
                return ((pe != null) && (pind < pe.Length)) ? pe[pind] : null;
            }
            var ents = y.AllEntities;
            return ((ents != null) && (pind < ents.Length) && (ents[pind] != e)) ? ents[pind] : null;
        }

        private static Func<YmapFile, YmapFile> ParentYmapResolver(List<YmapFile> ymaps, Func<uint, YmapFile> findGameYmap)
        {
            var byHash = new Dictionary<uint, YmapFile>();
            foreach (var y in ymaps) byHash[YmapHash(y)] = y;
            return y =>
            {
                uint ph = y._CMapData.parent.Hash;
                if (ph == 0) return null;
                YmapFile p;
                if (byHash.TryGetValue(ph, out p)) return p;
                return findGameYmap?.Invoke(ph);
            };
        }

        private static bool HasModelFile(GameFileCache cache, GameFileType type, uint hash)
        {
            if (hash == 0) return false;
            if (cache.HasProjectFile(hash, type)) return true;
            switch (type)
            {
                case GameFileType.Ydr: return cache.GetYdrEntry(hash) != null;
                case GameFileType.Ydd: return cache.GetYddEntry(hash) != null;
                case GameFileType.Yft: return cache.GetYftEntry(hash) != null;
                case GameFileType.Ytd: return cache.GetYtdEntry(hash) != null;
            }
            return false;
        }

        /// <summary>Why the game can't load the archetype's model or texture dictionary (null when it can)</summary>
        private static string LoadProblem(Archetype a, GameFileCache cache)
        {
            if (a == null) return "its archetype wasn't found";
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
                default: return null; //an assetless archetype has nothing to load
            }
            bool have = true;
            if (mhash != 0)
            {
                have = HasModelFile(cache, mtype, mhash);
                if (!have && (mtype == GameFileType.Ydr)) have = HasModelFile(cache, GameFileType.Yft, mhash);
                if (!have && (mtype == GameFileType.Yft)) have = HasModelFile(cache, GameFileType.Ydr, mhash);
                if (!have) return "its model " + HashName(mhash) + "." + mtype.ToString().ToLowerInvariant() + " isn't in the project or the game files";
            }
            uint txd = def.textureDictionary.Hash;
            if (txd != 0)
            {
                bool embedded = have && (txd == asset) && (mtype != GameFileType.Ydd); //a model's own textures live inside it
                if (!embedded && !HasModelFile(cache, GameFileType.Ytd, txd)) return "its texture dictionary " + HashName(txd) + ".ytd isn't in the project or the game files";
            }
            return null;
        }

        private static long FileSizeOf(GameFile f)
        {
            long size = 0;
            try { if (!string.IsNullOrEmpty(f.FilePath) && File.Exists(f.FilePath)) size = new FileInfo(f.FilePath).Length; } catch { }
            if ((size == 0) && !string.IsNullOrEmpty(f.FilePath)) size = ProjectRpf.GetLoadedSize(f.FilePath);
            if (size == 0) { try { size = f.RpfFileEntry?.GetFileSize() ?? 0; } catch { } }
            return size;
        }
        private static string FormatSize(long bytes)
        {
            if (bytes >= 1048576) return F(bytes / 1048576f) + " MB";
            return F(bytes / 1024f) + " KB";
        }
        private static uint NameHashOf(GameFile f)
        {
            return JenkHash.GenHash(Path.GetFileNameWithoutExtension(ShortName(f)).ToLowerInvariant());
        }

        // ------------------------------------------------------------------------------------------------------ LOD: the finer points

        public static List<ProjectProblem> CheckLodExtra(List<YmapFile> ymaps, ProjectFileSet files, GameFileCache cache, Func<uint, YmapFile> findGameYmap, Action<string> progress, Func<bool> cancelled)
        {
            var res = new List<ProjectProblem>();
            bool haveCache = (cache != null) && cache.IsInited;
            var parentOf = ParentYmapResolver(ymaps, findGameYmap);
            var kidsOf = new Dictionary<YmapEntityDef, List<YmapEntityDef>>();
            var problemOf = new Dictionary<Archetype, string>();

            foreach (var y in ymaps)
            {
                if ((cancelled != null) && cancelled()) break;
                var ents = y.AllEntities;
                if ((ents == null) || (ents.Length == 0)) continue;
                string yname = ShortName(y);
                uint phash = y._CMapData.parent.Hash;
                var pymap = parentOf(y);
                var pents = pymap?.AllEntities;

                //-- ymap.contentFlags: only LOD entities, flagged as HD
                bool onlyLod = true;
                int slods = 0;
                foreach (var e in ents)
                {
                    var lv = e._CEntityDef.lodLevel;
                    if (!IsLodLevel(lv)) { onlyLod = false; break; }
                    if (lv != rage__eLodType.LODTYPES_DEPTH_LOD) slods++;
                }
                uint cf = y._CMapData.contentFlags;
                if (onlyLod && ((cf & 1) != 0) && ((cf & (2u | 4u | 16u)) == 0))
                    res.Add(new ProjectProblem
                    {
                        Check = "ymap.contentFlags", Severity = ProblemSeverity.Warning, File = yname, Name = yname, Target = y,
                        Text = "the ymap holds only LOD entities (" + ents.Length + ", " + (slods > 0 ? slods + " of them SLOD" : "no SLOD") + ") but contentFlags is " + cf + " (HD): the game loads it as a high detail map, without the LOD priority. Expected " + (slods > 0 ? "18 (LOD + SLOD)" : "2 (LOD), or 18 with SLOD"),
                    });

                foreach (var e in ents)
                {
                    var def = e._CEntityDef;
                    var lvl = def.lodLevel;
                    string ename = e.Name;
                    Action<string, ProblemSeverity, string> add = (check, sev, text) =>
                        res.Add(new ProjectProblem { Check = check, Severity = sev, File = yname, Name = ename, Position = e.Position, Text = text, Target = e });

                    //-- lod.flags
                    if (IsLodLevel(lvl) && ((def.flags & 32) != 0))
                        add("lod.flags", ProblemSeverity.Warning, "flag 32 (Is Fixed) is set on a " + LodName(lvl) + " entity: the game's own LOD and SLOD entities don't have it");

                    int pind = def.parentIndex;
                    if (pind < 0) continue;
                    bool f8 = e.LodInParentYmap;
                    var sameP = ((pind < ents.Length) && (ents[pind] != e)) ? ents[pind] : null;
                    var upP = ((pents != null) && (pind < pents.Length)) ? pents[pind] : null;
                    bool sameOk = (sameP != null) && IsCoarser(sameP._CEntityDef.lodLevel, lvl);
                    bool upOk = (upP != null) && IsCoarser(upP._CEntityDef.lodLevel, lvl);
                    if (f8 && sameOk && (pents != null) && !upOk)
                        add("lod.flags", ProblemSeverity.Error, "flag 8 (LOD in parent ymap) is set, but parentIndex " + pind + " is " + sameP.Name + " (" + LodName(sameP._CEntityDef.lodLevel) + ") of this same ymap, and in the parent ymap " + ShortName(pymap) + " that index isn't a coarser entity: the game looks for the parent in the wrong ymap");
                    else if (!f8 && upOk && !sameOk && (phash != 0))
                        add("lod.flags", ProblemSeverity.Error, "flag 8 (LOD in parent ymap) isn't set, but parentIndex " + pind + " is " + upP.Name + " (" + LodName(upP._CEntityDef.lodLevel) + ") of the parent ymap " + ShortName(pymap) + ", not an entity of this ymap: the game looks for the parent here");

                    //-- the children of every parent
                    var parent = f8 ? upP : sameP;
                    if (parent == null) continue;
                    List<YmapEntityDef> kids;
                    if (!kidsOf.TryGetValue(parent, out kids)) { kids = new List<YmapEntityDef>(); kidsOf[parent] = kids; }
                    kids.Add(e);

                    //-- lod.child-unloadable
                    if (haveCache)
                    {
                        var arch = e.Archetype;
                        string why = null;
                        if (arch == null) why = "its archetype wasn't found";
                        else if (!problemOf.TryGetValue(arch, out why)) { why = LoadProblem(arch, cache); problemOf[arch] = why; }
                        if (why != null)
                            add("lod.child-unloadable", ProblemSeverity.Error, "a child of the LOD parent " + parent.Name + " (" + LodName(parent._CEntityDef.lodLevel) + ", " + EntFile(parent) + ") can't be loaded: " + why + ". The parent is only hidden once all its children are loaded, so it stays drawn forever on top of them");
                    }
                }
            }

            //-- lod.siblings: the children of a LOD parent as separate drawables
            var sizes = new Dictionary<uint, long>();
            if (files != null)
                foreach (var f in files.Ydr) { var h = NameHashOf(f); if (!sizes.ContainsKey(h)) sizes[h] = FileSizeOf(f); }
            foreach (var kv in kidsOf)
            {
                if ((cancelled != null) && cancelled()) break;
                var parent = kv.Key;
                var separate = kv.Value.Where(k => IsLodLevel(k._CEntityDef.lodLevel) && (k.Archetype != null) &&
                    (k.Archetype._BaseArchetypeDef.assetType == rage__fwArchetypeDef__eAssetType.ASSET_TYPE_DRAWABLE)).ToList();
                var models = separate.Select(k => k.Archetype.Hash.Hash).Distinct().ToList();
                if (models.Count < 2) continue;
                long total = 0;
                foreach (var h in models) { long s; if (sizes.TryGetValue(h, out s)) total += s; }
                res.Add(new ProjectProblem
                {
                    Check = "lod.siblings", Severity = ProblemSeverity.Info, File = EntFile(separate[0]), Name = parent.Name, Position = parent.Position, Target = parent,
                    Text = separate.Count + " children (" + models.Count + " separate .ydr" + ((total > 0) ? ", " + FormatSize(total) + " in all" : "") + ") of this " + LodName(parent._CEntityDef.lodLevel) + " parent aren't in one drawable dictionary: they load one by one, "
                        + "and the parent is hidden only after the last one. Put them into one " + parent.Name + "_children.ydd",
                });
            }
            return res;
        }

        // ------------------------------------------------------------------------------------------------------ ydd

        /// <summary>The drawable dictionaries: the order of the models inside (the game binary-searches it) and the archetypes that point at a model in one</summary>
        public static List<ProjectProblem> CheckYdd(List<YtypFile> ytyps, ProjectFileSet files, GameFileCache cache, Action<string> progress, Func<bool> cancelled)
        {
            var res = new List<ProjectProblem>();
            bool haveCache = (cache != null) && cache.IsInited;
            var loadedYdd = new Dictionary<uint, YddFile>();   //the project's ydds by name hash

            if ((files != null) && (files.Ydd.Count > 0))
            {
                int n = 0;
                MissingAssetScanner.LoadInOrder(files.Ydd, y =>
                {
                    if (y.DrawableDict != null) return y; //already parsed
                    return haveCache ? cache.GetYdd(NameHashOf(y)) : null;
                }, (y, loaded) =>
                {
                    progress?.Invoke("Drawable dictionaries: " + (++n) + " / " + files.Ydd.Count);
                    var ydd = loaded as YddFile;
                    var hashes = ydd?.DrawableDict?.Hashes;
                    if (hashes == null) return;
                    loadedYdd[NameHashOf(y)] = ydd;
                    string fname = ShortName(y);
                    for (int i = 1; i < hashes.Length; i++)
                    {
                        if (hashes[i] > hashes[i - 1]) continue;
                        string a = JenkIndex.TryGetString(hashes[i - 1]), b = JenkIndex.TryGetString(hashes[i]);
                        res.Add(new ProjectProblem
                        {
                            Check = "ydd.sort", Severity = ProblemSeverity.Error, File = fname, Name = fname, Target = y,
                            Text = "the model hashes aren't in ascending order: model " + i + " (" + (string.IsNullOrEmpty(b) ? "0x" + hashes[i].ToString("X8") : b) + ", 0x" + hashes[i].ToString("X8") + ") "
                                + ((hashes[i] == hashes[i - 1]) ? "has the same hash as" : "comes after the bigger hash of") + " model " + (i - 1) + " (" + (string.IsNullOrEmpty(a) ? "0x" + hashes[i - 1].ToString("X8") : a) + ", 0x" + hashes[i - 1].ToString("X8")
                                + "). The game binary-searches the dictionary, so it doesn't find some of the models (and shows nothing or the wrong one). Rebuild the dictionary with the hashes sorted",
                        });
                        break; //one per file
                    }
                }, null, cancelled);
            }

            if (ytyps == null) return res;
            var seen = new HashSet<Archetype>();
            foreach (var ytyp in ytyps)
            {
                if ((cancelled != null) && cancelled()) break;
                if (ytyp?.AllArchetypes == null) continue;
                foreach (var a in ytyp.AllArchetypes)
                {
                    if ((a == null) || !seen.Add(a)) continue;
                    uint dict = a.DrawableDict.Hash;
                    if (dict == 0) continue;
                    string fname = ShortName(ytyp);
                    string ddname = HashName(dict) + ".ydd";
                    YddFile ydd;
                    if (loadedYdd.TryGetValue(dict, out ydd))
                    {
                        var d = ydd.Dict;
                        if ((d != null) && !d.ContainsKey(a.Hash.Hash))
                            res.Add(new ProjectProblem { Check = "ydd.entry", Severity = ProblemSeverity.Error, File = fname, Name = a.Name, Target = a, Text = "the drawable dictionary " + ddname + " has no model named " + HashName(a.Hash.Hash) + " (the archetype name or its assetName): the game doesn't draw it. The dictionary holds " + d.Count + " model" + (d.Count == 1 ? "" : "s") + (d.Count > 0 ? ", e.g. " + string.Join(", ", d.Keys.Take(3).Select(HashName)) : "") });
                    }
                    else if (haveCache && !HasModelFile(cache, GameFileType.Ydd, dict))
                        res.Add(new ProjectProblem { Check = "ydd.entry", Severity = ProblemSeverity.Error, File = fname, Name = a.Name, Target = a, Text = "the archetype uses the drawable dictionary " + ddname + ", which isn't in the project or the game files" });
                }
            }
            return res;
        }

        // ------------------------------------------------------------------------------------------------------ lod.coplanar

        //the triangles of the model's highest detail, in model space, three vertices after another
        private static Vector3[] ModelTriangles(DrawableBase d, int max)
        {
            var list = new List<Vector3>();
            var models = HighModels(d);
            if (models == null) return new Vector3[0];
            foreach (var model in models)
            {
                var geoms = model?.Geometries;
                if (geoms == null) continue;
                foreach (var g in geoms)
                {
                    var vd = g?.VertexData;
                    var idx = g?.IndexBuffer?.Indices;
                    if ((vd == null) || (idx == null) || (vd.Info == null)) continue;
                    for (int i = 0; i + 2 < idx.Length; i += 3)
                    {
                        if ((idx[i] >= vd.VertexCount) || (idx[i + 1] >= vd.VertexCount) || (idx[i + 2] >= vd.VertexCount)) continue;
                        list.Add(vd.GetVector3(idx[i], 0)); list.Add(vd.GetVector3(idx[i + 1], 0)); list.Add(vd.GetVector3(idx[i + 2], 0));
                        if (list.Count >= max * 3) return list.ToArray();
                    }
                }
            }
            return list.ToArray();
        }

        private static List<Vector3> ModelVertices(DrawableBase d, int max)
        {
            var list = new List<Vector3>();
            var models = HighModels(d);
            if (models == null) return list;
            foreach (var model in models)
            {
                var geoms = model?.Geometries;
                if (geoms == null) continue;
                foreach (var g in geoms)
                {
                    var vd = g?.VertexData;
                    if ((vd == null) || (vd.Info == null)) continue;
                    for (int v = 0; v < vd.VertexCount; v++)
                    {
                        list.Add(vd.GetVector3(v, 0));
                        if (list.Count >= max) return list;
                    }
                }
            }
            return list;
        }

        //the closest point of the triangle abc to p (Ericson, Real-Time Collision Detection)
        private static long CellKey(int x, int y, int z)
        {
            return ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
        }

        private static float DistanceToTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            var ab = b - a; var ac = c - a; var ap = p - a;
            float d1 = MathCompat.Dot(ab, ap), d2 = MathCompat.Dot(ac, ap);
            if ((d1 <= 0) && (d2 <= 0)) return (p - a).Length();
            var bp = p - b;
            float d3 = MathCompat.Dot(ab, bp), d4 = MathCompat.Dot(ac, bp);
            if ((d3 >= 0) && (d4 <= d3)) return (p - b).Length();
            float vc = d1 * d4 - d3 * d2;
            if ((vc <= 0) && (d1 >= 0) && (d3 <= 0)) { float v = d1 / (d1 - d3); return (p - (a + ab * v)).Length(); }
            var cp = p - c;
            float d5 = MathCompat.Dot(ab, cp), d6 = MathCompat.Dot(ac, cp);
            if ((d6 >= 0) && (d5 <= d6)) return (p - c).Length();
            float vb = d5 * d2 - d1 * d6;
            if ((vb <= 0) && (d2 >= 0) && (d6 <= 0)) { float w = d2 / (d2 - d6); return (p - (a + ac * w)).Length(); }
            float va = d3 * d6 - d5 * d4;
            if ((va <= 0) && ((d4 - d3) >= 0) && ((d5 - d6) >= 0)) { float w = (d4 - d3) / ((d4 - d3) + (d5 - d6)); return (p - (b + (c - b) * w)).Length(); }
            float denom = 1f / (va + vb + vc);
            float vv = vb * denom, ww = vc * denom;
            return (p - (a + ab * vv + ac * ww)).Length();
        }

        /// <summary>
        /// A LOD whose surface lies on the surface of its children z-fights with them while it streams in and out (and in the crossfade band). The share of the parent's
        /// vertices that are within 2 cm of the children's triangles is reported from 25 % up.
        /// </summary>
        public static List<ProjectProblem> CheckLodMesh(List<YmapFile> ymaps, GameFileCache cache, Func<uint, YmapFile> findGameYmap, Action<string> progress, Func<bool> cancelled)
        {
            var res = new List<ProjectProblem>();
            if ((cache == null) || !cache.IsInited) return res;
            const float tol = 0.02f;
            const float report = 0.25f;
            const int maxVerts = 4000, maxTris = 150000, minVerts = 12;
            var parentOf = ParentYmapResolver(ymaps, findGameYmap);
            var projectYmaps = new HashSet<YmapFile>(ymaps);
            var kidsOf = new Dictionary<YmapEntityDef, List<YmapEntityDef>>();
            foreach (var y in ymaps)
            {
                var ents = y.AllEntities;
                if (ents == null) continue;
                var pymap = parentOf(y);
                foreach (var e in ents)
                {
                    var p = FindLodParent(e, y, pymap);
                    if ((p == null) || (p.Archetype == null) || (e.Archetype == null)) continue;
                    if ((p.Ymap == null) || !projectYmaps.Contains(p.Ymap)) continue; //only the parents of the project
                    List<YmapEntityDef> l;
                    if (!kidsOf.TryGetValue(p, out l)) { l = new List<YmapEntityDef>(); kidsOf[p] = l; }
                    l.Add(e);
                }
            }

            var parents = kidsOf.Keys.OrderBy(p => ShortName(p.Ymap), StringComparer.Ordinal).ToList();
            int done = 0;
            const int chunk = 150;
            for (int c0 = 0; c0 < parents.Count; c0 += chunk)
            {
                if ((cancelled != null) && cancelled()) break;
                var part = parents.Skip(c0).Take(chunk).ToList();
                var archs = new HashSet<Archetype>();
                foreach (var p in part) { archs.Add(p.Archetype); foreach (var k in kidsOf[p]) archs.Add(k.Archetype); }
                var drawables = LoadDrawables(archs, cache, cancelled);
                var triCache = new System.Collections.Concurrent.ConcurrentDictionary<DrawableBase, Vector3[]>();
                var vertCache = new System.Collections.Concurrent.ConcurrentDictionary<DrawableBase, List<Vector3>>();

                //the parents are independent of each other: the drawables are only read
                System.Threading.Tasks.Parallel.ForEach(part, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) }, p =>
                {
                    if ((cancelled != null) && cancelled()) return;
                    progress?.Invoke("LOD geometry: parent " + System.Threading.Interlocked.Increment(ref done) + " / " + parents.Count);
                    DrawableBase pd;
                    if (!drawables.TryGetValue(p.Archetype, out pd)) return;
                    List<Vector3> verts = vertCache.GetOrAdd(pd, d0 => ModelVertices(d0, 60000));
                    if (verts.Count < minVerts) return;

                    //the parent's vertices (a sample of them) in the world, in a grid of 0.5 m cells; the children's triangles then look up the cells they touch
                    int step = Math.Max(1, verts.Count / maxVerts);
                    var pv = new List<Vector3>();
                    for (int i = 0; i < verts.Count; i += step) pv.Add(EntityToWorld(p, verts[i]));
                    if (pv.Count < minVerts) return;
                    var grid = new Dictionary<long, List<int>>();
                    var lo = new Vector3(float.MaxValue); var hi = new Vector3(float.MinValue);
                    for (int i = 0; i < pv.Count; i++)
                    {
                        var w = pv[i];
                        lo = MathCompat.Min(lo, w); hi = MathCompat.Max(hi, w);
                        long key = CellKey((int)Math.Floor(w.X * 2), (int)Math.Floor(w.Y * 2), (int)Math.Floor(w.Z * 2));
                        List<int> l;
                        if (!grid.TryGetValue(key, out l)) { l = new List<int>(); grid[key] = l; }
                        l.Add(i);
                    }
                    lo -= new Vector3(tol); hi += new Vector3(tol);
                    var hit = new bool[pv.Count];
                    int near = 0;
                    bool any = false;

                    foreach (var k in kidsOf[p])
                    {
                        if (near == pv.Count) break;
                        DrawableBase kd;
                        if (!drawables.TryGetValue(k.Archetype, out kd)) continue;
                        Vector3[] mt = triCache.GetOrAdd(kd, d0 => ModelTriangles(d0, maxTris));
                        any |= mt.Length > 0;
                        for (int t = 0; t + 2 < mt.Length; t += 3)
                        {
                            var a = EntityToWorld(k, mt[t]); var b = EntityToWorld(k, mt[t + 1]); var c = EntityToWorld(k, mt[t + 2]);
                            var mn = MathCompat.Min(MathCompat.Min(a, b), c) - new Vector3(tol);
                            var mx = MathCompat.Max(MathCompat.Max(a, b), c) + new Vector3(tol);
                            if ((mx.X < lo.X) || (mn.X > hi.X) || (mx.Y < lo.Y) || (mn.Y > hi.Y) || (mx.Z < lo.Z) || (mn.Z > hi.Z)) continue; //nowhere near the parent
                            int x0 = (int)Math.Floor(mn.X * 2), x1 = (int)Math.Floor(mx.X * 2), y0 = (int)Math.Floor(mn.Y * 2), y1 = (int)Math.Floor(mx.Y * 2), z0 = (int)Math.Floor(mn.Z * 2), z1 = (int)Math.Floor(mx.Z * 2);
                            long cells = (long)(x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1);
                            if (cells > 512)
                            {
                                //a big triangle: look at every vertex inside its box
                                for (int i = 0; i < pv.Count; i++)
                                {
                                    if (hit[i]) continue;
                                    var w = pv[i];
                                    if ((w.X < mn.X) || (w.X > mx.X) || (w.Y < mn.Y) || (w.Y > mx.Y) || (w.Z < mn.Z) || (w.Z > mx.Z)) continue;
                                    if (DistanceToTriangle(w, a, b, c) <= tol) { hit[i] = true; near++; }
                                }
                                continue;
                            }
                            for (int x = x0; x <= x1; x++)
                                for (int y = y0; y <= y1; y++)
                                    for (int z = z0; z <= z1; z++)
                                    {
                                        List<int> l;
                                        if (!grid.TryGetValue(CellKey(x, y, z), out l)) continue;
                                        foreach (var i in l)
                                        {
                                            if (hit[i]) continue;
                                            if (DistanceToTriangle(pv[i], a, b, c) <= tol) { hit[i] = true; near++; }
                                        }
                                    }
                        }
                    }
                    int tested = pv.Count;
                    if (!any || ((float)near / tested < report)) return;
                    int pct = (int)Math.Round(100.0 * near / tested);
                    lock (res) res.Add(new ProjectProblem
                    {
                        Check = "lod.coplanar", Severity = ProblemSeverity.Warning, File = EntFile(p), Name = p.Name, Position = p.Position, Target = p,
                        Text = pct + "% of the vertices of this " + LodName(p._CEntityDef.lodLevel) + " (" + near + " of " + tested + " tested) lie within 2 cm of the surfaces of its " + kidsOf[p].Count + " children: the LOD z-fights with them while it streams in and out and in the crossfade band. Pull the LOD surface in (or out) by a few cm",
                    });
                });
            }
            return res;
        }
    }
}
