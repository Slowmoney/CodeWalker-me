using System;
using CodeWalker.Minimap;

// Resource names -> what role the file plays for the map (and the numbers in its name).
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static void Is(string file, MapResourceKind kind, int a = 0, int b = 0, uint hash = 0)
    {
        var r = MapResourceClassifier.Classify(file);
        Check("classify " + file, (r.Kind == kind) && (r.A == a) && (r.B == b) && (r.Hash == hash), "got " + r.Kind + " " + r.A + " " + r.B + " " + r.Hash);
    }
    static int Main()
    {
        Is("minimap_2_0.ytd", MapResourceKind.RadarTile, 2, 0);
        Is("MINIMAP_SEA_1_1.YTD", MapResourceKind.PauseTile, 1, 1);
        Is("minimap_lod_128.ytd", MapResourceKind.LodTile);
        Is("minimap_3_5.ydd", MapResourceKind.VectorTile, 3, 5);
        Is("minimap.rpf", MapResourceKind.Archive);
        Is("scaleform_web.rpf", MapResourceKind.Archive);
        Is("minimap.ymt", MapResourceKind.Tunables);
        Is("mapZoomData.meta", MapResourceKind.ZoomData);
        Is("int3225121564.gfx", MapResourceKind.InteriorMovie, 0, 0, 3225121564u);
        Is("minimap_main_map.gfx", MapResourceKind.FrameMovie);
        Is("pause_menu_pages_map.gfx", MapResourceKind.FrameMovie);
        Is("readme.txt", MapResourceKind.Unknown);
        Is("minimap_x_y.ytd", MapResourceKind.Unknown);
        Is("int.gfx", MapResourceKind.Unknown);
        Is("C:\\a\\b\\minimap_4_4.ytd", MapResourceKind.RadarTile, 4, 4);   // a path works as well as a bare name
        return fails == 0 ? 0 : 1;
    }
}
