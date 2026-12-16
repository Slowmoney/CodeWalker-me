using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using CodeWalker.Studio;

namespace CodeWalker
{
    //Tools > Studio...: opens the vehicle Studio. It shares this window's game cache and data loop, so there is no second cache; if the
    //window is already open it is brought to the front instead of opening another.
    public partial class WorldForm
    {
        private StudioForm studioForm;

        private void InitStudioMenu()
        {
            var item = new ToolStripMenuItem("Studio...");
            item.Click += (s, e) => ShowStudio();
            ToolsMenu.Items.Insert(ToolsMenu.Items.IndexOf(ToolsMenuRPFExplorer) + 1, item);
        }

        /// <summary>The open Studio window, or null.</summary>
        public StudioForm StudioWindow { get { var f = studioForm; return (f != null && !f.IsDisposed) ? f : null; } }

        public void ShowStudio()
        {
            if ((studioForm != null) && !studioForm.IsDisposed)
            {
                if (studioForm.WindowState == FormWindowState.Minimized) studioForm.WindowState = FormWindowState.Normal;
                studioForm.Activate();
                return;
            }
            studioForm = new StudioForm(gameFileCache, Data);
            studioForm.ProjectVehicleSource = ProjectVehicleNames;
            studioForm.Show(this);
        }

        /// <summary>The vehicles of the open project (a pack opened in Project form), for the Studio list.</summary>
        private IEnumerable<string> ProjectVehicleNames()
        {
            var pf = ProjectForm?.CurrentProjectFile;
            if (pf == null) return new string[0];
            return ProjectVehicles.Names(pf.YftFiles.ToList()).ToList();
        }
    }
}
