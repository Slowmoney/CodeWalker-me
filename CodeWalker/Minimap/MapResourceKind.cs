using System;
using System.IO;
using System.Text.RegularExpressions;

namespace CodeWalker.Minimap
{
    /// <summary>What a file in the project's "map resources" list is for.</summary>
    public enum MapResourceKind
    {
        Unknown,
        RadarTile,     //minimap_<row>_<col>.ytd - raster tile of the radar
        PauseTile,     //minimap_sea_<row>_<col>.ytd - raster tile of the pause map
        LodTile,       //minimap_lod_128.ytd - the farthest zoom
        VectorTile,    //minimap_<x>_<y>.ydd - vector layer of the radar
        Archive,       //*.rpf with any of the above inside (minimap.rpf, scaleform_web.rpf)
        Tunables,      //minimap.ymt
        ZoomData,      //mapZoomData.meta
        InteriorMovie, //int<hash>.gfx - floor plan of an interior
        FrameMovie,    //minimap_main_map.gfx, pause_menu_pages_map.gfx
    }

    /// <summary>The role of a file and the numbers its name carries: A, B = row, column (tiles) or x, y (vector tiles); Hash = the number of an int&lt;hash&gt;.gfx.</summary>
    public struct MapResourceName
    {
        public MapResourceKind Kind;
        public int A;
        public int B;
        public uint Hash;
    }

    public static class MapResourceClassifier
    {
        private static readonly Regex RadarRx = new Regex(@"^minimap_([0-9]{1,6})_([0-9]{1,6})\.ytd$", RegexOptions.Compiled);
        private static readonly Regex PauseRx = new Regex(@"^minimap_sea_([0-9]{1,6})_([0-9]{1,6})\.ytd$", RegexOptions.Compiled);
        private static readonly Regex VectorRx = new Regex(@"^minimap_([0-9]{1,6})_([0-9]{1,6})\.ydd$", RegexOptions.Compiled);
        private static readonly Regex InteriorRx = new Regex(@"^int([0-9]{1,10})\.gfx$", RegexOptions.Compiled);

        /// <summary>Takes a bare file name or a path; the case doesn't matter.</summary>
        public static MapResourceName Classify(string fileName)
        {
            var res = new MapResourceName();
            if (string.IsNullOrEmpty(fileName)) return res;
            var n = Path.GetFileName(fileName).ToLowerInvariant();

            Match m;
            if ((m = RadarRx.Match(n)).Success) { res.Kind = MapResourceKind.RadarTile; res.A = int.Parse(m.Groups[1].Value); res.B = int.Parse(m.Groups[2].Value); return res; }
            if ((m = PauseRx.Match(n)).Success) { res.Kind = MapResourceKind.PauseTile; res.A = int.Parse(m.Groups[1].Value); res.B = int.Parse(m.Groups[2].Value); return res; }
            if ((m = VectorRx.Match(n)).Success) { res.Kind = MapResourceKind.VectorTile; res.A = int.Parse(m.Groups[1].Value); res.B = int.Parse(m.Groups[2].Value); return res; }
            if ((m = InteriorRx.Match(n)).Success)
            {
                uint h;
                if (uint.TryParse(m.Groups[1].Value, out h)) { res.Kind = MapResourceKind.InteriorMovie; res.Hash = h; }
                return res;
            }
            switch (n)
            {
                case "minimap_lod_128.ytd": res.Kind = MapResourceKind.LodTile; break;
                case "minimap.ymt": res.Kind = MapResourceKind.Tunables; break;
                case "mapzoomdata.meta": res.Kind = MapResourceKind.ZoomData; break;
                case "minimap_main_map.gfx":
                case "pause_menu_pages_map.gfx": res.Kind = MapResourceKind.FrameMovie; break;
                default:
                    if (n.EndsWith(".rpf")) res.Kind = MapResourceKind.Archive;
                    break;
            }
            return res;
        }
    }
}
