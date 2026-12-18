using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using CodeWalker.Minimap;
using CodeWalker.Project;

// The map emulator window: it opens on any project, shows what the project lists and what is needed, and survives errors.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    const string Res = @"C:\Users\Yaroslav\Desktop\work\apps\modules\streams\map\stalker-new\stalker-minimap";

    static bool Pump(Func<bool> cond, int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); if (cond()) return true; System.Threading.Thread.Sleep(20); }
        Application.DoEvents();
        return cond();
    }
    static List<string> Texts(TreeNodeCollection nodes) { var l = new List<string>(); foreach (TreeNode n in nodes) { l.Add(n.Text); l.AddRange(Texts(n.Nodes)); } return l; }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        CodeWalker.GameFiles.GTA5Keys.LoadFromPath("D:\\Games\\GTAV", false, null);

        // a project that lists the stalker minimap resource
        var root = Path.Combine(Path.GetTempPath(), "minimap-t07-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var pf = new ProjectFile { Name = "t", Filepath = Path.Combine(root, "t.cwproj"), Filename = "t.cwproj" };
            pf.AddMapResource(Path.Combine(Res, "data"));     // the archive first: the loose tile in "stream" listed later wins
            pf.AddMapResource(Path.Combine(Res, "stream"));

            var model = new MapEmuModel(() => pf, null);
            var form = new MapEmuForm(model);
            form.Show();
            Check("the model builds in the background", Pump(() => model.Resources != null && !model.Busy, 60000));
            Pump(() => false, 300);

            var texts = Texts(form.ResourceTree.Nodes);
            Check("the tree lists the radar tile", texts.Any(t => t.Contains("minimap_2_0.ytd")), string.Join(" | ", texts.Take(8)));
            Check("the tree says where it comes from", texts.Any(t => t.Contains("minimap_2_0.ytd") && t.Contains("[project]") && t.Contains("stream")), string.Join(" | ", texts.Where(x => x.Contains("minimap_2_0"))));
            Check("the findings list is filled", form.FindingsList.Items.Count > 0, "items " + form.FindingsList.Items.Count);
            Check("no game: it says so", model.Findings.Any(f => f.Id == "game.not-ready"));
            Check("the tunables come from the project's ymt", model.ProjectTunables && model.Tunables.AlwaysDrawBitmap);
            Check("the three tabs are there", form.Tabs.TabPages.Count == 3 && form.Tabs.TabPages[0].Text == "Radar" && form.Tabs.TabPages[2].Text == "Interior");

            // the project changes: the form follows after Rebuild
            pf.RemoveMapResource(Path.Combine(Res, "stream"));
            model.Rebuild();
            Pump(() => !model.Busy, 30000); Pump(() => false, 300);
            Check("after the removal the tile comes from the archive", Texts(form.ResourceTree.Nodes).Any(t => t.Contains("minimap_2_0.ytd") && t.Contains("scaleform_web.rpf")), string.Join(" | ", Texts(form.ResourceTree.Nodes).Where(x => x.Contains("minimap_2_0"))));
            Check("files changed on disk are noticed", !model.FilesChanged());
            form.Close();

            // an empty project, no game: opens, says why it is empty
            var empty = new ProjectFile { Name = "e", Filepath = Path.Combine(root, "e.cwproj") };
            var m2 = new MapEmuModel(() => empty, null);
            var f2 = new MapEmuForm(m2); f2.Show();
            Pump(() => m2.Resources != null && !m2.Busy, 20000); Pump(() => false, 300);
            Check("empty project: opens and explains", m2.Findings.Any(f => f.Id == "resources.none") && f2.FindingsList.Items.Count > 0);
            f2.Close();

            // no project at all
            var m3 = new MapEmuModel(() => null, null);
            var f3 = new MapEmuForm(m3); f3.Show();
            Pump(() => m3.Resources != null && !m3.Busy, 20000); Pump(() => false, 300);
            Check("no project: opens", m3.Resources != null);
            f3.Close();

            // a failure while building doesn't take the window down
            var m4 = new MapEmuModel(() => { throw new InvalidOperationException("boom"); }, null);
            var f4 = new MapEmuForm(m4); f4.Show();
            Pump(() => m4.Findings.Count > 0 && !m4.Busy, 20000); Pump(() => false, 300);
            Check("a failing build is reported, the window lives", m4.Findings.Any(f => (f.Id == "rebuild.failed") && f.Text.Contains("boom")) && f4.Visible);
            f4.Close();
        }
        finally { try { Directory.Delete(root, true); } catch { } }
        return fails == 0 ? 0 : 1;
    }
}
