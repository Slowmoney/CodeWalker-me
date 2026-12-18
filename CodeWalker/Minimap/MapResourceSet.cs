using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CodeWalker.Minimap
{
    public enum MapSource { Project, Game, Missing }

    /// <summary>One resource of the map: where it comes from and how to read it. Reading happens on demand (Read), never while the set is built.</summary>
    public sealed class MapResource
    {
        public MapResourceKind Kind;
        public string Name;       //lower case file name
        public int A, B;          //row/column or x/y, see MapResourceName
        public uint Hash;         //the number of int<hash>.gfx
        public MapSource Source;
        public string Path;       //the file on disk, or the archive that holds it
        public string EntryPath;  //the path inside the archive (null for a loose file)
        public RpfFileEntry Entry;//the entry inside an archive (null for a loose file): needed to open resource files (ytd, ydd) that come from archives
        public Func<byte[]> Read; //null when the resource is missing
        public string Note;       //why something is wrong with it (an archive that can't be read...)

        public override string ToString() { return Name + " [" + Source + "]"; }
    }

    /// <summary>
    /// An immutable snapshot of everything the map emulator knows about: the project's resources and, for what the project does not
    /// replace, the game's. Built on a worker thread, swapped in whole.
    /// </summary>
    public sealed class MapResourceSet
    {
        private readonly List<MapResource> all;
        private readonly Dictionary<string, MapResource> byKey;
        private readonly GameFileCache game;

        public IReadOnlyList<MapResource> All { get { return all; } }
        public IReadOnlyList<string> Ignored { get; private set; }
        /// <summary>An archive of the project replaces the game's whole vector layer (minimap.rpf), even when it is empty.</summary>
        public bool ProjectVectorArchive { get; private set; }
        /// <summary>An archive of the project replaces the game's raster tiles (scaleform_web.rpf and the like).</summary>
        public bool ProjectBitmapArchive { get; private set; }

        private MapResourceSet(List<MapResource> items, IEnumerable<string> ignored, bool vectorArchive, bool bitmapArchive, GameFileCache game)
        {
            this.all = items;
            this.game = game;
            Ignored = ignored.ToList();
            ProjectVectorArchive = vectorArchive;
            ProjectBitmapArchive = bitmapArchive;
            byKey = new Dictionary<string, MapResource>();
            foreach (var r in items)
            {
                var key = (r.Kind == MapResourceKind.Archive) ? "Archive:" + r.Path : KeyOf(r.Kind, r.A, r.B, r.Hash, r.Name);
                MapResource old;
                if (!byKey.TryGetValue(key, out old) || Replaces(r, old)) byKey[key] = r;
            }
        }

        /// <summary>When a name is listed twice the later one wins, except that a separate file always beats a file inside an archive of the project.</summary>
        internal static bool Replaces(MapResource candidate, MapResource existing)
        {
            bool existingLoose = (existing.EntryPath == null) && (existing.Source == MapSource.Project);
            bool candidateInArchive = (candidate.EntryPath != null);
            return !(existingLoose && candidateInArchive);
        }

        /// <summary>For tests and for building by hand.</summary>
        public static MapResourceSet FromItems(IEnumerable<MapResource> items, bool vectorArchive = false, bool bitmapArchive = false, GameFileCache game = null)
        {
            return new MapResourceSet(items.ToList(), new string[0], vectorArchive, bitmapArchive, game);
        }
        internal static MapResourceSet Make(List<MapResource> items, IEnumerable<string> ignored, bool vectorArchive, bool bitmapArchive, GameFileCache game)
        {
            return new MapResourceSet(items, ignored, vectorArchive, bitmapArchive, game);
        }

        internal static string KeyOf(MapResourceKind kind, int a, int b, uint hash, string name)
        {
            switch (kind)
            {
                case MapResourceKind.RadarTile:
                case MapResourceKind.PauseTile:
                case MapResourceKind.VectorTile: return kind + ":" + a + ":" + b;
                case MapResourceKind.InteriorMovie: return kind + ":" + hash;
                default: return kind + ":" + (name ?? "").ToLowerInvariant();
            }
        }

        /// <summary>The floor plan movie int&lt;hash&gt;.gfx of an interior: the project's, else a Missing entry (the game's interiors are not searched).</summary>
        public MapResource ResolveInterior(uint hash)
        {
            MapResource found;
            if (byKey.TryGetValue(KeyOf(MapResourceKind.InteriorMovie, 0, 0, hash, null), out found)) return found;
            return new MapResource { Kind = MapResourceKind.InteriorMovie, Name = "int" + hash + ".gfx", Hash = hash, Source = MapSource.Missing };
        }

        private static bool IsBitmapRole(MapResourceKind k) { return (k == MapResourceKind.RadarTile) || (k == MapResourceKind.PauseTile) || (k == MapResourceKind.LodTile); }

        /// <summary>The resource to use for a role: the project's file, else (unless an archive of the project replaces the role) the game's, else a Missing entry.</summary>
        public MapResource Resolve(MapResourceKind kind, int a, int b)
        {
            string name = NameOf(kind, a, b);
            MapResource found;
            if (byKey.TryGetValue(KeyOf(kind, a, b, 0, name), out found)) return found;

            bool replaced = ((kind == MapResourceKind.VectorTile) && ProjectVectorArchive) || (IsBitmapRole(kind) && ProjectBitmapArchive);
            if (!replaced && (game != null) && (name != null))
            {
                var entry = GameEntry(kind, name);
                if (entry != null)
                {
                    return new MapResource
                    {
                        Kind = kind, Name = name, A = a, B = b, Source = MapSource.Game,
                        Path = entry.File?.Path, EntryPath = entry.Path, Entry = entry,
                        Read = () => entry.File.ExtractFile(entry),
                    };
                }
            }
            return new MapResource { Kind = kind, Name = name ?? "", A = a, B = b, Source = MapSource.Missing };
        }

        private RpfFileEntry GameEntry(MapResourceKind kind, string name)
        {
            try
            {
                uint h = JenkHash.GenHash(System.IO.Path.GetFileNameWithoutExtension(name));
                switch (kind)
                {
                    case MapResourceKind.RadarTile:
                    case MapResourceKind.PauseTile:
                    case MapResourceKind.LodTile: return game.GetYtdEntry(h);
                    case MapResourceKind.VectorTile: return game.GetYddEntry(h);
                }
            }
            catch (Exception) { }
            return null;
        }

        internal static string NameOf(MapResourceKind kind, int a, int b)
        {
            switch (kind)
            {
                case MapResourceKind.RadarTile: return "minimap_" + a + "_" + b + ".ytd";
                case MapResourceKind.PauseTile: return "minimap_sea_" + a + "_" + b + ".ytd";
                case MapResourceKind.VectorTile: return "minimap_" + a + "_" + b + ".ydd";
                case MapResourceKind.LodTile: return "minimap_lod_128.ytd";
                case MapResourceKind.Tunables: return "minimap.ymt";
                case MapResourceKind.ZoomData: return "mapzoomdata.meta";
            }
            return null;
        }
    }

    public static class MapResourceResolver
    {
        /// <summary>
        /// Looks at the files, folders and archives of the project's list and sorts them by what they are for. Nothing is read from the
        /// files here (only archives are opened, to see what is inside); a broken file or a path that has gone is noted, never thrown.
        /// When a name is listed twice the later one wins.
        /// </summary>
        public static MapResourceSet Build(IEnumerable<string> fullPaths, GameFileCache game)
        {
            var items = new List<MapResource>();
            var index = new Dictionary<string, int>();
            var ignored = new List<string>();
            bool vectorArchive = false, bitmapArchive = false;

            Action<MapResource> add = r =>
            {
                var key = (r.Kind == MapResourceKind.Archive) ? "Archive:" + r.Path : MapResourceSet.KeyOf(r.Kind, r.A, r.B, r.Hash, r.Name); //archives are told apart by path: many are called dlc.rpf
                int i;
                if (index.TryGetValue(key, out i)) { if (MapResourceSet.Replaces(r, items[i])) items[i] = r; }
                else { index[key] = items.Count; items.Add(r); }
            };

            foreach (var path in fullPaths ?? new string[0])
            {
                if (string.IsNullOrWhiteSpace(path)) continue;
                try
                {
                    if (Directory.Exists(path))
                    {
                        foreach (var file in FilesOf(path, ignored).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                        {
                            try { AddFile(file, add, ignored, ref vectorArchive, ref bitmapArchive); }
                            catch (Exception ex) { ignored.Add("(" + ex.Message + ") " + file); } //one bad file does not take the rest of the folder
                        }
                    }
                    else if (File.Exists(path)) AddFile(path, add, ignored, ref vectorArchive, ref bitmapArchive);
                    else ignored.Add("(not found) " + path);
                }
                catch (Exception ex) { ignored.Add("(" + ex.Message + ") " + path); }
            }
            return MapResourceSet.Make(items, ignored, vectorArchive, bitmapArchive, game);
        }

        /// <summary>All files under a folder; a sub folder that can't be read is noted and skipped, the rest is still listed.</summary>
        private static List<string> FilesOf(string dir, List<string> ignored)
        {
            var res = new List<string>();
            var todo = new Stack<string>(); todo.Push(dir);
            while (todo.Count > 0)
            {
                var d = todo.Pop();
                try
                {
                    res.AddRange(Directory.GetFiles(d));
                    foreach (var sub in Directory.GetDirectories(d)) todo.Push(sub);
                }
                catch (Exception ex) { ignored.Add("(" + ex.Message + ") " + d); }
            }
            return res;
        }

        private static void AddFile(string file, Action<MapResource> add, List<string> ignored, ref bool vectorArchive, ref bool bitmapArchive)
        {
            var fname = System.IO.Path.GetFileName(file).ToLowerInvariant();
            var cls = MapResourceClassifier.Classify(fname);
            if (cls.Kind == MapResourceKind.Unknown) { ignored.Add(file); return; }

            if (cls.Kind == MapResourceKind.Archive)
            {
                var arc = new MapResource { Kind = cls.Kind, Name = fname, Source = MapSource.Project, Path = file };
                arc.Read = () => File.ReadAllBytes(file);
                //the role is known by the name for the archives the game has (minimap.rpf = vector layer, scaleform_web.rpf = raster tiles), so an empty
                //minimap.rpf still means "no vector at all"; any other archive takes the role of what it holds
                bool vec = (fname == "minimap.rpf"), bmp = (fname == "scaleform_web.rpf") || (fname == "scaleform_generic.rpf");
                try
                {
                    var rpf = new RpfFile(file, fname); //the second is the path inside the tree: a drive letter in it makes the scan skip the nested archives
                    rpf.ScanStructure(s => { }, s => { });
                    if (rpf.LastException != null) arc.Note = "cannot be read: " + rpf.LastException.Message;
                    //the archives inside the archive too (a dlc.rpf holds x64/data/cdimages/*.rpf, which hold the movies)
                    var todo = new Stack<RpfFile>(); todo.Push(rpf);
                    while (todo.Count > 0)
                    {
                        var cur = todo.Pop();
                        foreach (var child in cur.Children ?? new List<RpfFile>()) todo.Push(child);
                        foreach (var en in cur.AllEntries ?? new List<RpfEntry>())
                        {
                            var fe = en as RpfFileEntry;
                            if (fe == null) continue;
                            var ec = MapResourceClassifier.Classify(fe.Name);
                            if ((ec.Kind == MapResourceKind.Unknown) || (ec.Kind == MapResourceKind.Archive)) continue;
                            if (ec.Kind == MapResourceKind.VectorTile) vec = true;
                            if ((ec.Kind == MapResourceKind.RadarTile) || (ec.Kind == MapResourceKind.PauseTile) || (ec.Kind == MapResourceKind.LodTile)) bmp = true;
                            var entry = fe; var owner = cur;
                            add(new MapResource
                            {
                                Kind = ec.Kind, Name = entry.Name.ToLowerInvariant(), A = ec.A, B = ec.B, Hash = ec.Hash, Source = MapSource.Project,
                                Path = file, EntryPath = entry.Path, Entry = entry, Read = () => owner.ExtractFile(entry),
                            });
                        }
                    }
                }
                catch (Exception ex) { arc.Note = "cannot be read: " + ex.Message; }
                if (vec) vectorArchive = true;
                if (bmp) bitmapArchive = true;
                add(arc);
                return;
            }

            add(new MapResource
            {
                Kind = cls.Kind, Name = fname, A = cls.A, B = cls.B, Hash = cls.Hash, Source = MapSource.Project,
                Path = file, Read = () => File.ReadAllBytes(file),
            });
        }
    }

    public static class MapFiles
    {
        /// <summary>Opens a resource file (ytd, ydd...) of the set, wherever it comes from. Null with the reason in <paramref name="error"/> when it can't be read.</summary>
        public static T Load<T>(MapResource r, out string error) where T : class, PackedFile, new()
        {
            error = null;
            try
            {
                if ((r == null) || (r.Read == null)) { error = (r?.Name ?? "the file") + " is not there"; return null; }
                var data = r.Read();
                if ((data == null) || (data.Length < 16)) { error = r.Name + " is empty or too short"; return null; }
                if (r.Entry != null)
                {
                    //from an archive: the data is already unpacked, the entry says how to read it
                    var file = RpfFile.GetFile<T>(r.Entry, data);
                    if (file == null) { error = r.Name + " could not be opened"; return null; }
                    return file;
                }
                //a loose file is a packed resource with its own header
                var loose = new T();
                RpfFile.LoadResourceFile(loose, data, 0);
                return loose;
            }
            catch (Exception ex)
            {
                error = r?.Name + " cannot be read: " + ex.Message;
                return null;
            }
        }
    }
}
