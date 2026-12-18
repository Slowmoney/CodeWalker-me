using System;
using System.Linq;
using System.Windows.Forms;
using CodeWalker.Minimap;
using CodeWalker.Project;

// The map emulator is reachable from the project window: View > Map emulator opens it, a second click brings the same window back.
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }

    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        // the project window reads the game folder from the settings when it is built: point it at a real install
        CodeWalker.Properties.Settings.Default.GTAFolder = "D:\\Games\\GTAV";
        CodeWalker.Properties.Settings.Default.GTAGen9 = false;
        var pform = new ProjectForm();
        pform.Show();
        Application.DoEvents();

        var menu = pform.MainMenuStrip.Items.Cast<ToolStripItem>().OfType<ToolStripMenuItem>().FirstOrDefault(m => m.Name == "ViewMenu");
        var item = (menu == null) ? null : menu.DropDownItems.Cast<ToolStripItem>().OfType<ToolStripMenuItem>().FirstOrDefault(m => m.Name == "ViewMapEmulatorMenu");
        Check("View > Map emulator exists", item != null);
        if (item != null)
        {
            item.PerformClick();
            Application.DoEvents();
            var wins = Application.OpenForms.Cast<Form>().OfType<MapEmuForm>().ToList();
            Check("the click opens the window", wins.Count == 1);
            Check("it belongs to the project window", (wins.Count == 1) && (wins[0].Owner == pform));
            item.PerformClick();
            Application.DoEvents();
            Check("a second click doesn't open another", Application.OpenForms.Cast<Form>().OfType<MapEmuForm>().Count() == 1);
            foreach (var w in wins) w.Close();
        }
        pform.Close();
        Environment.Exit(fails == 0 ? 0 : 1);
        return 0;
    }
}
