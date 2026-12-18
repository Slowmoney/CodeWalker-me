using CodeWalker.GameFiles;
using CodeWalker.Gfx;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CodeWalker.Minimap
{
    /// <summary>An MLO of the project and the floor plan movie (int&lt;hash&gt;.gfx) it needs.</summary>
    public sealed class MapInterior
    {
        public string Name;
        public uint Hash;
        public List<int> Floors = new List<int>();   //floorId of its rooms, without repeats, ascending
        public MapResource Movie;                    //the movie (Source = Missing when there is none)
    }

    /// <summary>What was read from a floor plan movie.</summary>
    public sealed class MapInteriorInfo
    {
        public string Error;
        public HashSet<string> Labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   //frame labels of the main timeline
        public bool HasInteriorClip;                                                             //a clip named "interior" is placed on the main timeline
        public HashSet<string> Levels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   //level_N / level_uN clips inside it
        public List<string> GameCalls = new List<string>();                                      //what the movie asked of the game ("-> game: ..." in the player's output)
        public List<string> PlayerNotes = new List<string>();                                    //what the player could not run: not part of the file's fault
        public List<string> Output = new List<string>();
    }

    public static class MapInteriors
    {
        /// <summary>The name of the clip holding a floor: 0 -> level_0, 2 -> level_2, -1 -> level_u1 (below ground).</summary>
        public static string LevelName(int floorId) { return floorId >= 0 ? "level_" + floorId : "level_u" + (-floorId); }

        /// <summary>The MLOs of the ytyp files, each with the movie the set has for it.</summary>
        public static List<MapInterior> Of(IEnumerable<YtypFile> ytyps, MapResourceSet set)
        {
            var res = new List<MapInterior>();
            if (ytyps == null) return res;
            foreach (var y in ytyps)
            {
                if (y?.AllArchetypes == null) continue;
                foreach (var mlo in y.AllArchetypes.OfType<MloArchetype>())
                {
                    uint h = mlo._BaseArchetypeDef.name.Hash;
                    if (h == 0) h = mlo.Hash.Hash;
                    string name;
                    try { name = mlo.Name; } catch (Exception) { name = h.ToString(); }
                    var it = new MapInterior { Name = name, Hash = h, Movie = set.ResolveInterior(h) };
                    if (mlo.rooms != null) it.Floors = mlo.rooms.Where(r => r != null).Select(r => r._Data.floorId).Distinct().OrderBy(f => f).ToList();
                    res.Add(it);
                }
            }
            return res;
        }

        /// <summary>Opens a floor plan movie and plays its first frame. Never throws: a file that can't be read comes back with Error set.</summary>
        public static MapInteriorInfo Read(MapResource movie)
        {
            var info = new MapInteriorInfo();
            try
            {
                if ((movie == null) || (movie.Read == null)) { info.Error = (movie?.Name ?? "the movie") + " is not there"; return info; }
                var file = GfxFile.Load(movie.Read(), movie.Path);
                foreach (var l in file.Root.Labels.Keys) info.Labels.Add(l);
                for (int fr = 0; fr < file.Root.FrameCount; fr++)
                    foreach (var item in file.Root.GetDisplayList(fr))
                    {
                        if (!string.Equals(item.Name, "interior", StringComparison.OrdinalIgnoreCase)) continue;
                        GfxCharacter ch;
                        if (!file.Characters.TryGetValue(item.CharId, out ch)) continue;
                        var sprite = ch as GfxSprite;
                        if (sprite == null) continue;
                        info.HasInteriorClip = true;
                        for (int f2 = 0; f2 < sprite.Timeline.FrameCount; f2++)
                            foreach (var inner in sprite.Timeline.GetDisplayList(f2))
                                if (!string.IsNullOrEmpty(inner.Name) && inner.Name.StartsWith("level_", StringComparison.OrdinalIgnoreCase)) info.Levels.Add(inner.Name);
                    }
                var m = new GfxMovie(file, null);
                foreach (var line in m.Output)
                {
                    info.Output.Add(line);
                    if (line.StartsWith("-> game: ")) info.GameCalls.Add(line.Substring("-> game: ".Length));
                    else if (line.StartsWith("(")) info.PlayerNotes.Add(line);
                }
            }
            catch (Exception ex)
            {
                info.Error = (movie?.Name ?? "the movie") + " cannot be read: " + ex.Message;
            }
            return info;
        }

        /// <summary>
        /// Looks for a content.xml next to the movie (up to two folders above) and tells whether it names the movie or the archive holding it.
        /// Null when there is no content.xml to judge by.
        /// </summary>
        public static bool? IsNamedInContentXml(MapResource movie)
        {
            try
            {
                if (string.IsNullOrEmpty(movie.Path)) return null;
                var dir = Path.GetDirectoryName(movie.Path);
                for (int up = 0; (up < 3) && !string.IsNullOrEmpty(dir); up++, dir = Path.GetDirectoryName(dir))
                {
                    var cx = Path.Combine(dir, "content.xml");
                    if (!File.Exists(cx)) continue;
                    var text = File.ReadAllText(cx);
                    if (text.IndexOf(movie.Name, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    if ((movie.EntryPath != null) && (text.IndexOf(Path.GetFileName(movie.Path), StringComparison.OrdinalIgnoreCase) >= 0)) return true;
                    return false;
                }
            }
            catch (Exception) { }
            return null;
        }
    }
}
