using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeWalker.Minimap;

// minimap.ymt -> the numbers the emulator needs.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    const string Res = @"C:\Users\Yaroslav\Desktop\work\apps\modules\streams\map\stalker-new\stalker-minimap";
    const string Xml = @"H:\modding\stalker-viewer\tools\minimapbuild\minimap.ymt.xml";

    static MapResource Res_(byte[] data) { return new MapResource { Kind = MapResourceKind.Tunables, Name = "minimap.ymt", Source = MapSource.Project, Read = () => data }; }

    static int Main()
    {
        CodeWalker.GameFiles.GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);

        var v = MinimapTunables.Vanilla;
        Check("vanilla grid", (v.BitmapTilesX == 2) && (v.BitmapTilesY == 3) && (v.BitmapTileSizeX == 4500) && (v.BitmapStartX == -4140) && (v.BitmapStartY == 8400));
        Check("vanilla draws vector over bitmap", !v.AlwaysDrawBitmap && (v.BitmapRequiredZoom == 80));
        Check("vanilla world", (v.WorldSizeX == 9400) && (v.WorldSizeY == 12492) && (v.WorldStartX == -4500) && (v.WorldStartY == 8000));

        List<string> missing;
        var t = MinimapTunables.FromXml(File.ReadAllText(Xml), out missing);
        Check("xml: always draw bitmap", t.AlwaysDrawBitmap);
        Check("xml: start", (t.BitmapStartX == -4140) && (t.BitmapStartY == 8400));
        Check("xml: world size", (t.WorldSizeX == 9400) && (t.WorldSizeY == 12492));
        Check("xml: vector sea off", !t.DrawVectorSeaMinimap && !t.DrawVectorSeaPaused);
        Check("xml: nothing missing", missing.Count == 0, string.Join(",", missing));

        var bare = MinimapTunables.FromXml("<CTuningFile><Tunables><Item type=\"CMiniMap__Tunables\"><Tiles><vMiniMapWorldSize x=\"100\" y=\"200\" /></Tiles></Item></Tunables></CTuningFile>", out missing);
        Check("partial xml: the field that is there", (bare.WorldSizeX == 100) && (bare.WorldSizeY == 200));
        Check("partial xml: missing fields default to zero", (bare.BitmapTilesX == 0) && !bare.AlwaysDrawBitmap);
        Check("partial xml: missing fields are named", missing.Contains("iBitmapTilesX") && missing.Contains("bAlwaysDrawBitmap"), string.Join(",", missing));

        string err;
        var real = MinimapTunables.Load(Res_(File.ReadAllBytes(Path.Combine(Res, "data", "minimap.ymt"))), out err);
        Check("binary ymt reads", real != null, err);
        if (real != null)
        {
            Check("binary: always draw bitmap", real.AlwaysDrawBitmap);
            Check("binary: start and size", (real.BitmapStartY == 8400) && (real.WorldSizeX == 9400) && (real.BitmapTilesY == 3), real.BitmapStartY + " " + real.WorldSizeX + " " + real.BitmapTilesY);
        }

        var junk = MinimapTunables.Load(Res_(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }), out err);
        Check("junk: null and an error", (junk == null) && !string.IsNullOrEmpty(err), err);
        var none = MinimapTunables.Load(new MapResource { Kind = MapResourceKind.Tunables, Name = "minimap.ymt", Source = MapSource.Missing }, out err);
        Check("missing resource: null and an error", (none == null) && !string.IsNullOrEmpty(err), err);
        return fails == 0 ? 0 : 1;
    }
}
