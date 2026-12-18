using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace CodeWalker.Minimap
{
    public enum FindingLevel { Error, Warning, Info }

    /// <summary>One line of the "what is needed" panel.</summary>
    public sealed class MapFinding
    {
        public string Id;
        public FindingLevel Level;
        public string Text;
        public bool Assumption;      //the game's behaviour here is guessed, not confirmed
        public MapResource Resource; //what it is about, when it is about one resource
    }

    /// <summary>What is read from a raster tile (ytd) for the checks.</summary>
    public sealed class MapTileInfo
    {
        public string TextureName;
        public int Width, Height, Levels;
        public string Format;
        public string Error;
    }

    /// <summary>What is read from a vector tile (ydd) for the checks.</summary>
    public sealed class MapVectorInfo
    {
        public IList<string> Shaders = new string[0];
        public bool HasColour;
        public int MaxVertices;
        public string Error;
    }

    public sealed class MapCheckContext
    {
        public MapResourceSet Resources;
        public MinimapTunables Tunables = MinimapTunables.Vanilla;
        public bool ProjectTunables;   //minimap.ymt comes from the project
        public string TunablesError;   //why the project's minimap.ymt can't be read
        public MapZoomData Zoom;
        public string ZoomError;
        public RectangleF? Area;       //the world area the project covers (from its ymaps), null when unknown
        public List<YtypFile> Ytyps = new List<YtypFile>();
        public List<YmapFile> Ymaps = new List<YmapFile>();
        public GameFileCache Game;
        private List<MapInterior> interiors;
        /// <summary>The MLOs of the project's ytyp files and their movies (built on first use).</summary>
        public List<MapInterior> Interiors { get { return interiors ?? (interiors = MapInteriors.Of(Ytyps, Resources)); } }
        public Func<MapResource, MapInteriorInfo> InteriorInfoProvider = MapInteriors.Read;
        private readonly Dictionary<MapResource, MapInteriorInfo> interiorCache = new Dictionary<MapResource, MapInteriorInfo>();
        public MapInteriorInfo InteriorInfo(MapResource r) { MapInteriorInfo i; if (!interiorCache.TryGetValue(r, out i)) interiorCache[r] = i = InteriorInfoProvider(r); return i; }

        public Func<MapResource, MapTileInfo> TileInfoProvider = MapChecks.ReadTileInfo;
        public Func<MapResource, MapVectorInfo> VectorInfoProvider = MapChecks.ReadVectorInfo;

        private readonly Dictionary<MapResource, MapTileInfo> tileCache = new Dictionary<MapResource, MapTileInfo>();
        private readonly Dictionary<MapResource, MapVectorInfo> vecCache = new Dictionary<MapResource, MapVectorInfo>();
        public MapTileInfo TileInfo(MapResource r) { MapTileInfo i; if (!tileCache.TryGetValue(r, out i)) tileCache[r] = i = TileInfoProvider(r); return i; }
        public MapVectorInfo VectorInfo(MapResource r) { MapVectorInfo i; if (!vecCache.TryGetValue(r, out i)) vecCache[r] = i = VectorInfoProvider(r); return i; }

        public IEnumerable<MapResource> Project(MapResourceKind k) { return Resources.All.Where(r => (r.Kind == k) && (r.Source == MapSource.Project)); }
    }

    public sealed class MapRule
    {
        public string Id;
        public FindingLevel Level;
        public bool Assumption;
        public Func<MapCheckContext, IEnumerable<MapFinding>> Run;
    }

    /// <summary>
    /// The table of "what is needed" rules: everything known so far about why a map doesn't show up in the game. A new pitfall is one more row.
    /// </summary>
    public static class MapChecks
    {
        public static readonly IReadOnlyList<MapRule> Rules;

        private static MapFinding F(string id, FindingLevel level, string text, MapResource r = null, bool assumption = false)
        {
            return new MapFinding { Id = id, Level = level, Text = text, Resource = r, Assumption = assumption };
        }

        static MapChecks()
        {
            var rules = new List<MapRule>();
            Action<string, FindingLevel, bool, Func<MapCheckContext, IEnumerable<MapFinding>>> add = (id, level, assumption, run) =>
                rules.Add(new MapRule { Id = id, Level = level, Assumption = assumption, Run = run });

            add("radar.tile-missing", FindingLevel.Warning, false, c => TileMissing(c));

            add("radar.unreadable", FindingLevel.Error, false, c =>
                c.Project(MapResourceKind.RadarTile).Select(r => new { r, i = c.TileInfo(r) }).Where(x => x.i.Error != null)
                 .Select(x => F("radar.unreadable", FindingLevel.Error, x.i.Error, x.r)));

            add("pause.unreadable", FindingLevel.Error, false, c =>
                c.Project(MapResourceKind.PauseTile).Select(r => new { r, i = c.TileInfo(r) }).Where(x => x.i.Error != null)
                 .Select(x => F("pause.unreadable", FindingLevel.Error, x.i.Error, x.r)));

            add("vector.unreadable", FindingLevel.Error, false, c =>
                c.Project(MapResourceKind.VectorTile).Select(r => new { r, i = c.VectorInfo(r) }).Where(x => x.i.Error != null)
                 .Select(x => F("vector.unreadable", FindingLevel.Error, x.i.Error, x.r)));

            add("archive.unreadable", FindingLevel.Error, false, c =>
                c.Resources.All.Where(r => (r.Kind == MapResourceKind.Archive) && (r.Source == MapSource.Project) && !string.IsNullOrEmpty(r.Note))
                 .Select(r => F("archive.unreadable", FindingLevel.Error, r.Name + " " + r.Note + (r.Name == "minimap.rpf" ? " (it still replaces the game's vector layer by its name)" : ""), r)));

            add("radar.tile-name", FindingLevel.Warning, false, c => TileNames(c));

            add("radar.tile-format", FindingLevel.Info, false, c =>
                c.Project(MapResourceKind.RadarTile).Select(r => new { r, i = c.TileInfo(r) })
                 .Where(x => (x.i.Error == null) && !((x.i.Width == 512) && (x.i.Height == 512) && IsFormat(x.i.Format, "DXT1")))
                 .Select(x => F("radar.tile-format", FindingLevel.Info, x.r.Name + " is " + x.i.Width + "x" + x.i.Height + " " + Short(x.i.Format) + "; the game's radar tiles are 512x512 DXT1", x.r)));

            add("radar.tile-size", FindingLevel.Warning, true, c =>
                c.Project(MapResourceKind.RadarTile).Concat(c.Project(MapResourceKind.PauseTile)).Select(r => new { r, i = c.TileInfo(r) })
                 .Where(x => (x.i.Error == null) && ((x.i.Width > 2048) || (x.i.Height > 2048)))
                 .Select(x => F("radar.tile-size", FindingLevel.Warning, x.r.Name + " is " + x.i.Width + "x" + x.i.Height + ": a 4096x4096 DXT1 tile was not taken by the game when streamed (the reason is not established - size, format or the way it was streamed)", x.r, true)));

            add("radar.tile-mips", FindingLevel.Warning, false, c =>
                c.Project(MapResourceKind.RadarTile).Concat(c.Project(MapResourceKind.PauseTile)).Select(r => new { r, i = c.TileInfo(r) })
                 .Where(x => (x.i.Error == null) && (x.i.Levels < Math.Max(1, Log2(Math.Max(x.i.Width, x.i.Height)) - 1)))
                 .Select(x => F("radar.tile-mips", FindingLevel.Warning, x.r.Name + " has " + x.i.Levels + " mip level(s); a chain down to 4x4 is expected (" + (Log2(Math.Max(x.i.Width, x.i.Height)) - 1) + ")", x.r)));

            add("pause.tile-format", FindingLevel.Info, false, c =>
                c.Project(MapResourceKind.PauseTile).Select(r => new { r, i = c.TileInfo(r) })
                 .Where(x => (x.i.Error == null) && !((x.i.Width == 1024) && (x.i.Height == 1024) && IsFormat(x.i.Format, "DXT5")))
                 .Select(x => F("pause.tile-format", FindingLevel.Info, x.r.Name + " is " + x.i.Width + "x" + x.i.Height + " " + Short(x.i.Format) + "; the game's pause map tiles are 1024x1024 DXT5", x.r)));

            add("vector.grid", FindingLevel.Warning, false, c =>
                c.Project(MapResourceKind.VectorTile).Where(r => (r.A > 7) || (r.B > 8))
                 .Select(r => F("vector.grid", FindingLevel.Warning, r.Name + " is outside the 8 x 9 grid of vector tiles (x 0-7, y 0-8)", r)));

            add("vector.shader", FindingLevel.Error, false, c =>
                c.Project(MapResourceKind.VectorTile).Select(r => new { r, i = c.VectorInfo(r) })
                 .Where(x => (x.i.Error == null) && x.i.Shaders.Any(s => s != "minimap"))
                 .Select(x => F("vector.shader", FindingLevel.Error, x.r.Name + " uses the shader " + string.Join(", ", x.i.Shaders.Where(s => s != "minimap").Distinct()) + "; the vector layer is drawn with 'minimap' only", x.r)));

            add("vector.colour", FindingLevel.Error, false, c =>
                c.Project(MapResourceKind.VectorTile).Select(r => new { r, i = c.VectorInfo(r) })
                 .Where(x => (x.i.Error == null) && !x.i.HasColour)
                 .Select(x => F("vector.colour", FindingLevel.Error, x.r.Name + " has no vertex colour: the vector layer takes its colours from the vertices", x.r)));

            add("vector.vertices", FindingLevel.Error, false, c =>
                c.Project(MapResourceKind.VectorTile).Select(r => new { r, i = c.VectorInfo(r) })
                 .Where(x => (x.i.Error == null) && (x.i.MaxVertices > 65535))
                 .Select(x => F("vector.vertices", FindingLevel.Error, x.r.Name + " has a piece of " + x.i.MaxVertices + " vertices; at most 65535 fit one geometry", x.r)));

            add("vector.empty-archive", FindingLevel.Info, false, c =>
                (c.Resources.ProjectVectorArchive && !c.Project(MapResourceKind.VectorTile).Any())
                    ? new[] { F("vector.empty-archive", FindingLevel.Info, "the project's minimap.rpf holds no vector tile: the radar has no vector layer at all (the game's one is replaced)") }
                    : new MapFinding[0]);

            add("ymt.unreadable", FindingLevel.Error, false, c =>
                !string.IsNullOrEmpty(c.TunablesError) ? new[] { F("ymt.unreadable", FindingLevel.Error, c.TunablesError) } : new MapFinding[0]);

            add("ymt.assumed-defaults", FindingLevel.Info, true, c =>
                (c.ProjectTunables && (c.Tunables.MissingFields != null) && (c.Tunables.MissingFields.Count > 0))
                    ? new[] { F("ymt.assumed-defaults", FindingLevel.Info, "the project's minimap.ymt lacks " + string.Join(", ", c.Tunables.MissingFields) + ": taken as 0 / false (the file replaces the game's one as a whole)", null, true) }
                    : new MapFinding[0]);

            add("ymt.grid-mismatch", FindingLevel.Warning, false, c =>
                c.Project(MapResourceKind.RadarTile).Concat(c.Project(MapResourceKind.PauseTile))
                 .Where(r => (r.A >= c.Tunables.BitmapTilesY) || (r.B >= c.Tunables.BitmapTilesX))
                 .Select(r => F("ymt.grid-mismatch", FindingLevel.Warning, r.Name + " is outside the grid of the ymt (" + c.Tunables.BitmapTilesX + " columns x " + c.Tunables.BitmapTilesY + " rows): the game won't ask for it", r)));

            add("ymt.no-bitmap-coverage", FindingLevel.Warning, true, c =>
                (!c.Tunables.AlwaysDrawBitmap && c.Resources.ProjectVectorArchive && !c.Project(MapResourceKind.VectorTile).Any() && c.Project(MapResourceKind.RadarTile).Any())
                    ? new[] { F("ymt.no-bitmap-coverage", FindingLevel.Warning, "bAlwaysDrawBitmap is false and the vector layer is empty: the radar may show only the grey background instead of the raster tiles", null, true) }
                    : new MapFinding[0]);

            add("zoom.unreadable", FindingLevel.Info, false, c =>
                !string.IsNullOrEmpty(c.ZoomError) ? new[] { F("zoom.unreadable", FindingLevel.Info, c.ZoomError) } : new MapFinding[0]);

            //interiors: the floor plan movie of every MLO of the project
            add("interior.missing-gfx", FindingLevel.Error, false, c =>
                c.Interiors.Where(i => i.Movie.Source == MapSource.Missing)
                 .Select(i => F("interior.missing-gfx", FindingLevel.Error, "the MLO " + i.Name + " has no " + i.Movie.Name + ": it has no floor plan on the pause map (add the folder or archive that holds it to the list: Add folder...)", i.Movie)));

            add("interior.unreadable", FindingLevel.Error, false, c =>
                OfMovies(c).Where(x => x.Info.Error != null).Select(x => F("interior.unreadable", FindingLevel.Error, x.Info.Error, x.I.Movie)));

            add("interior.label", FindingLevel.Error, false, c =>
                OfMovies(c).Where(x => (x.Info.Error == null) && !x.Info.Labels.Contains("INT" + x.I.Hash))
                 .Select(x => F("interior.label", FindingLevel.Error, x.I.Movie.Name + " has no frame labelled INT" + x.I.Hash + (x.Info.Labels.Count > 0 ? " (it has " + string.Join(", ", x.Info.Labels) + ")" : "") + ": the game looks the interior up by that label", x.I.Movie)));

            add("interior.clip", FindingLevel.Error, false, c =>
                OfMovies(c).Where(x => (x.Info.Error == null) && !x.Info.HasInteriorClip)
                 .Select(x => F("interior.clip", FindingLevel.Error, x.I.Movie.Name + " has no clip named 'interior' on its main timeline", x.I.Movie)));

            add("interior.floors", FindingLevel.Warning, false, c =>
                OfMovies(c).Where(x => x.Info.Error == null)
                 .SelectMany(x => x.I.Floors.Where(f => !x.Info.Levels.Contains(MapInteriors.LevelName(f)))
                     .Select(f => F("interior.floors", FindingLevel.Warning, "rooms of " + x.I.Name + " are on floor " + f + " but " + x.I.Movie.Name + " has no clip " + MapInteriors.LevelName(f), x.I.Movie))));

            add("interior.call", FindingLevel.Error, false, c =>
                OfMovies(c).Where(x => (x.Info.Error == null) && !x.Info.GameCalls.Any(g => g.StartsWith("INTERIOR_IS_LOADED(3,")))
                 .Select(x => F("interior.call", FindingLevel.Error, x.I.Movie.Name + " does not call INTERIOR_IS_LOADED(3, ...) when it loads: the game is not told the floor plan is ready", x.I.Movie)));

            add("interior.unsupported", FindingLevel.Info, false, c =>
                OfMovies(c).Where(x => x.Info.PlayerNotes.Count > 0)
                 .Select(x => F("interior.unsupported", FindingLevel.Info, "the emulator's player could not run part of " + x.I.Movie.Name + " (" + x.Info.PlayerNotes[0] + "): not necessarily a fault of the file", x.I.Movie)));

            add("interior.registration", FindingLevel.Warning, true, c =>
                c.Interiors.Where(i => i.Movie.Source == MapSource.Project && (MapInteriors.IsNamedInContentXml(i.Movie) == false))
                 .Select(i => F("interior.registration", FindingLevel.Warning, "the content.xml next to " + i.Movie.Name + " does not name it (or the archive holding it): the game may not load it", i.Movie, true)));

            Rules = rules;
        }

        private sealed class MovieOf { public MapInterior I; public MapInteriorInfo Info; }
        private static IEnumerable<MovieOf> OfMovies(MapCheckContext c)
        {
            return c.Interiors.Where(i => i.Movie.Source != MapSource.Missing).Select(i => new MovieOf { I = i, Info = c.InteriorInfo(i.Movie) }).ToList();
        }

        /// <summary>Runs every rule; a rule that throws becomes an error line of its own and the others carry on.</summary>
        public static List<MapFinding> Run(MapCheckContext ctx)
        {
            var res = new List<MapFinding>();
            foreach (var rule in Rules)
            {
                try { res.AddRange(rule.Run(ctx).ToList()); }
                catch (Exception ex) { res.Add(F("rule.crashed", FindingLevel.Error, "the check " + rule.Id + " failed: " + ex.Message)); }
            }
            return res;
        }

        private static IEnumerable<MapFinding> TileMissing(MapCheckContext c)
        {
            if (c.Area == null) yield break;
            var t = c.Tunables;
            if ((t.BitmapTileSizeX <= 0) || (t.BitmapTileSizeY <= 0)) yield break;
            var a = c.Area.Value;
            int c0 = (int)Math.Floor((a.Left - t.BitmapStartX) / t.BitmapTileSizeX), c1 = (int)Math.Floor((a.Right - t.BitmapStartX) / t.BitmapTileSizeX);
            int r0 = (int)Math.Floor((t.BitmapStartY - a.Bottom) / t.BitmapTileSizeY), r1 = (int)Math.Floor((t.BitmapStartY - a.Top) / t.BitmapTileSizeY);
            for (int r = Math.Max(0, r0); r <= Math.Min(t.BitmapTilesY - 1, r1); r++)
                for (int col = Math.Max(0, c0); col <= Math.Min(t.BitmapTilesX - 1, c1); col++)
                {
                    var tile = c.Resources.Resolve(MapResourceKind.RadarTile, r, col);
                    if (tile.Source == MapSource.Missing)
                        yield return F("radar.tile-missing", FindingLevel.Warning, "no raster tile minimap_" + r + "_" + col + ".ytd for the area of the project, neither in the project nor in the game", tile);
                }
        }

        private static IEnumerable<MapFinding> TileNames(MapCheckContext c)
        {
            foreach (var r in c.Project(MapResourceKind.RadarTile))
            {
                var i = c.TileInfo(r);
                if (i.Error != null) continue;
                var stem = System.IO.Path.GetFileNameWithoutExtension(r.Name);
                if (!string.Equals(i.TextureName, stem, StringComparison.OrdinalIgnoreCase))
                    yield return F("radar.tile-name", FindingLevel.Warning, r.Name + " holds a texture named " + i.TextureName + "; the texture is expected to be named like the file (" + stem + ")", r);
            }
            foreach (var r in c.Project(MapResourceKind.PauseTile))
            {
                var i = c.TileInfo(r);
                if (i.Error != null) continue;
                var stem = System.IO.Path.GetFileNameWithoutExtension(r.Name);
                var alt = "minimap_" + r.A + "_" + r.B; //Majestic names the texture of a pause tile without "sea"
                if (string.Equals(i.TextureName, stem, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(i.TextureName, alt, StringComparison.OrdinalIgnoreCase))
                    yield return F("radar.tile-name", FindingLevel.Info, r.Name + " holds a texture named " + i.TextureName + " (without 'sea'): that is how Majestic's pause tiles are named", r);
                else
                    yield return F("radar.tile-name", FindingLevel.Warning, r.Name + " holds a texture named " + i.TextureName + "; expected " + stem + " (or " + alt + ")", r);
            }
        }

        private static int Log2(int v) { int n = 0; while (v > 1) { v >>= 1; n++; } return n; }
        private static bool IsFormat(string f, string what) { return (f ?? "").IndexOf(what, StringComparison.OrdinalIgnoreCase) >= 0; }
        private static string Short(string f) { return (f ?? "").Replace("D3DFMT_", ""); }

        /// <summary>The world area covered by the ymaps (their streaming extents), null when there are none.</summary>
        public static RectangleF? AreaOf(IEnumerable<YmapFile> ymaps)
        {
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            bool any = false;
            foreach (var y in ymaps ?? new YmapFile[0])
            {
                if (y?.CMapData == null) continue;
                var mn = y.CMapData.streamingExtentsMin; var mx = y.CMapData.streamingExtentsMax;
                if ((mn.X > mx.X) || (mn.Y > mx.Y) || float.IsNaN(mn.X) || (Math.Abs(mn.X) > 1e6f)) continue;
                x0 = Math.Min(x0, mn.X); y0 = Math.Min(y0, mn.Y); x1 = Math.Max(x1, mx.X); y1 = Math.Max(y1, mx.Y);
                any = true;
            }
            return any ? new RectangleF(x0, y0, x1 - x0, y1 - y0) : (RectangleF?)null;
        }

        /// <summary>Reads the first texture of a raster tile. Never throws: a file that can't be read comes back with Error set.</summary>
        public static MapTileInfo ReadTileInfo(MapResource r)
        {
            var info = new MapTileInfo();
            string err;
            var ytd = MapFiles.Load<YtdFile>(r, out err);
            if (ytd == null) { info.Error = err; return info; }
            try
            {
                var tex = ytd.TextureDict?.Textures?.data_items?.FirstOrDefault();
                if (tex == null) { info.Error = r.Name + " holds no texture"; return info; }
                info.TextureName = tex.Name; info.Width = tex.Width; info.Height = tex.Height; info.Levels = tex.Levels; info.Format = tex.Format.ToString();
            }
            catch (Exception ex) { info.Error = r.Name + " cannot be read: " + ex.Message; }
            return info;
        }

        /// <summary>Reads what the vector checks need from a vector tile. Never throws.</summary>
        public static MapVectorInfo ReadVectorInfo(MapResource r)
        {
            var info = new MapVectorInfo();
            string err;
            var ydd = MapFiles.Load<YddFile>(r, out err);
            if (ydd == null) { info.Error = err; return info; }
            try
            {
                var shaders = new List<string>();
                bool colour = true; bool anyGeom = false; int maxv = 0;
                uint minimapHash = JenkHash.GenHash("minimap");
                foreach (var d in ydd.Drawables ?? new Drawable[0])
                    foreach (var m in d.AllModels ?? new DrawableModel[0])
                        foreach (var g in m.Geometries ?? new DrawableGeometry[0])
                        {
                            anyGeom = true;
                            var sh = g.Shader?.Name;
                            if (sh != null) shaders.Add(sh.Value.Hash == minimapHash ? "minimap" : sh.Value.ToString());
                            var vd = g.VertexData;
                            if ((vd == null) || (vd.Info == null) || (MapTiles.ColourComponent(vd.Info) < 0)) colour = false;
                            if (vd != null) maxv = Math.Max(maxv, (int)vd.VertexCount);
                        }
                info.Shaders = shaders;
                info.HasColour = anyGeom && colour;
                info.MaxVertices = maxv;
                if (!anyGeom) info.Error = r.Name + " holds no geometry";
            }
            catch (Exception ex) { info.Error = r.Name + " cannot be read: " + ex.Message; }
            return info;
        }
    }
}
