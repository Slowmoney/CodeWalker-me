using CodeWalker.GameFiles;
using CodeWalker.Gfx;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CodeWalker.Project
{
    /// <summary>A Scaleform movie (.gfx) found next to the project: loose, or inside an archive</summary>
    public class GfxSource
    {
        public string Name;       //the file name
        public string Path;       //the path (virtual when it is inside an archive)
        public string Resource;   //the folder (resource) or the archive it lies in: the same movie in two of them is a conflict

        public byte[] Read() { return ProjectRpf.ReadAllBytes(Path); }

        private static readonly string[] ResourceMarkers = { "resource.toml", "resource.cfg", "fxmanifest.lua", "__resource.lua" };

        /// <summary>
        /// The movies of the project's archives, and the loose ones in the folder of the project's resource (the folder with resource.toml, or the folder of the files)
        /// and in the resources next to it.
        /// </summary>
        public static List<GfxSource> Find(IEnumerable<string> projectPaths)
        {
            var res = new List<GfxSource>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var rpfs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in projectPaths)
            {
                if (string.IsNullOrEmpty(p)) continue;
                string rpf, inner;
                if (ProjectRpf.TrySplit(p, out rpf, out inner)) { rpfs.Add(rpf); try { dirs.Add(System.IO.Path.GetDirectoryName(rpf)); } catch (Exception) { } }
                else { try { dirs.Add(System.IO.Path.GetDirectoryName(p)); } catch (Exception) { } }
            }

            foreach (var rpf in rpfs)
            {
                try
                {
                    foreach (var vp in ProjectRpf.EnumerateFiles(rpf, n => n.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase)))
                        if (seen.Add(vp)) res.Add(new GfxSource { Name = System.IO.Path.GetFileName(vp), Path = vp, Resource = rpf });
                }
                catch (Exception) { }
            }

            //the roots of the resources: the folder with resource.toml above each folder of the project, and the folders next to it
            var roots = new List<string>();
            foreach (var d in dirs)
            {
                if (string.IsNullOrEmpty(d)) continue;
                string root = null, cur = d;
                for (int i = 0; (i < 8) && !string.IsNullOrEmpty(cur); i++)
                {
                    if (ResourceMarkers.Any(m => File.Exists(System.IO.Path.Combine(cur, m)))) { root = cur; break; }
                    try { cur = System.IO.Path.GetDirectoryName(cur); } catch (Exception) { cur = null; }
                }
                if (root == null) root = d;
                if (!roots.Contains(root, StringComparer.OrdinalIgnoreCase)) roots.Add(root);
            }
            var all = new List<string>(roots);
            foreach (var r in roots)
            {
                try
                {
                    var parent = System.IO.Path.GetDirectoryName(r);
                    if (string.IsNullOrEmpty(parent)) continue;
                    foreach (var sib in Directory.GetDirectories(parent).Take(300))
                        if (!all.Contains(sib, StringComparer.OrdinalIgnoreCase)) all.Add(sib);
                }
                catch (Exception) { }
            }
            int budget = 4000; //folders looked into, over all
            foreach (var root in all)
            {
                var stack = new Stack<KeyValuePair<string, int>>();
                stack.Push(new KeyValuePair<string, int>(root, 0));
                while ((stack.Count > 0) && (budget-- > 0))
                {
                    var cur = stack.Pop();
                    try
                    {
                        foreach (var f in Directory.GetFiles(cur.Key, "*.gfx"))
                            if (seen.Add(f)) res.Add(new GfxSource { Name = System.IO.Path.GetFileName(f), Path = f, Resource = root });
                        if (cur.Value < 6)
                            foreach (var sub in Directory.GetDirectories(cur.Key)) stack.Push(new KeyValuePair<string, int>(sub, cur.Value + 1));
                    }
                    catch (Exception) { }
                }
            }
            return res;
        }
    }

    // The checks of interiors that are not about the files of the map itself: the LOD parent, the timecycle, the baked light and the minimap movie.
    //   mlo.lod-parent mlo.timecycle mlo.vertex-light mlo.minimap mlo.minimap-dup
    public static partial class ProjectDiagnostics
    {
        private static readonly Regex IntMovieName = new Regex(@"^int([0-9]+|[0-9a-f]{8})\.gfx$", RegexOptions.IgnoreCase);

        private static bool IsMovieOf(string fileName, uint hash)
        {
            var m = IntMovieName.Match(fileName ?? "");
            if (!m.Success) return false;
            string v = m.Groups[1].Value;
            uint dec, hex;
            if (uint.TryParse(v, out dec) && (dec == hash)) return true;
            return uint.TryParse(v, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out hex) && (hex == hash);
        }

        private static void CollectGfxNames(GfxFile f, HashSet<string> labels, HashSet<string> names)
        {
            Action<GfxTimeline> scan = tl =>
            {
                foreach (var l in tl.Labels.Keys) labels.Add(l);
                foreach (var frame in tl.Frames)
                    foreach (var op in frame)
                        if (!string.IsNullOrEmpty(op.Name)) names.Add(op.Name);
            };
            scan(f.Root);
            foreach (var c in f.Characters.Values)
            {
                var sp = c as GfxSprite;
                if (sp != null) scan(sp.Timeline);
                if (!string.IsNullOrEmpty(c.Name)) names.Add(c.Name);
            }
            foreach (var e in f.Exports) names.Add(e);
            foreach (var s in f.ScriptStrings) names.Add(s);   //clips that the scripts make themselves (attachMovie)
        }

        //the share of the colour 0 vertices of a model that have R and G at 255 (the vertex colour that holds no baked light)
        private static void FlatVertexCount(DrawableBase d, ref long total, ref long flat)
        {
            var models = HighModels(d);
            if (models == null) return;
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
                        if ((c.R >= 250) && (c.G >= 250)) flat++;
                    }
                }
            }
        }

        public static List<ProjectProblem> CheckMloExtra(List<YmapFile> ymaps, List<YtypFile> ytyps, ProjectFileSet files, GameFileCache cache, Action<string> progress, Func<bool> cancelled)
        {
            var res = new List<ProjectProblem>();
            bool haveCache = (cache != null) && cache.IsInited;

            var instances = new List<KeyValuePair<YmapFile, YmapEntityDef>>();
            foreach (var y in ymaps)
            {
                if (y.AllEntities == null) continue;
                foreach (var e in y.AllEntities) if ((e != null) && (e.MloInstance != null)) instances.Add(new KeyValuePair<YmapFile, YmapEntityDef>(y, e));
            }

            //the movies
            List<GfxSource> gfx = new List<GfxSource>();
            if (files != null)
            {
                if (files.Gfx == null)
                {
                    progress?.Invoke("Looking for the minimap movies (.gfx)...");
                    try { files.Gfx = GfxSource.Find(files.Paths); } catch (Exception) { files.Gfx = new List<GfxSource>(); }
                }
                gfx = files.Gfx;
            }

            //-- mlo.minimap-dup: the same int<hash>.gfx in two resources
            foreach (var grp in gfx.Where(g => IntMovieName.IsMatch(g.Name)).GroupBy(g => g.Name.ToLowerInvariant()))
            {
                var resources = grp.Select(g => g.Resource).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (resources.Count < 2) continue;
                res.Add(new ProjectProblem
                {
                    Check = "mlo.minimap-dup", Severity = ProblemSeverity.Warning, File = grp.Key, Name = grp.Key,
                    Text = "the movie is in " + resources.Count + " resources (" + string.Join(", ", resources.Take(4).Select(r => System.IO.Path.GetFileName(r.TrimEnd('\\', '/')))) + (resources.Count > 4 ? ", ..." : "") + "): the game loads one of them and it is undefined which. Keep it in one resource",
                });
            }

            if (instances.Count == 0) return res;

            var parentOf = ParentYmapResolver(ymaps, h => FindParentYmap(h, cache));
            var projArch = new Dictionary<uint, Archetype>();
            if (ytyps != null)
                foreach (var yt in ytyps) if (yt?.AllArchetypes != null) foreach (var a in yt.AllArchetypes) if (a != null) projArch[a.Hash.Hash] = a;

            //the timecycle modifiers that are known: the game's (when the world has loaded them) and the DLC's
            var timecycles = new HashSet<uint>();
            if ((cache != null) && (cache.TimeCycleModsDict != null)) foreach (var k in cache.TimeCycleModsDict.Keys) timecycles.Add(k);
            if (files != null) foreach (var k in files.Mlo.TimecycleMods) timecycles.Add(k);
            bool timecycleSkipped = false;

            var seen = new HashSet<uint>();
            int n = 0;
            foreach (var kv in instances)
            {
                if ((cancelled != null) && cancelled()) break;
                var ymap = kv.Key; var ent = kv.Value;
                uint archHash = ent._CEntityDef.archetypeName.Hash;
                string archName = HashName(archHash);
                string yname = ShortName(ymap);
                progress?.Invoke("Checking the interior " + archName + " (" + (++n) + " of " + instances.Count + ")...");

                //-- mlo.lod-parent: without an interior LOD parent (flag 64) the interior only fills within its radius + 40 m
                var pymap = parentOf(ymap);
                int pind = ent._CEntityDef.parentIndex;
                string lodText = null;
                if (pind < 0)
                    lodText = "the interior instance has no LOD parent (parentIndex " + pind + "): it fills only within its radius + 40 m, farther away you see empty windows. Give it a LOD parent with the 'Interior LOD' flag (64) that stands in for the interior from afar";
                else
                {
                    var parent = FindLodParent(ent, ymap, pymap);
                    if (parent != null)
                    {
                        if ((parent._CEntityDef.flags & 64) == 0)
                            lodText = "its LOD parent " + parent.Name + " (" + EntFile(parent) + ") doesn't have the 'Interior LOD' flag (64): the game doesn't use it for the interior, which fills only within its radius + 40 m (farther away you see empty windows)";
                    }
                }
                if (lodText != null)
                    res.Add(new ProjectProblem { Check = "mlo.lod-parent", Severity = ProblemSeverity.Warning, File = yname, Name = archName, Position = ent.Position, Target = ent, Text = lodText });

                //-- the rest is per interior
                if (!seen.Add(archHash)) continue;
                var mlo = FindMlo(archHash, ytyps, cache);
                if (mlo == null) continue;
                string mfile = (mlo.Ytyp != null) ? ShortName(mlo.Ytyp) : yname;
                Func<string, ProblemSeverity, string, ProjectProblem> mk = (check, sev, text) =>
                    new ProjectProblem { Check = check, Severity = sev, File = mfile, Name = archName, Position = ent.Position, Text = text, Target = mlo };

                //-- mlo.timecycle
                var rooms = mlo.rooms ?? new MCMloRoomDef[0];
                if (timecycles.Count == 0) timecycleSkipped = rooms.Any(r => (r._Data.timecycleName != 0) || (r._Data.secondaryTimecycleName != 0));
                else
                {
                    for (int i = 0; i < rooms.Length; i++)
                    {
                        var r = rooms[i]; if (r == null) continue;
                        foreach (var tc in new[] { r._Data.timecycleName, r._Data.secondaryTimecycleName })
                        {
                            if ((tc == 0) || timecycles.Contains(tc.Hash)) continue;
                            res.Add(mk("mlo.timecycle", ProblemSeverity.Error, "room " + i + " (" + r.RoomName + ") uses the timecycle modifier " + HashName(tc.Hash) + ", which isn't in any timecycle_mods file of the game or of the DLC's TIMECYCLEMOD_FILE: the interior is lit with the default light"));
                        }
                    }
                }

                //-- mlo.vertex-light: the models of the rooms hold no baked light
                if (haveCache && (mlo.entities != null))
                {
                    var archs = new List<Archetype>();
                    foreach (var me in mlo.entities)
                    {
                        if (me == null) continue;
                        uint h = me._Data.archetypeName.Hash;
                        Archetype a;
                        if (!projArch.TryGetValue(h, out a)) a = cache.GetArchetype(h);
                        if (a != null) archs.Add(a);
                    }
                    var drawables = LoadDrawables(archs, cache, cancelled);
                    long total = 0, flat = 0;
                    foreach (var d in drawables.Values.Distinct()) FlatVertexCount(d, ref total, ref flat);
                    if ((total >= 500) && (flat >= total * 0.99))
                        res.Add(mk("mlo.vertex-light", ProblemSeverity.Info, "the vertex colours of the rooms' models are 255/255 everywhere (" + total + " vertices in " + drawables.Count + " models): no baked light or ambient occlusion, so the interior looks flat and glows at night. Bake the lighting into the vertex colours"));
                }

                //-- mlo.minimap
                var movies = gfx.Where(g => IsMovieOf(g.Name, archHash)).ToList();
                string expected = "int" + archHash + ".gfx";
                if (movies.Count == 0)
                {
                    res.Add(mk("mlo.minimap", ProblemSeverity.Error, "no " + expected + " (joaat of the interior's name) in the project or its DLC folders: the minimap shows nothing inside the interior" + ((gfx.Count == 0) ? " (no .gfx at all was found next to the project's files)" : "")));
                    continue;
                }
                var movie = movies[0];
                GfxFile f;
                try { f = GfxFile.Load(movie.Read(), movie.Path); }
                catch (Exception ex)
                {
                    res.Add(mk("mlo.minimap", ProblemSeverity.Error, movie.Name + " can't be read: " + ex.Message));
                    continue;
                }
                var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                CollectGfxNames(f, labels, names);
                var problems = new List<string>();
                if (!labels.Contains("INT" + archHash) && !labels.Contains("INT" + archHash.ToString("X8")))
                    problems.Add("no frame label INT" + archHash);
                if (!names.Contains("interior"))
                    problems.Add("no 'interior' clip");
                if (!f.TagCounts.ContainsKey(1000) && (f.ExporterInfo.Count == 0))
                    problems.Add("no GFX_ExporterInfo (it wasn't exported with the Scaleform exporter)");
                bool called = false;
                try
                {
                    var m = new GfxMovie(f, null);
                    for (int i = 0; (i < 8) && !called; i++)
                    {
                        if (i > 0) m.Step();
                        called = m.Output.Any(l => Regex.IsMatch(l, @"^-> game: INTERIOR_IS_LOADED\(\s*3\b"));
                    }
                }
                catch (Exception) { }
                if (!called)
                    problems.Add("playing it doesn't call INTERIOR_IS_LOADED(3, ...)");
                if (problems.Count > 0)
                    res.Add(mk("mlo.minimap", ProblemSeverity.Error, movie.Name + " doesn't follow the minimap template: " + string.Join("; ", problems)));

                var missingFloors = rooms.Where(r => r != null).Select(r => r._Data.floorId).Distinct().OrderBy(x => x)
                    .Where(fl => !names.Contains("level_" + fl) && !((fl < 0) && names.Contains("level_u" + (-fl)))).ToList();
                if (missingFloors.Count > 0)
                    res.Add(mk("mlo.minimap", ProblemSeverity.Warning, movie.Name + " has no clip level_N for the floor" + (missingFloors.Count > 1 ? "s " : " ") + string.Join(", ", missingFloors) + " (the floorId of the rooms): the minimap can't show " + (missingFloors.Count > 1 ? "them" : "it")));
            }

            if (timecycleSkipped)
                res.Add(new ProjectProblem { Check = "mlo.timecycle", Severity = ProblemSeverity.Info, File = "", Name = "", Text = "no timecycle modifiers are known (the game's timecycle_mods aren't loaded and the DLC has no TIMECYCLEMOD_FILE next to the project): the room timecycles weren't checked" });
            return res;
        }
    }
}
