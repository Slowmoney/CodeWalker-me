using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using CodeWalker.GameFiles;
using CodeWalker.Minimap;
using CodeWalker.Project;
static class P
{
    [STAThread]
    static int Main()
    {
        GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);
        var pf = new ProjectFile { Name = "t", Filepath = @"C:\Temp\claude\minimap-out\t.cwproj" };
        pf.AddMapResource(@"C:\Users\Yaroslav\Desktop\work\apps\modules\streams\map\stalker-new\stalker-world\stk-mm");
        Console.WriteLine("paths: " + string.Join(" | ", pf.GetMapResourcePaths()));
        var model = new MapEmuModel(() => pf, null);
        model.Rebuild();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 60000) { Application.DoEvents(); Thread.Sleep(30); if ((model.Resources != null) && !model.Busy) break; }
        Console.WriteLine("resources " + model.Resources.All.Count + " ignored " + model.Resources.Ignored.Count);
        foreach (var g in model.Resources.All.GroupBy(r => r.Kind)) Console.WriteLine("  " + g.Key + " x" + g.Count());
        Console.WriteLine("tunables: " + (model.Tunables == null ? "null" : model.Tunables.TilesX + "x" + model.Tunables.TilesY + " size " + model.Tunables.TileSize + " start " + model.Tunables.StartX + "," + model.Tunables.StartY + " alwaysDraw " + model.Tunables.AlwaysDrawBitmap)); 
        foreach (var f in model.Findings) Console.WriteLine(f.Level + " " + f.Id + ": " + f.Text);
        return 0;
    }
}
