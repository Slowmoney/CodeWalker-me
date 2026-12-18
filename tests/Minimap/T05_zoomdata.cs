using System;
using System.IO;
using System.Linq;
using CodeWalker.Minimap;

// mapZoomData.meta (plain XML: sMapZoomData / zoomLevels / Item) -> the zoom steps of the pause map.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static MapResource R(byte[] data) { return new MapResource { Kind = MapResourceKind.ZoomData, Name = "mapzoomdata.meta", Source = MapSource.Project, Read = () => data }; }
    const string Majestic = @"D:\Games\MAJESTIC_GTA\cache\d24efb094b1358c6_result\mj_add_map\stream\common\data\ui\mapZoomData.meta";

    static int Main()
    {
        string err;
        Check("fixture exists", File.Exists(Majestic));
        var z = MapZoomData.Load(R(File.ReadAllBytes(Majestic)), out err);
        Check("majestic file reads", z != null, err);
        if (z != null)
        {
            Check("nine levels", z.Zooms.Count == 9, "count " + z.Zooms.Count);
            Check("the pause map zooms (levels 0-4)", z.PauseZooms.SequenceEqual(new[] { 3.53f, 3.53f, 6.5f, 24f, 82f }), string.Join(",", z.PauseZooms));
            Check("tiles of the first level", (z.TilesX == 44) && (z.TilesY == 44));
        }
        var junk = MapZoomData.Load(R(new byte[] { 1, 2, 3 }), out err);
        Check("junk: null and an error", (junk == null) && !string.IsNullOrEmpty(err), err);
        var empty = MapZoomData.Load(R(System.Text.Encoding.UTF8.GetBytes("<sMapZoomData><zoomLevels /></sMapZoomData>")), out err);
        Check("no levels: null and an error", (empty == null) && !string.IsNullOrEmpty(err), err);
        Check("missing resource: null", MapZoomData.Load(new MapResource { Kind = MapResourceKind.ZoomData, Name = "x", Source = MapSource.Missing }, out err) == null);
        return fails == 0 ? 0 : 1;
    }
}
