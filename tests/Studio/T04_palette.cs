using System;
using System.Drawing;
using System.Linq;
using CodeWalker;
using CodeWalker.GameFiles;
using CodeWalker.Studio;

static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static int Main()
    {
        // pure rules first
        var red = Color.FromArgb(200, 30, 30);
        Check("classic-identity", PaintPalette.Apply(PaintFinish.Classic, red) == red);
        Check("matte-less-saturated", PaintPalette.Apply(PaintFinish.Matte, red).GetSaturation() < red.GetSaturation());
        var chrome = PaintPalette.Apply(PaintFinish.Chrome, red);
        Check("chrome-grey", chrome.R == chrome.G && chrome.G == chrome.B);
        Check("worn-differs", PaintPalette.Apply(PaintFinish.Worn, red) != red);
        Check("metal-differs", PaintPalette.Apply(PaintFinish.Metal, red) != red);
        Check("empty-palette-safe", PaintPalette.FromCache(null).Colors.Count == 0);

        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var c = GameFileCacheFactory.Create();
        c.SetGTAFolder("D:\\Games\\GTAV", false);
        c.Init(s => { }, s => { });
        var pal = PaintPalette.FromCache(c);
        Check("count", pal.Colors.Count > 100, pal.Colors.Count.ToString());
        var c0 = pal.ById(0);
        Check("id0-blackish", c0 != null && c0.Rgb.R < 40 && c0.Rgb.G < 40 && c0.Rgb.B < 40, c0 == null ? "missing" : c0.Name + " " + c0.Rgb);
        Check("ids-unique", pal.Colors.Select(x => x.Id).Distinct().Count() == pal.Colors.Count);
        Check("unknown-null", pal.ById(9999) == null);
        Check("names", pal.Colors.All(x => !string.IsNullOrEmpty(x.Name)));
        c.Clear();
        return fails;
    }
}
