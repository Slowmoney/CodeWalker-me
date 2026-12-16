using CodeWalker.Properties;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker
{
    //The two switches of the GTA map in Options > General. Nothing here loads or draws anything: a switch only sets a flag and wakes the
    //data loop, which (in BuildVisibleYmaps) either keeps the map around the camera loaded or lets go of it, and either hands it to the
    //renderer or doesn't. The UI never waits for the result.
    //  Load GTA map    off: the map ymaps are no longer requested, the ones in memory are released (the models of the project are not touched)
    //  Render GTA map  off: the map is still kept loaded around the camera, but not drawn, so turning it back on shows it at once
    public partial class WorldForm
    {
        private CheckBox loadGtaCheck;
        private CheckBox renderGtaCheck;
        private ToolStripButton loadGtaButton;
        private ToolStripButton renderGtaButton;

        //copies of the switches for the data loop, which must not touch controls
        private volatile bool loadGta = true;
        private volatile bool renderGta = true;
        public bool LoadGtaMap { get { return loadGta; } }
        /// <summary>The GTA map is drawn: it has to be loaded and not switched off for drawing</summary>
        public bool RenderGtaMap { get { return loadGta && renderGta; } }

        private void InitGtaMapOptions()
        {
            var page = OptionsGeneralTabPage;
            const int shift = 66;
            foreach (Control c in page.Controls) c.Top += shift; //the page was full: the new switches go on top, the rest moves down
            page.AutoScroll = true;

            var head = new Label { Text = "GTA map", Left = 10, Top = 6, AutoSize = true, Font = new Font(page.Font, FontStyle.Bold) };
            loadGtaCheck = new CheckBox { Text = "Load GTA map", Left = 10, Top = 26, Width = 180, Height = 18, AutoSize = false, Checked = true };
            renderGtaCheck = new CheckBox { Text = "Render GTA map", Left = 10, Top = 46, Width = 180, Height = 18, AutoSize = false, Checked = true };
            page.Controls.Add(head);
            page.Controls.Add(loadGtaCheck);
            page.Controls.Add(renderGtaCheck);

            //the same two switches on the toolbar: a button and its check box in Options always show the same state
            loadGtaButton = new ToolStripButton("Load GTA") { CheckOnClick = true, Checked = true, DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = "Load the GTA map around the camera (off: it is released from memory)" };
            renderGtaButton = new ToolStripButton("Render GTA") { CheckOnClick = true, Checked = true, DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = "Draw the GTA map (off: it stays loaded but is not drawn)" };
            Toolbar.Items.Add(new ToolStripSeparator());
            Toolbar.Items.Add(loadGtaButton);
            Toolbar.Items.Add(renderGtaButton);
            Toolbar.SizeChanged += (s, e) => ToolbarPanel.Width = Toolbar.Right + 3; //the panel was made for the original buttons
            ToolbarPanel.Width = Toolbar.Right + 3;

            loadGtaCheck.CheckedChanged += (s, e) =>
            {
                loadGta = loadGtaCheck.Checked;
                renderGtaCheck.Enabled = loadGtaCheck.Checked; //what isn't loaded can't be drawn
                renderGtaButton.Enabled = loadGtaCheck.Checked;
                loadGtaButton.Checked = loadGtaCheck.Checked;
                if (!loadGtaCheck.Checked) gameFileCache?.ReleaseGameYmaps(); //let go of the map that is in memory
                InvalidateScene();
            };
            renderGtaCheck.CheckedChanged += (s, e) =>
            {
                renderGta = renderGtaCheck.Checked;
                renderGtaButton.Checked = renderGtaCheck.Checked;
                InvalidateScene();
            };
            loadGtaButton.CheckedChanged += (s, e) => loadGtaCheck.Checked = loadGtaButton.Checked;
            renderGtaButton.CheckedChanged += (s, e) => renderGtaCheck.Checked = renderGtaButton.Checked;
        }

        private void LoadGtaMapSettings(Settings s)
        {
            renderGtaCheck.Checked = s.RenderGtaMap;
            loadGtaCheck.Checked = s.LoadGtaMap;
        }

        private void SaveGtaMapSettings(Settings s)
        {
            s.LoadGtaMap = loadGtaCheck.Checked;
            s.RenderGtaMap = renderGtaCheck.Checked;
        }
    }
}
