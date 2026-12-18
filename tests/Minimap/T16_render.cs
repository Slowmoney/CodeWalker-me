using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using CodeWalker.Gfx;
using CodeWalker.Minimap;

// The Interior tab must actually draw the floor plan: the game switches a floor on by setting _alpha of its level_N clip, the movie itself places them all at alpha 0.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    const string Dir = @"H:\modding\CodeWalker-me\tests\Minimap\fixtures\";
    static readonly Color Bg = Color.FromArgb(40, 40, 40);

    // pixels that differ from the background: count and bounding box
    static int Ink(Bitmap b, out Rectangle box)
    {
        int n = 0, x0 = b.Width, y0 = b.Height, x1 = -1, y1 = -1;
        for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++)
            {
                var c = b.GetPixel(x, y);
                if (Math.Abs(c.R - Bg.R) + Math.Abs(c.G - Bg.G) + Math.Abs(c.B - Bg.B) > 12) { n++; x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y); }
            }
        box = (n == 0) ? Rectangle.Empty : new Rectangle(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
        return n;
    }
    static Bitmap Shot(Control c) { var b = new Bitmap(c.Width, c.Height); c.DrawToBitmap(b, new Rectangle(0, 0, c.Width, c.Height)); return b; }

    [STAThread]
    static int Main()
    {
        Rectangle box;
        var empty = new MapInteriorView { Width = 700, Height = 600 };
        using (var b = Shot(empty)) Check("sanity: the empty view draws its hint text", Ink(b, out box) > 50);

        var path = Dir + "int1428674261.gfx";
        var gfx = GfxFile.Load(File.ReadAllBytes(path), path);
        var v = new MapInteriorView { Width = 700, Height = 600 };
        v.Play(gfx, "INT1428674261");
        using (var b = Shot(v)) Check("before a floor is switched on, nothing is drawn (the movie places the levels at alpha 0)", Ink(b, out box) == 0);

        Check("ShowFloor(level_0) finds the clip", v.ShowFloor("level_0"));
        int n0, n1; Rectangle b0, b1;
        using (var b = Shot(v)) { n0 = Ink(b, out b0); b.Save(@"C:\Temp\claude\minimap-out\int_vanilla_level0.png"); }
        Check("level_0 draws the plan", n0 > 5000, "ink " + n0);
        Check("it is fitted: the plan fills most of the window and stays inside", (b0.Width >= 400 || b0.Height >= 400) && b0.Left >= 0 && b0.Top >= 0 && b0.Right <= 700 && b0.Bottom <= 600, b0.ToString());

        Check("ShowFloor(level_1) finds the clip", v.ShowFloor("level_1"));
        using (var b = Shot(v)) { n1 = Ink(b, out b1); b.Save(@"C:\Temp\claude\minimap-out\int_vanilla_level1.png"); }
        Check("level_1 is a different plan", n1 > 3000 && (n1 != n0), "ink " + n1 + " vs " + n0);
        Check("the other floors are off while one is on (both would be more ink than either)", n1 < n0 * 3 && n0 < n1 * 3);
        Check("both floors are fitted the same way (the picture doesn't jump)", Math.Abs(b0.Left - b1.Left) < 120 && Math.Abs(b0.Top - b1.Top) < 120, b0 + " " + b1);

        Check("a floor the movie doesn't have: false, and nothing is drawn", !v.ShowFloor("level_9"));
        using (var b = Shot(v)) Check("  ...nothing drawn", Ink(b, out box) == 0);
        Check("ShowFloor(null) switches every floor on", v.ShowFloor(null));
        int nAll; using (var b = Shot(v)) nAll = Ink(b, out box);
        Check("  ...more ink than one floor", nAll > n0, "ink " + nAll);

        // the movie keeps running: a step must not switch the floor off again
        v.ShowFloor("level_0"); v.Movie.Step(); v.Movie.Step();
        using (var b = Shot(v)) Check("the floor stays on after the movie steps", Ink(b, out box) > 5000);

        // the second movie (underground level_u1 and others)
        path = Dir + "int3225121564.gfx";
        var gfx2 = GfxFile.Load(File.ReadAllBytes(path), path);
        var v2 = new MapInteriorView { Width = 700, Height = 600 };
        v2.Play(gfx2, "INT3225121564");
        var names = gfx2.Characters.Values.OfType<GfxSprite>().SelectMany(s => s.Timeline.GetDisplayList(0)).Where(i => !string.IsNullOrEmpty(i.Name) && i.Name.StartsWith("level_")).Select(i => i.Name).Distinct().ToList();
        Console.WriteLine("  levels of movie 2: " + string.Join(",", names));
        Check("movie 2: its first level draws", names.Count > 0 && v2.ShowFloor(names[0]));
        using (var b = Shot(v2)) { Check("  ...ink", Ink(b, out box) > 2000); b.Save(@"C:\Temp\claude\minimap-out\int_majestic.png"); }
        return fails == 0 ? 0 : 1;
    }
}
