using CodeWalker.Rendering;
using CodeWalker.Studio;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace CodeWalker
{
    //The toolbar sits on top of the window all the time (it used to float over the 3D view and could be hidden), and the 3D view is
    //drawn in its own panel below it. The panels that float over the view (tools, console, markers, subtitle) live inside that panel,
    //so they keep the coordinates they always had, now relative to the view instead of the window.
    //
    //  window                 order of the children matters for docking: the one in front docks last, so the view is first
    //  +- ToolbarPanel  (Top)
    //  +- renderPanel   (Fill)  <- the swap chain; ToolsPanel, ConsolePanel, SelectedMarkerPanel, SubtitleLabel float over it
    //  +- StatusStrip   (Bottom)
    public partial class WorldForm : IDXHost
    {
        private RenderSurface renderPanel;

        /// <summary>The control the 3D view is drawn into (everything between the toolbar and the status bar)</summary>
        public Control RenderControl { get { return renderPanel; } }

        private void InitTopBar()
        {
            SuspendLayout();

            renderPanel = new RenderSurface();
            renderPanel.Name = "RenderPanel";
            renderPanel.BackColor = BackColor;
            //Anchored children measure their distance to the edges from the parent's size when it is first laid out, so the panel
            //must have the size the window had when they were placed (a new panel is 200x100: the right-anchored buttons would end
            //up far off screen). It is docked, which resizes it, only after that.
            renderPanel.Bounds = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);

            var floating = new Control[] { SelectedMarkerPanel, ConsolePanel, ToolsPanel, ToolsPanelShowButton, SubtitleLabel };
            foreach (var c in floating) //same order as before, so they stack the same way
            {
                Controls.Remove(c);
                renderPanel.Controls.Add(c);
            }
            renderPanel.PerformLayout(); //anchors are measured here, at the old size

            Controls.Remove(ToolbarPanel);
            Controls.Remove(StatusStrip);
            renderPanel.Dock = DockStyle.Fill;
            Controls.Add(renderPanel); //first = front = docked last, so it takes what the bars leave
            Controls.Add(ToolbarPanel);
            Controls.Add(StatusStrip);

            ToolbarPanel.BorderStyle = BorderStyle.None;
            ToolbarPanel.Dock = DockStyle.Top;
            ToolbarPanel.Height = Math.Max(Toolbar.Height, 25) + 2;
            ToolbarPanel.Visible = true;
            Toolbar.Dock = DockStyle.Fill;
            Toolbar.CanOverflow = true; //a narrow window folds the last buttons into the chevron instead of cutting them off

            //the mouse of the 3D view: these events don't bubble up from a child, and the coordinates are now the view's own
            renderPanel.MouseDown += WorldForm_MouseDown;
            renderPanel.MouseMove += WorldForm_MouseMove;
            renderPanel.MouseUp += WorldForm_MouseUp;

            ShowToolbarCheckBox.Checked = true;
            ShowToolbarCheckBox.Visible = false; //the toolbar can't be hidden any more

            ResumeLayout(true);
            renderPanel.CreateControl();
        }
    }
}
