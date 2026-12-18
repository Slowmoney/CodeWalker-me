using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using CodeWalker.Minimap;

// "What is needed": each rule on a small made-up set, and the default readers on real files.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    const string Res = @"C:\Users\Yaroslav\Desktop\work\apps\modules\streams\map\stalker-new\stalker-minimap";

    static MapResource Item(MapResourceKind k, int a, int b, MapSource src = MapSource.Project)
    {
        var name = k == MapResourceKind.VectorTile ? "minimap_" + a + "_" + b + ".ydd" : k == MapResourceKind.PauseTile ? "minimap_sea_" + a + "_" + b + ".ytd" : "minimap_" + a + "_" + b + ".ytd";
        return new MapResource { Kind = k, Name = name, A = a, B = b, Source = src, Path = "x:\\" + name, Read = () => new byte[0] };
    }
    static MapTileInfo Tile(string tex, int w, int h, string fmt, int levels) { return new MapTileInfo { TextureName = tex, Width = w, Height = h, Format = fmt, Levels = levels }; }
    static MapCheckContext Ctx(IEnumerable<MapResource> items, bool vecArch = false, bool bmpArch = false, MinimapTunables t = null, Dictionary<string, MapTileInfo> tiles = null, Dictionary<string, MapVectorInfo> vecs = null)
    {
        return new MapCheckContext
        {
            Resources = MapResourceSet.FromItems(items, vecArch, bmpArch),
            Tunables = t ?? MinimapTunables.Vanilla,
            TileInfoProvider = r => (tiles != null) && tiles.ContainsKey(r.Name) ? tiles[r.Name] : Tile(System.IO.Path.GetFileNameWithoutExtension(r.Name), 512, 512, "D3DFMT_DXT1", 8),
            VectorInfoProvider = r => (vecs != null) && vecs.ContainsKey(r.Name) ? vecs[r.Name] : new MapVectorInfo { Shaders = new[] { "minimap" }, HasColour = true, MaxVertices = 1000 },
        };
    }
    static Dictionary<string, MapTileInfo> One(string file, MapTileInfo i) { return new Dictionary<string, MapTileInfo> { { file, i } }; }
    static List<MapFinding> Ids(MapCheckContext c, string id) { return MapChecks.Run(c).Where(f => f.Id == id).ToList(); }

    static int Main()
    {
        var ok = Ctx(new[] { Item(MapResourceKind.RadarTile, 2, 0), Item(MapResourceKind.VectorTile, 3, 5) });
        Check("a sane set has no errors", MapChecks.Run(ok).All(f => f.Level != FindingLevel.Error), string.Join(";", MapChecks.Run(ok).Select(f => f.Id)));

        var big = Ctx(new[] { Item(MapResourceKind.RadarTile, 2, 0) }, tiles: One("minimap_2_0.ytd", Tile("minimap_2_0", 4096, 4096, "D3DFMT_DXT1", 13)));
        var sz = Ids(big, "radar.tile-size");
        Check("radar.tile-size: a warning, marked as an assumption", (sz.Count == 1) && (sz[0].Level == FindingLevel.Warning) && sz[0].Assumption);
        Check("radar.tile-size: 2048 is fine", Ids(Ctx(new[] { Item(MapResourceKind.RadarTile, 2, 0) }, tiles: One("minimap_2_0.ytd", Tile("minimap_2_0", 2048, 2048, "D3DFMT_DXT5", 12))), "radar.tile-size").Count == 0);

        var nm = Ids(Ctx(new[] { Item(MapResourceKind.RadarTile, 2, 0) }, tiles: One("minimap_2_0.ytd", Tile("minimap_9_9", 512, 512, "D3DFMT_DXT1", 8))), "radar.tile-name");
        Check("radar.tile-name: texture named differently", nm.Count == 1);

        var mips = Ids(Ctx(new[] { Item(MapResourceKind.RadarTile, 2, 0) }, tiles: One("minimap_2_0.ytd", Tile("minimap_2_0", 2048, 2048, "D3DFMT_DXT5", 1))), "radar.tile-mips");
        Check("radar.tile-mips: one level is not a chain", mips.Count == 1 && mips[0].Level == FindingLevel.Warning);

        var fmt = Ids(Ctx(new[] { Item(MapResourceKind.RadarTile, 2, 0) }, tiles: One("minimap_2_0.ytd", Tile("minimap_2_0", 2048, 2048, "D3DFMT_DXT5", 12))), "radar.tile-format");
        Check("radar.tile-format: differs from the game's 512 DXT1 (info)", fmt.Count == 1 && fmt[0].Level == FindingLevel.Info);

        var pnm = Ids(Ctx(new[] { Item(MapResourceKind.PauseTile, 2, 0) }, tiles: One("minimap_sea_2_0.ytd", Tile("minimap_2_0", 1024, 1024, "D3DFMT_DXT5", 11))), "radar.tile-name");
        Check("radar.tile-name: a pause tile named minimap_2_0 (as Majestic does) is only info", pnm.Count == 1 && pnm[0].Level == FindingLevel.Info);
        Check("pause.tile-format: 1024 DXT5 is the game's", Ids(Ctx(new[] { Item(MapResourceKind.PauseTile, 2, 0) }, tiles: One("minimap_sea_2_0.ytd", Tile("minimap_sea_2_0", 1024, 1024, "D3DFMT_DXT5", 11))), "pause.tile-format").Count == 0);
        Check("pause.tile-format: 512 DXT1 is not", Ids(Ctx(new[] { Item(MapResourceKind.PauseTile, 2, 0) }, tiles: One("minimap_sea_2_0.ytd", Tile("minimap_sea_2_0", 512, 512, "D3DFMT_DXT1", 8))), "pause.tile-format").Count == 1);

        Check("vector.grid: x=9 is outside the 8 x 9 grid", Ids(Ctx(new[] { Item(MapResourceKind.VectorTile, 9, 0) }), "vector.grid").Count == 1);
        var badv = Ctx(new[] { Item(MapResourceKind.VectorTile, 3, 5) }, vecs: new Dictionary<string, MapVectorInfo> { { "minimap_3_5.ydd", new MapVectorInfo { Shaders = new[] { "default" }, HasColour = false, MaxVertices = 70000 } } });
        Check("vector.shader: not the minimap shader is an error", Ids(badv, "vector.shader").Count == 1 && Ids(badv, "vector.shader")[0].Level == FindingLevel.Error);
        Check("vector.colour: no vertex colour is an error", Ids(badv, "vector.colour").Count == 1);
        Check("vector.vertices: over 65535 is an error", Ids(badv, "vector.vertices").Count == 1);
        Check("vector.empty-archive: an archive without vector tiles", Ids(Ctx(new MapResource[0], vecArch: true), "vector.empty-archive").Count == 1);
        Check("vector.empty-archive: not when the archive has tiles", Ids(Ctx(new[] { Item(MapResourceKind.VectorTile, 3, 5) }, vecArch: true), "vector.empty-archive").Count == 0);

        var wide = Ctx(new[] { Item(MapResourceKind.RadarTile, 2, 5) });
        Check("ymt.grid-mismatch: column 5 with 2 tile columns", Ids(wide, "ymt.grid-mismatch").Count == 1);

        var cover = Ctx(new[] { Item(MapResourceKind.RadarTile, 2, 0) }, vecArch: true, t: MinimapTunables.Vanilla);
        var nc = Ids(cover, "ymt.no-bitmap-coverage");
        Check("ymt.no-bitmap-coverage: bitmap under an empty vector layer without always-draw (assumption)", nc.Count == 1 && nc[0].Assumption && nc[0].Level == FindingLevel.Warning);
        var always = new MinimapTunables { AlwaysDrawBitmap = true, BitmapTilesX = 2, BitmapTilesY = 3 };
        Check("ymt.no-bitmap-coverage: quiet when bAlwaysDrawBitmap", Ids(Ctx(new[] { Item(MapResourceKind.RadarTile, 2, 0) }, vecArch: true, t: always), "ymt.no-bitmap-coverage").Count == 0);

        var asm = Ctx(new MapResource[0], t: new MinimapTunables { MissingFields = new List<string> { "bAlwaysDrawBitmap" } });
        asm.ProjectTunables = true;
        var ad = Ids(asm, "ymt.assumed-defaults");
        Check("ymt.assumed-defaults: info, assumption", ad.Count == 1 && ad[0].Level == FindingLevel.Info && ad[0].Assumption);
        var bad = Ctx(new MapResource[0]); bad.TunablesError = "minimap.ymt is not a PSO file";
        Check("ymt.unreadable: error", Ids(bad, "ymt.unreadable").Count == 1 && Ids(bad, "ymt.unreadable")[0].Level == FindingLevel.Error);
        var zz = Ctx(new MapResource[0]); zz.ZoomError = "no zoom levels";
        Check("zoom.unreadable: info", Ids(zz, "zoom.unreadable").Count == 1 && Ids(zz, "zoom.unreadable")[0].Level == FindingLevel.Info);

        // the area of the project decides which raster tiles are needed
        var area = Ctx(new MapResource[0]); area.Area = new RectangleF(-1316, -1316, 600, 570);
        var miss = Ids(area, "radar.tile-missing");
        Check("radar.tile-missing: area in tile 2_0 with no tile anywhere", miss.Count == 1 && miss[0].Text.Contains("minimap_2_0"), string.Join("|", miss.Select(m => m.Text)));
        area.Resources = MapResourceSet.FromItems(new[] { Item(MapResourceKind.RadarTile, 2, 0) });
        Check("radar.tile-missing: quiet once the tile is there", Ids(area, "radar.tile-missing").Count == 0);

        // a rule that throws doesn't stop the others
        var tcrash = Ctx(new[] { Item(MapResourceKind.RadarTile, 2, 0), Item(MapResourceKind.VectorTile, 9, 0) });
        tcrash.TileInfoProvider = r => { throw new InvalidOperationException("boom"); };
        var crashed = MapChecks.Run(tcrash);
        Check("rule.crashed carries the error", crashed.Any(f => (f.Id == "rule.crashed") && (f.Level == FindingLevel.Error) && f.Text.Contains("boom")));
        Check("the other rules still ran", crashed.Any(f => f.Id == "vector.grid"));

        // the default reader on a real tile
        var real = new MapResource { Kind = MapResourceKind.RadarTile, Name = "minimap_2_0.ytd", A = 2, B = 0, Source = MapSource.Project, Path = Path.Combine(Res, "stream", "minimap_2_0.ytd") };
        real.Read = () => File.ReadAllBytes(real.Path);
        var info = MapChecks.ReadTileInfo(real);
        Check("default reader: the real tile", (info.Error == null) && (info.Width >= 512) && (info.Levels >= 1) && (info.TextureName == "minimap_2_0"), info.Error + " " + info.Width + "x" + info.Height + " " + info.Format + " L" + info.Levels + " " + info.TextureName);
        var junk = MapChecks.ReadTileInfo(new MapResource { Kind = MapResourceKind.RadarTile, Name = "j.ytd", Source = MapSource.Project, Read = () => new byte[100] });
        Check("default reader: junk gives an error, not an exception", !string.IsNullOrEmpty(junk.Error));
        return fails == 0 ? 0 : 1;
    }
}
