using System;
using System.Threading;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterDocking()
        {
            Register("DockPanelOnNet8", T_DockPanelOnNet8);
        }

        /// <summary>A docked panel in the VS2015 theme draws its caption buttons (DockPane.TabPageContextMenu):
        /// DockPanelSuite 3.0.6 (net40) used System.Windows.Forms.ContextMenu, which .NET 8 no longer has.</summary>
        static void T_DockPanelOnNet8()
        {
            Exception err = null;
            var t = new Thread(() =>
            {
                try
                {
                    using var form = new Form { Width = 640, Height = 480, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Left = -2000 };
                    var panel = new DockPanel { Dock = DockStyle.Fill, Theme = new VS2015BlueTheme(), DocumentStyle = DocumentStyle.DockingWindow };
                    form.Controls.Add(panel);
                    form.Show();
                    var content = new DockContent { Text = "Explorer" };
                    content.Show(panel, DockState.DockLeft);
                    Application.DoEvents();
                    content.Close();
                    form.Close();
                }
                catch (Exception ex) { err = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            Check("dock-panel-net8", err == null, err == null ? "" : err.GetType().Name + ": " + err.Message);
        }
    }
}
