using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CodeWalker.Project
{
    /// <summary>The project's files besides the ymaps and ytyps, for the checks that need them (snapshot them on the UI thread)</summary>
    public class ProjectFileSet
    {
        public List<YbnFile> Ybn = new List<YbnFile>();
        public List<YtdFile> Ytd = new List<YtdFile>();
        public List<YddFile> Ydd = new List<YddFile>();
        public List<YdrFile> Ydr = new List<YdrFile>();
        public List<YftFile> Yft = new List<YftFile>();
        public List<string> Paths = new List<string>();   //the paths of all the project's files: the gfx movies of the interiors are looked for next to them
        public List<GfxSource> Gfx;                       //the int<hash>.gfx movies found (null: not looked for yet)
        public MloSources Mlo = new MloSources();   //the manifest and content.xml found next to the files (for the "mlo" checks)

        public static ProjectFileSet From(ProjectFile p)
        {
            var s = new ProjectFileSet();
            if (p == null) return s;
            s.Ybn = p.YbnFiles.ToList();
            s.Ytd = p.YtdFiles.ToList();
            s.Ydd = p.YddFiles.ToList();
            s.Ydr = p.YdrFiles.ToList();
            s.Yft = p.YftFiles.ToList();
            var paths = new List<string>();
            paths.AddRange(p.YmapFiles.Select(f => f.FilePath));
            paths.AddRange(p.YtypFiles.Select(f => f.FilePath));
            paths.AddRange(p.YbnFiles.Select(f => f.FilePath));
            try { s.Mlo = MloSources.Find(paths); } catch (Exception) { }
            try { s.Mlo.AddFromRpfs(paths); } catch (Exception) { }
            s.Paths = paths.Concat(p.YdrFiles.Select(f => f.FilePath)).Concat(p.YddFiles.Select(f => f.FilePath)).Concat(p.YftFiles.Select(f => f.FilePath)).Concat(p.YtdFiles.Select(f => f.FilePath)).Where(x => !string.IsNullOrEmpty(x)).ToList();
            return s;
        }
    }

    // Checks 2.2 - 2.6 of docs/TZ_light_and_map_diagnostics.md: duplicates / z-fighting, textures, collision, lights, bounds.
    public static partial class ProjectDiagnostics
    {
        // ---------------------------------------------------------------------------------------------------------------- helpers

        private static Vector3 SafeScale(Vector3 s)
        {
            return ((s.X == 0) || (s.Y == 0) || (s.Z == 0)) ? Vector3.One : s;
        }

        public static Vector3 EntityToWorld(YmapEntityDef e, Vector3 p)
        {
            return e.Position + e.Orientation.Multiply(p * SafeScale(e.Scale));
        }

        private static IEnumerable<YmapEntityDef> AllEntities(IEnumerable<YmapFile> ymaps)
        {
            foreach (var y in ymaps)
            {
                var ents = y.AllEntities;
                if (ents == null) continue;
                foreach (var e in ents) if (e != null) yield return e;
            }
        }

        private static string EntFile(YmapEntityDef e)
        {
            return (e.Ymap != null) ? ShortName(e.Ymap) : "";
        }

        private static bool IsHd(YmapEntityDef e)
        {
            var l = e._CEntityDef.lodLevel;
            return (l == rage__eLodType.LODTYPES_DEPTH_HD) || (l == rage__eLodType.LODTYPES_DEPTH_ORPHANHD);
        }

        //the drawables of the entities' archetypes; asks the cache for the ones that aren't loaded and waits (the cache loads on its own thread)
        private static Dictionary<Archetype, DrawableBase> LoadDrawables(IEnumerable<Archetype> archetypes, GameFileCache cache, Func<bool> cancelled, double maxSeconds = 25)
        {
            var res = new Dictionary<Archetype, DrawableBase>();
            //(an archetype whose model doesn't exist anywhere never loads, and the cache answers "not yet" for that just as for one that is still loading: waiting
            //for it would burn the whole time limit, for a window of them at once)
            var all = new List<Archetype>(archetypes.Where(a => (a != null) && ModelExists(a, cache)).Distinct());
            //Not all at once: every request takes the cache's lock and queues a load on the worker threads, and a few thousand of them at a time
            //starve the render thread and the machine. A window of them is asked for, polled gently, and a finished one makes room for the next
            //(batches that wait for their slowest model left the workers idle).
            const int window = 64;
            var active = new List<KeyValuePair<Archetype, DateTime>>();
            int next = 0;
            while ((next < all.Count) || (active.Count > 0))
            {
                if ((cancelled != null) && cancelled()) return res;
                while ((active.Count < window) && (next < all.Count)) active.Add(new KeyValuePair<Archetype, DateTime>(all[next++], DateTime.UtcNow));
                bool progressed = false;
                for (int i = 0; i < active.Count; i++)
                {
                    var d = cache.TryGetDrawable(active[i].Key);
                    if (d != null) res[active[i].Key] = d;
                    else if ((DateTime.UtcNow - active[i].Value).TotalSeconds <= maxSeconds) continue; //still loading
                    active.RemoveAt(i--);
                    progressed = true;
                }
                if (!progressed) System.Threading.Thread.Sleep(15);
            }
            return res;
        }

        /// <summary>Whether a file for the archetype's drawable exists at all (in the project or the game): the same places TryGetDrawable looks in</summary>
        private static bool ModelExists(Archetype a, GameFileCache cache)
        {
            uint h = a.Hash;
            if (a.DrawableDict != 0)
            {
                if (cache.HasProjectFile(a.DrawableDict, GameFileType.Ydd) || (cache.GetYddEntry(a.DrawableDict) != null)) return true;
            }
            if (cache.HasProjectFile(h, GameFileType.Ydr) || (cache.GetYdrEntry(h) != null)) return true;
            return cache.HasProjectFile(h, GameFileType.Yft) || (cache.GetYftEntry(h) != null);
        }

        private static DrawableModel[] HighModels(DrawableBase d)
        {
            var m = d?.DrawableModels;
            return m?.High ?? m?.Med ?? m?.Low ?? m?.VLow;
        }

        private static string ShaderNameOf(DrawableBase d, DrawableModel model, int geomIndex)
        {
            var shaders = d.ShaderGroup?.Shaders?.data_items;
            var map = model.ShaderMapping;
            if ((shaders == null) || (map == null) || (geomIndex >= map.Length)) return "";
            int si = map[geomIndex];
            if ((si < 0) || (si >= shaders.Length) || (shaders[si] == null)) return "";
            return shaders[si].Name.ToString() ?? "";
        }

        // ---------------------------------------------------------------------------------------------------------------- 2.2 duplicates / z-fighting

        private const int MaxZFightFaces = 1500000;

        private sealed class ZTri
        {
            public Vector3 A, B, C, N;
            public float D, Area;
            public int Ent;
        }

        public static List<ProjectProblem> CheckDuplicates(List<YmapFile> ymaps, GameFileCache cache, Action<string> progress, Func<bool> cancelled)
        {
            var res = new List<ProjectProblem>();
            var ents = AllEntities(ymaps).ToList();
            var index = new Dictionary<YmapEntityDef, int>();
            for (int i = 0; i < ents.Count; i++) index[ents[i]] = i;

            //-- the same model in the same place twice
            Func<YmapEntityDef, int, int, int, string> key = (e, x, y, z) => e._CEntityDef.archetypeName.Hash + ":" + x + ":" + y + ":" + z;
            var cells = new Dictionary<string, List<YmapEntityDef>>();
            foreach (var e in ents)
            {
                var p = e.Position;
                string k = key(e, (int)Math.Floor(p.X), (int)Math.Floor(p.Y), (int)Math.Floor(p.Z));
                List<YmapEntityDef> l;
                if (!cells.TryGetValue(k, out l)) { l = new List<YmapEntityDef>(); cells[k] = l; }
                l.Add(e);
            }
            var dupPairs = new HashSet<long>();
            foreach (var e in ents)
            {
                var p = e.Position;
                int cx = (int)Math.Floor(p.X), cy = (int)Math.Floor(p.Y), cz = (int)Math.Floor(p.Z);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            List<YmapEntityDef> l;
                            if (!cells.TryGetValue(key(e, cx + dx, cy + dy, cz + dz), out l)) continue;
                            foreach (var o in l)
                            {
                                if (index[o] >= index[e]) continue; //each pair once
                                if ((o.Position - p).Length() >= 0.01f) continue;
                                float dot = Math.Abs(MathCompat.Dot(o.Orientation, e.Orientation));
                                if (2.0 * Math.Acos(Math.Min(1.0, dot)) > 0.5 * Math.PI / 180.0) continue;
                                var ds = SafeScale(o.Scale) - SafeScale(e.Scale);
                                if (ds.Length() > 0.01f) continue;
                                dupPairs.Add(((long)index[o] << 32) | (uint)index[e]);
                                res.Add(new ProjectProblem
                                {
                                    Check = "dup.entity", Severity = ProblemSeverity.Warning, File = EntFile(e), Name = e.Name, Position = e.Position, Target = e,
                                    Text = "the same model is placed twice in the same spot (< 1 cm, < 0.5 deg): also in " + EntFile(o) + (o.Ymap == e.Ymap ? " (entity " + index[o] + ")" : ""),
                                });
                            }
                        }
            }

            //-- coplanar surfaces of different entities (z-fighting)
            if (cache == null || !cache.IsInited || ((cancelled != null) && cancelled())) return res;
            progress?.Invoke("Z-fighting: opening the models of " + ents.Count + " entities...");
            var hd = ents.Where(e => IsHd(e) && (e.Archetype != null)).ToList();
            var drawables = LoadDrawables(hd.Select(e => e.Archetype), cache, cancelled);

            var tris = new List<ZTri>();
            bool truncated = false;
            var triCache = new Dictionary<DrawableBase, List<Vector3[]>>(); //model space triangles of large enough faces
            const float minArea = 0.05f;
            foreach (var d in drawables.Values.Distinct())
            {
                var list = new List<Vector3[]>();
                triCache[d] = list;
                var models = HighModels(d);
                if (models == null) continue;
                foreach (var model in models)
                {
                    var geoms = model?.Geometries;
                    if (geoms == null) continue;
                    for (int gi = 0; gi < geoms.Length; gi++)
                    {
                        var g = geoms[gi];
                        var vd = g?.VertexData;
                        var idx = g?.IndexBuffer?.Indices;
                        if ((vd == null) || (idx == null) || (vd.Info == null)) continue;
                        string sn = ShaderNameOf(d, model, gi);
                        if (sn.IndexOf("decal", StringComparison.OrdinalIgnoreCase) >= 0) continue; //decals are meant to lie on surfaces
                        for (int i = 0; i + 2 < idx.Length; i += 3)
                        {
                            if ((idx[i] >= vd.VertexCount) || (idx[i + 1] >= vd.VertexCount) || (idx[i + 2] >= vd.VertexCount)) continue;
                            var a = vd.GetVector3(idx[i], 0);
                            var b = vd.GetVector3(idx[i + 1], 0);
                            var c = vd.GetVector3(idx[i + 2], 0);
                            if (Vector3.Cross(b - a, c - a).Length() * 0.5f < minArea * 0.25f) continue; //scaled entities: keep some margin
                            list.Add(new[] { a, b, c });
                        }
                    }
                }
            }
            foreach (var e in hd)
            {
                if (!drawables.TryGetValue(e.Archetype, out var d)) continue;
                List<Vector3[]> list;
                if (!triCache.TryGetValue(d, out list)) continue;
                int ei = index[e];
                foreach (var t in list)
                {
                    var a = EntityToWorld(e, t[0]); var b = EntityToWorld(e, t[1]); var c = EntityToWorld(e, t[2]);
                    var n = Vector3.Cross(b - a, c - a);
                    float area = n.Length() * 0.5f;
                    if (area < minArea) continue;
                    n.Normalize();
                    tris.Add(new ZTri { A = a, B = b, C = c, N = n, D = MathCompat.Dot(n, a), Area = area, Ent = ei });
                    if (tris.Count > MaxZFightFaces) { truncated = true; break; }
                }
                if (truncated) break;
            }
            if (truncated)
                res.Add(new ProjectProblem { Check = "dup.zfight", Severity = ProblemSeverity.Info, File = "", Name = "limit", Text = "the project has more than " + MaxZFightFaces + " large faces: z-fighting was checked for the first " + tris.Count + " of them only (restrict the check to one ymap to cover the rest)" });

            progress?.Invoke("Z-fighting: comparing " + tris.Count + " faces...");
            var grid = new Dictionary<long, List<int>>();
            Func<int, int, int, long> ckey = (x, y, z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
            for (int ti = 0; ti < tris.Count; ti++)
            {
                var t = tris[ti];
                var mn = MathCompat.Min(t.A, MathCompat.Min(t.B, t.C));
                var mx = MathCompat.Max(t.A, MathCompat.Max(t.B, t.C));
                int x0 = (int)Math.Floor(mn.X), x1 = (int)Math.Floor(mx.X);
                int y0 = (int)Math.Floor(mn.Y), y1 = (int)Math.Floor(mx.Y);
                int z0 = (int)Math.Floor(mn.Z), z1 = (int)Math.Floor(mx.Z);
                if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1) > 2500) continue;
                for (int x = x0; x <= x1; x++)
                    for (int y = y0; y <= y1; y++)
                        for (int z = z0; z <= z1; z++)
                        {
                            List<int> l;
                            long k = ckey(x, y, z);
                            if (!grid.TryGetValue(k, out l)) { l = new List<int>(); grid[k] = l; }
                            l.Add(ti);
                        }
            }
            var seenTri = new HashSet<long>();
            var agg = new Dictionary<long, Tuple<float, int, Vector3>>();
            foreach (var l in grid.Values)
            {
                if ((cancelled != null) && cancelled()) break;
                if (l.Count < 2) continue;
                for (int i = 0; i < l.Count; i++)
                {
                    var ta = tris[l[i]];
                    for (int j = i + 1; j < l.Count; j++)
                    {
                        var tb = tris[l[j]];
                        if (ta.Ent == tb.Ent) continue;
                        if (Math.Abs(MathCompat.Dot(ta.N, tb.N)) < 0.9998f) continue;
                        if (Math.Abs(MathCompat.Dot(ta.N, tb.A) - ta.D) > 0.005f) continue;
                        if (Math.Abs(MathCompat.Dot(ta.N, tb.B) - ta.D) > 0.005f) continue;
                        if (Math.Abs(MathCompat.Dot(ta.N, tb.C) - ta.D) > 0.005f) continue;
                        long tk = ((long)Math.Min(l[i], l[j]) << 32) | (uint)Math.Max(l[i], l[j]);
                        if (!seenTri.Add(tk)) continue;
                        float ov = OverlapArea(ta, tb, out Vector3 centre);
                        if (ov < 0.01f) continue;
                        long ek = ((long)Math.Min(ta.Ent, tb.Ent) << 32) | (uint)Math.Max(ta.Ent, tb.Ent);
                        Tuple<float, int, Vector3> cur;
                        if (agg.TryGetValue(ek, out cur)) agg[ek] = Tuple.Create(cur.Item1 + ov, cur.Item2 + 1, cur.Item3);
                        else agg[ek] = Tuple.Create(ov, 1, centre);
                    }
                }
            }
            foreach (var kv in agg.OrderByDescending(k => k.Value.Item1).Take(1000))
            {
                if (kv.Value.Item1 < minArea) continue;
                var ea = ents[(int)(kv.Key >> 32)];
                var eb = ents[(int)(kv.Key & 0xFFFFFFFF)];
                if (dupPairs.Contains(((long)index[ea] << 32) | (uint)index[eb]) || dupPairs.Contains(((long)index[eb] << 32) | (uint)index[ea])) continue; //already reported as a duplicate
                res.Add(new ProjectProblem
                {
                    Check = "dup.zfight", Severity = ProblemSeverity.Warning, File = EntFile(ea), Name = ea.Name + " / " + eb.Name, Position = kv.Value.Item3, Target = ea,
                    Text = "faces in the same plane (< 5 mm) overlap, ~" + F(kv.Value.Item1) + " m2 in " + kv.Value.Item2 + " triangle pairs: z-fighting between " + ea.Name + " (" + EntFile(ea) + ") and " + eb.Name + " (" + EntFile(eb) + ")",
                });
            }
            return res;
        }

        //the area where two coplanar triangles overlap (Sutherland-Hodgman clipping in the plane of the first)
        private static float OverlapArea(ZTri a, ZTri b, out Vector3 centre)
        {
            centre = a.A;
            var up = (Math.Abs(a.N.Z) < 0.95f) ? Vector3.UnitZ : Vector3.UnitX;
            var u = MathCompat.Normalize(Vector3.Cross(a.N, up));
            var v = Vector3.Cross(a.N, u);
            Func<Vector3, Vector2> P = p => new Vector2(MathCompat.Dot(p - a.A, u), MathCompat.Dot(p - a.A, v));
            var clip = new List<Vector2> { P(a.A), P(a.B), P(a.C) };
            if (Area2(clip) < 0) clip.Reverse();
            var subject = new List<Vector2> { P(b.A), P(b.B), P(b.C) };
            for (int i = 0; i < clip.Count && subject.Count > 0; i++)
            {
                var c0 = clip[i];
                var c1 = clip[(i + 1) % clip.Count];
                var input = subject;
                subject = new List<Vector2>();
                for (int j = 0; j < input.Count; j++)
                {
                    var s = input[j];
                    var e = input[(j + 1) % input.Count];
                    bool sin = Side(c0, c1, s) >= 0;
                    bool ein = Side(c0, c1, e) >= 0;
                    if (sin && ein) subject.Add(e);
                    else if (sin && !ein) subject.Add(Cross(c0, c1, s, e));
                    else if (!sin && ein) { subject.Add(Cross(c0, c1, s, e)); subject.Add(e); }
                }
            }
            if (subject.Count < 3) return 0;
            float area = Math.Abs(Area2(subject)) * 0.5f;
            var m = Vector2.Zero;
            foreach (var p in subject) m += p;
            m /= subject.Count;
            centre = a.A + u * m.X + v * m.Y;
            return area;
        }
        private static float Area2(List<Vector2> p)
        {
            float s = 0;
            for (int i = 0; i < p.Count; i++) { var a = p[i]; var b = p[(i + 1) % p.Count]; s += a.X * b.Y - b.X * a.Y; }
            return s;
        }
        private static float Side(Vector2 a, Vector2 b, Vector2 p)
        {
            return (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
        }
        private static Vector2 Cross(Vector2 c0, Vector2 c1, Vector2 s, Vector2 e)
        {
            float d0 = Side(c0, c1, s), d1 = Side(c0, c1, e);
            float t = d0 / (d0 - d1);
            return s + (e - s) * t;
        }

        // ---------------------------------------------------------------------------------------------------------------- 2.3 textures

        private static bool IsPow2(int v) { return (v > 0) && ((v & (v - 1)) == 0); }

        private static bool FormatHasAlpha(TextureFormat f)
        {
            switch (f)
            {
                case TextureFormat.D3DFMT_DXT1:
                case TextureFormat.D3DFMT_X8R8G8B8:
                case TextureFormat.D3DFMT_L8:
                case TextureFormat.D3DFMT_ATI1:
                case TextureFormat.D3DFMT_ATI2:
                    return false;
            }
            return true;
        }

        private static bool TryProjectModel(Archetype a, GameFileCache cache, out GameFileType type, out uint mhash, out uint txd)
        {
            type = GameFileType.Ydr; mhash = 0; txd = 0;
            var def = a._BaseArchetypeDef;
            uint asset = def.assetName.Hash;
            if (asset == 0) asset = a.Hash;
            switch (def.assetType)
            {
                case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_FRAGMENT: type = GameFileType.Yft; mhash = asset; break;
                case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_DRAWABLEDICTIONARY: type = GameFileType.Ydd; mhash = def.drawableDictionary.Hash; break;
                case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_DRAWABLE: type = GameFileType.Ydr; mhash = asset; break;
                default: return false;
            }
            if (mhash == 0) return false;
            if (!cache.HasProjectFile(mhash, type))
            {
                if ((type == GameFileType.Ydr) && cache.HasProjectFile(mhash, GameFileType.Yft)) type = GameFileType.Yft;
                else if ((type == GameFileType.Yft) && cache.HasProjectFile(mhash, GameFileType.Ydr)) type = GameFileType.Ydr;
                else return false;
            }
            txd = def.textureDictionary.Hash;
            if (txd == 0) txd = asset;
            return true;
        }

        public static List<ProjectProblem> CheckTextures(List<YtypFile> ytyps, ProjectFileSet files, GameFileCache cache, Action<string> progress, Func<bool> cancelled)
        {
            var res = new List<ProjectProblem>();
            if ((cache == null) || !cache.IsInited) return res;
            var archetypes = ytyps.Where(y => y.AllArchetypes != null).SelectMany(y => y.AllArchetypes).Where(a => a != null).ToList();

            //-- txd chains: cycles, parents that don't exist
            var doneTxd = new HashSet<uint>();
            foreach (var a in archetypes)
            {
                uint txd = a._BaseArchetypeDef.textureDictionary.Hash;
                if ((txd == 0) || !doneTxd.Add(txd)) continue;
                var seen = new HashSet<uint>();
                for (uint h = txd; h != 0; h = cache.TryGetParentYtdHash(h))
                {
                    if (!seen.Add(h))
                    {
                        res.Add(new ProjectProblem { Check = "textures.txd-cycle", Severity = ProblemSeverity.Error, File = a.Ytyp != null ? ShortName(a.Ytyp) : "", Name = ModelTextureResolver.HashName(txd), Target = a, Text = "the parent chain of this texture dictionary loops back to " + ModelTextureResolver.HashName(h) + " (gtxd.meta)" });
                        break;
                    }
                    if ((h != txd) && !cache.HasProjectFile(h, GameFileType.Ytd) && (cache.GetYtdEntry(h) == null))
                    {
                        res.Add(new ProjectProblem { Check = "textures.txd-parent", Severity = ProblemSeverity.Warning, File = a.Ytyp != null ? ShortName(a.Ytyp) : "", Name = ModelTextureResolver.HashName(txd), Target = a, Text = "the parent texture dictionary " + ModelTextureResolver.HashName(h) + " isn't in the project or the game files" });
                    }
                    if (seen.Count > 32) break;
                }
            }

            //-- project ytds: size, mips, power of two
            foreach (var y in files.Ytd)
            {
                string fname = ShortName(y);
                long size = 0;
                try { if (!string.IsNullOrEmpty(y.FilePath) && File.Exists(y.FilePath)) size = new FileInfo(y.FilePath).Length; } catch { }
                if (size == 0) size = y.RpfFileEntry?.GetFileSize() ?? 0;
                if (size > 16L * 1024 * 1024)
                    res.Add(new ProjectProblem { Check = "textures.size", Severity = ProblemSeverity.Warning, File = fname, Name = fname, Target = y, Text = "the texture dictionary is " + (size / 1048576) + " MB: over 16 MB it streams badly" });
            }
            MissingAssetScanner.LoadInOrder(files.Ytd, y =>
            {
                if (y.TextureDict != null) return y; //already parsed
                return cache.GetYtd(JenkHash.GenHash(Path.GetFileNameWithoutExtension(ShortName(y)).ToLowerInvariant()));
            }, (y, loaded) =>
            {
                string fname = ShortName(y);
                var texs = (loaded as YtdFile)?.TextureDict?.Textures?.data_items;
                if (texs == null) return;
                foreach (var t in texs)
                {
                    if (t == null) continue;
                    if (!IsPow2(t.Width) || !IsPow2(t.Height))
                        res.Add(new ProjectProblem { Check = "textures.size-pow2", Severity = ProblemSeverity.Warning, File = fname, Name = t.Name, Target = y, Text = "texture size " + t.Width + "x" + t.Height + " isn't a power of two" });
                    if ((t.Levels <= 1) && (Math.Max(t.Width, t.Height) > 4))
                        res.Add(new ProjectProblem { Check = "textures.mips", Severity = ProblemSeverity.Info, File = fname, Name = t.Name, Target = y, Text = "no mipmaps (" + t.Width + "x" + t.Height + "): it shimmers and blurs badly at a distance" });
                }
            }, null, cancelled);

            //-- shaders with alpha on textures without alpha
            var done = new HashSet<string>();
            var work = new List<Tuple<GameFileType, uint, uint, Archetype>>();
            foreach (var a in archetypes)
            {
                GameFileType type; uint mhash, txd;
                if (!TryProjectModel(a, cache, out type, out mhash, out txd)) continue;
                if (!done.Add(type + ":" + mhash + ":" + txd)) continue;
                work.Add(Tuple.Create(type, mhash, txd, a));
            }
            MissingAssetScanner.PrefetchTxdChains(work.Select(w => w.Item3), cache, cancelled);
            int n = 0;
            MissingAssetScanner.LoadInOrder(work, w => MissingAssetScanner.GetModel(cache, w.Item1, w.Item2), (w, model) =>
            {
                var a = w.Item4;
                if ((++n % 25) == 1) progress?.Invoke("Shader alpha: model " + n + " / " + work.Count);
                var chain = ModelTextureResolver.GetTxdChain(w.Item3, cache);
                var ytds = new List<YtdFile>();
                foreach (var h in chain)
                {
                    YtdFile y = null;
                    if (cache.HasProjectFile(h, GameFileType.Ytd) || (cache.GetYtdEntry(h) != null)) y = (YtdFile)MissingAssetScanner.WaitFor(() => cache.GetYtd(h), cancelled);
                    ytds.Add(y);
                }
                foreach (var t in ModelTextureResolver.Resolve(model, chain, ytds, cache))
                {
                    if ((t.Tex == null) || !t.AlphaShader) continue;
                    if ((t.Param == null) || (t.Param.IndexOf("DiffuseSampler", StringComparison.OrdinalIgnoreCase) < 0)) continue;
                    if (FormatHasAlpha(t.Tex.Format)) continue;
                    res.Add(new ProjectProblem
                    {
                        Check = "textures.alpha", Severity = ProblemSeverity.Warning, File = ShortName(model), Name = t.Name, Target = a,
                        Text = "shader " + t.Shader + " needs alpha but the texture is " + t.Tex.Format.ToString().Replace("D3DFMT_", "") + " (no alpha channel): black or solid squares in the game",
                    });
                }
            }, null, cancelled);
            return res;
        }

        // ---------------------------------------------------------------------------------------------------------------- 2.4 collision

        private static IEnumerable<Bounds> AllBounds(Bounds b)
        {
            if (b == null) yield break;
            yield return b;
            var comp = b as BoundComposite;
            var ch = comp?.Children?.data_items;
            if (ch == null) yield break;
            foreach (var c in ch) foreach (var x in AllBounds(c)) yield return x;
        }

        public static List<ProjectProblem> CheckCollision(List<YmapFile> ymaps, List<YtypFile> ytyps, ProjectFileSet files, GameFileCache cache, Action<string> progress, Func<bool> cancelled)
        {
            var res = new List<ProjectProblem>();
            int count = files.Ybn.Count;
            if (count > 1800)
                res.Add(new ProjectProblem { Check = "collision.count", Severity = ProblemSeverity.Warning, File = "", Name = count + " ybn", Text = "the project has " + count + " collision files: the static bounds pool ran out at ~2100 in our tests" });
            else if (count > 1000)
                res.Add(new ProjectProblem { Check = "collision.count", Severity = ProblemSeverity.Info, File = "", Name = count + " ybn", Text = "the project has " + count + " collision files: close to the static bounds pool limit (~2100 broke it)" });

            var ents = AllEntities(ymaps).ToList();
            var cell = new Dictionary<long, List<YmapEntityDef>>();
            Func<int, int, long> ck = (x, y) => ((long)x << 32) ^ (uint)y;
            foreach (var e in ents)
            {
                long k = ck((int)Math.Floor(e.Position.X / 32f), (int)Math.Floor(e.Position.Y / 32f));
                List<YmapEntityDef> l;
                if (!cell.TryGetValue(k, out l)) { l = new List<YmapEntityDef>(); cell[k] = l; }
                l.Add(e);
            }

            var boxes = new List<Tuple<Vector3, Vector3>>();
            //the collision of an interior has nothing of the map around it to belong to: the ones the manifest lists, and the ones named like an MLO
            var interiorYbn = new HashSet<uint>();
            if (files.Mlo != null)
                foreach (var m in files.Mlo.Manifests)
                {
                    if (m.Interiors == null) continue;
                    foreach (var i in m.Interiors)
                    {
                        interiorYbn.Add((uint)i.Interior.Name);
                        if (i.Bounds != null) foreach (var x in i.Bounds) interiorYbn.Add(x.Hash);
                    }
                }
            if (ytyps != null)
                foreach (var yt in ytyps)
                    if (yt?.AllArchetypes != null) foreach (var a in yt.AllArchetypes) if (a is MloArchetype) interiorYbn.Add(a.Hash.Hash);
            bool matsKnown = (BoundsMaterialTypes.Materials != null) && (BoundsMaterialTypes.Materials.Count > 0);
            foreach (var y in files.Ybn)
            {
                if ((cancelled != null) && cancelled()) break;
                string fname = ShortName(y);
                var b = y.Bounds;
                if (b == null) continue;
                boxes.Add(Tuple.Create(b.BoxMin, b.BoxMax));

                //materials that don't exist in materials.dat
                if (matsKnown)
                {
                    var bad = new HashSet<byte>();
                    foreach (var bb in AllBounds(b))
                    {
                        var geom = bb as BoundGeometry;
                        var mats = geom?.Materials;
                        if (mats == null) continue;
                        foreach (var m in mats) if (BoundsMaterialTypes.GetMaterial((byte)m.Type) == null) bad.Add((byte)m.Type);
                    }
                    if (bad.Count > 0)
                        res.Add(new ProjectProblem { Check = "collision.material", Severity = ProblemSeverity.Error, File = fname, Name = fname, Target = y, Position = (b.BoxMin + b.BoxMax) * 0.5f, Text = "collision material " + string.Join(", ", bad.Select(x => x.ToString())) + " isn't in materials.dat (" + BoundsMaterialTypes.Materials.Count + " materials)" });
                }

                //a collision file nothing of the project stands in
                var mn = b.BoxMin - new Vector3(20); var mx = b.BoxMax + new Vector3(20);
                bool any = false;
                for (int cx = (int)Math.Floor(mn.X / 32f); (cx <= (int)Math.Floor(mx.X / 32f)) && !any; cx++)
                    for (int cy = (int)Math.Floor(mn.Y / 32f); (cy <= (int)Math.Floor(mx.Y / 32f)) && !any; cy++)
                    {
                        List<YmapEntityDef> l;
                        if (!cell.TryGetValue(ck(cx, cy), out l)) continue;
                        foreach (var e in l)
                            if ((e.Position.X >= mn.X) && (e.Position.X <= mx.X) && (e.Position.Y >= mn.Y) && (e.Position.Y <= mx.Y) && (e.Position.Z >= mn.Z) && (e.Position.Z <= mx.Z)) { any = true; break; }
                    }
                if (!any && (ents.Count > 0) && !interiorYbn.Contains(JenkHash.GenHash(Path.GetFileNameWithoutExtension(fname).ToLowerInvariant())))
                    res.Add(new ProjectProblem { Check = "collision.orphan", Severity = ProblemSeverity.Info, File = fname, Name = fname, Target = y, Position = (b.BoxMin + b.BoxMax) * 0.5f, Text = "no entity of the project is in this collision's area (fine if it patches the game's map)" });
            }

            //project models of some size without collision, with no ybn in the project there either
            if ((cache != null) && cache.IsInited)
            {
                var archs = ytyps.Where(y => y.AllArchetypes != null).SelectMany(y => y.AllArchetypes).Where(a => a != null).ToList();
                var used = new HashSet<Archetype>(ents.Where(e => e.Archetype != null).Select(e => e.Archetype));
                var drawables = LoadDrawables(archs.Where(a => used.Contains(a)), cache, cancelled, 10);
                var noBound = new HashSet<Archetype>();
                foreach (var kv in drawables)
                {
                    var arch = kv.Key;
                    if (arch._BaseArchetypeDef.physicsDictionary.Hash != 0) continue;
                    var d = kv.Value as Drawable;
                    if ((d == null) || (d.Bound != null)) continue;
                    var size = arch.BBMax - arch.BBMin;
                    if ((size.X < 8f) || (size.Y < 8f) || (size.Z > 0.35f * Math.Max(size.X, size.Y))) continue; //a big flat model: ground, floor, road
                    noBound.Add(arch);
                }
                foreach (var e in ents)
                {
                    if ((e.Archetype == null) || !noBound.Contains(e.Archetype) || !IsHd(e)) continue;
                    var wc = EntityToWorld(e, (e.Archetype.BBMin + e.Archetype.BBMax) * 0.5f);
                    bool covered = boxes.Any(b => (wc.X >= b.Item1.X) && (wc.X <= b.Item2.X) && (wc.Y >= b.Item1.Y) && (wc.Y <= b.Item2.Y) && (wc.Z >= b.Item1.Z - 2) && (wc.Z <= b.Item2.Z + 2));
                    if (!covered)
                        res.Add(new ProjectProblem { Check = "collision.none", Severity = ProblemSeverity.Info, File = EntFile(e), Name = e.Name, Position = e.Position, Target = e, Text = "a large flat model (" + F(Math.Max(e.Archetype.BBMax.X - e.Archetype.BBMin.X, e.Archetype.BBMax.Y - e.Archetype.BBMin.Y)) + " m: ground, floor or road?) with no collision of its own and no collision file of the project under it: players fall through" });
                }
            }
            return res;
        }

        // ---------------------------------------------------------------------------------------------------------------- 2.5 lights

        /// <summary>The fraction of the model's vertices whose vertex colour 0 has R and G both below 5 (no ambient at all)</summary>
        public static float BlackVertexFraction(DrawableBase d)
        {
            long total = 0, black = 0;
            var models = HighModels(d);
            if (models == null) return 0;
            foreach (var m in models)
            {
                var geoms = m?.Geometries;
                if (geoms == null) continue;
                foreach (var g in geoms)
                {
                    var vd = g?.VertexData;
                    if ((vd?.Info == null) || (((vd.Info.Flags >> 4) & 1) == 0)) continue; //no colour 0
                    if (vd.Info.GetComponentType(4) != VertexComponentType.Colour) continue;
                    for (int v = 0; v < vd.VertexCount; v++)
                    {
                        var c = vd.GetColour(v, 4);
                        total++;
                        if ((c.R < 5) && (c.G < 5)) black++;
                    }
                }
            }
            return (total == 0) ? 0 : (float)black / total;
        }

        public static List<ProjectProblem> CheckLights(List<YmapFile> ymaps, GameFileCache cache, Action<string> progress, Func<bool> cancelled)
        {
            var res = new List<ProjectProblem>();
            if ((cache == null) || !cache.IsInited) return res;
            var ents = AllEntities(ymaps).Where(e => e.Archetype != null).ToList();
            var drawables = LoadDrawables(ents.Select(e => e.Archetype), cache, cancelled);

            var lightPos = new List<Vector3>();
            var rows = new List<Tuple<YmapEntityDef, LightAttributes, int, Vector3>>();
            foreach (var e in ents)
            {
                DrawableBase d;
                if (!drawables.TryGetValue(e.Archetype, out d)) continue;
                var lights = Rendering.Renderer.GetDrawableLightAttributes(d);
                if (lights == null) continue;
                for (int i = 0; i < lights.Length; i++)
                {
                    if (lights[i] == null) continue;
                    var wp = EntityToWorld(e, lights[i].Position);
                    rows.Add(Tuple.Create(e, lights[i], i, wp));
                    lightPos.Add(wp);
                }
            }

            //every light of an entity of the project: its own flags
            var entBoxes = ents.Where(IsHd).Select(e => new { E = e, C = e.Position, R = Math.Max(e.BSRadius, 0.5f) }).ToList();
            var uses = rows.GroupBy(r => r.Item2).ToDictionary(g => g.Key, g => g.Count()); //a light belongs to the model: say how many placements share it
            var reported = new HashSet<LightAttributes>();
            foreach (var row in rows)
            {
                var e = row.Item1; var l = row.Item2; int i = row.Item3; var wp = row.Item4;
                string nm = e.Name + " light " + i;
                string placed = (uses[l] > 1) ? " (the model is placed " + uses[l] + " times, this is the first)" : "";
                bool plane = (l.Flags & Rendering.Renderer.LightFlagUseCullPlane) != 0;
                if (reported.Add(l))
                {
                    if ((l.TimeFlags & 0xFFFFFF) == 0)
                        res.Add(new ProjectProblem { Check = "lights.time-never", Severity = ProblemSeverity.Warning, File = EntFile(e), Name = nm, Position = wp, Target = e, Text = "TimeFlags are 0: the light is never on" + placed });
                    if (plane && (l.CullingPlaneNormal.LengthSquared() < 1e-8f))
                        res.Add(new ProjectProblem { Check = "lights.plane-offset", Severity = ProblemSeverity.Error, File = EntFile(e), Name = nm, Position = wp, Target = e, Text = "the culling plane flag is set but the plane normal is zero" + placed });
                    else if (plane && (l.CullingPlaneOffset < 0))
                        res.Add(new ProjectProblem { Check = "lights.plane-offset", Severity = ProblemSeverity.Error, File = EntFile(e), Name = nm, Position = wp, Target = e, Text = "the culling plane cuts off the light's own position (offset " + F(l.CullingPlaneOffset) + " < 0): the light doesn't shine at all" + placed });
                }
                bool shadows = (l.Flags & ((1u << 6) | (1u << 7) | (1u << 8) | (1u << 24))) != 0;
                if (!plane && !shadows && (l.Falloff >= 3f))
                {
                    int near = 0;
                    string first = null;
                    foreach (var b in entBoxes)
                    {
                        if (b.E == e) continue;
                        if ((b.C - wp).Length() > l.Falloff + b.R) continue;
                        if (b.E.Archetype == e.Archetype) continue;
                        near++;
                        if (first == null) first = b.E.Name;
                    }
                    if (near > 0)
                        res.Add(new ProjectProblem { Check = "lights.leak-risk", Severity = ProblemSeverity.Info, File = EntFile(e), Name = nm, Position = wp, Target = e, Text = "no shadows and no culling plane, and its " + F(l.Falloff) + " m sphere reaches " + near + " other entit" + (near == 1 ? "y" : "ies") + " (" + first + "...): it may light through walls; select the light and use 'Show leaks'" });
                }
            }

            //models with a lot of black vertices and no light about
            var frac = new Dictionary<DrawableBase, float>();
            var lightGrid = new HashSet<long>();
            Func<float, float, long> gk = (x, y) => ((long)(int)Math.Floor(x / 15f) << 32) ^ (uint)(int)Math.Floor(y / 15f);
            foreach (var p in lightPos) lightGrid.Add(gk(p.X, p.Y));
            foreach (var e in ents)
            {
                if (!IsHd(e)) continue;
                DrawableBase d;
                if (!drawables.TryGetValue(e.Archetype, out d)) continue;
                float f;
                if (!frac.TryGetValue(d, out f)) { f = BlackVertexFraction(d); frac[d] = f; }
                if (f <= 0.3f) continue;
                bool lit = false;
                for (int dx = -1; (dx <= 1) && !lit; dx++)
                    for (int dy = -1; (dy <= 1) && !lit; dy++)
                        lit = lightGrid.Contains(gk(e.Position.X + dx * 15f, e.Position.Y + dy * 15f));
                if (!lit)
                    res.Add(new ProjectProblem { Check = "lights.vertex-black", Severity = ProblemSeverity.Warning, File = EntFile(e), Name = e.Name, Position = e.Position, Target = e, Text = (int)(f * 100) + "% of the vertices have colour 0 R and G near 0 (no ambient) and there's no light within ~15 m: a black model at night; use the 'Black vertices' render mode" });
            }
            return res;
        }

        // ---------------------------------------------------------------------------------------------------------------- 2.6 bounds

        public static List<ProjectProblem> CheckBounds(List<YmapFile> ymaps, List<YtypFile> ytyps, GameFileCache cache, Action<string> progress, Func<bool> cancelled)
        {
            var res = new List<ProjectProblem>();
            foreach (var y in ymaps)
            {
                var ents = y.AllEntities;
                if ((ents == null) || (ents.Length == 0)) continue;
                var emin = y._CMapData.entitiesExtentsMin; var emax = y._CMapData.entitiesExtentsMax;
                var smin = y._CMapData.streamingExtentsMin; var smax = y._CMapData.streamingExtentsMax;
                string fn = ShortName(y);
                if ((MathCompat.NearEqual(emin, Vector3.Zero)) && (MathCompat.NearEqual(emax, Vector3.Zero)))
                {
                    res.Add(new ProjectProblem { Check = "bounds.extents", Severity = ProblemSeverity.Warning, File = fn, Name = fn, Target = y, Text = "the entities extents are zero: the ymap streams in only at the origin" });
                    continue;
                }
                int outside = 0;
                YmapEntityDef firstOut = null;
                foreach (var e in ents)
                {
                    if (e == null) continue;
                    var p = e.Position;
                    if ((p.X < emin.X - 1) || (p.Y < emin.Y - 1) || (p.Z < emin.Z - 1) || (p.X > emax.X + 1) || (p.Y > emax.Y + 1) || (p.Z > emax.Z + 1))
                    {
                        outside++;
                        if (firstOut == null) firstOut = e;
                    }
                }
                if (outside > 0)
                    res.Add(new ProjectProblem { Check = "bounds.extents", Severity = ProblemSeverity.Warning, File = fn, Name = firstOut.Name, Position = firstOut.Position, Target = firstOut, Text = outside + " entit" + (outside == 1 ? "y is" : "ies are") + " outside the ymap's entities extents (" + EntFile(firstOut) + "): they pop out at the edge of the streamed area" });
                if ((!MathCompat.NearEqual(smin, Vector3.Zero)) || (!MathCompat.NearEqual(smax, Vector3.Zero)))
                {
                    if ((smin.X > emin.X + 0.5f) || (smin.Y > emin.Y + 0.5f) || (smax.X < emax.X - 0.5f) || (smax.Y < emax.Y - 0.5f))
                        res.Add(new ProjectProblem { Check = "bounds.extents", Severity = ProblemSeverity.Warning, File = fn, Name = fn, Target = y, Text = "the streaming extents don't cover the entities extents: the ymap can unload while its entities are still in view" });
                }
            }

            if ((cache != null) && cache.IsInited)
            {
                var archs = ytyps.Where(y => y.AllArchetypes != null).SelectMany(y => y.AllArchetypes).Where(a => a != null).ToList();
                var drawables = LoadDrawables(archs.Where(a => TryProjectModel(a, cache, out _, out _, out _)), cache, cancelled, 15);
                foreach (var kv in drawables)
                {
                    var a = kv.Key; var d = kv.Value;
                    var amin = a.BBMin; var amax = a.BBMax;
                    var dmin = d.BoundingBoxMin; var dmax = d.BoundingBoxMax;
                    if ((MathCompat.NearEqual(dmin, Vector3.Zero)) && (MathCompat.NearEqual(dmax, Vector3.Zero))) continue;
                    var size = MathCompat.Max(dmax - dmin, new Vector3(1f));
                    var under = MathCompat.Max(amin - dmin, Vector3.Zero) + MathCompat.Max(dmax - amax, Vector3.Zero); //how much the model sticks out of the archetype's box
                    float tol = Math.Max(0.5f, 0.1f * Math.Max(size.X, Math.Max(size.Y, size.Z)));
                    if ((under.X > tol) || (under.Y > tol) || (under.Z > tol))
                        res.Add(new ProjectProblem { Check = "bounds.archetype", Severity = ProblemSeverity.Warning, File = a.Ytyp != null ? ShortName(a.Ytyp) : "", Name = a.Name, Target = a, Text = "the archetype's bounding box (" + F(amin.X) + ".." + F(amax.X) + ", " + F(amin.Y) + ".." + F(amax.Y) + ", " + F(amin.Z) + ".." + F(amax.Z) + ") is smaller than the model's (" + F(dmin.X) + ".." + F(dmax.X) + ", " + F(dmin.Y) + ".." + F(dmax.Y) + ", " + F(dmin.Z) + ".." + F(dmax.Z) + "): it can be culled while still visible" });
                }
            }
            return res;
        }
    }
}
