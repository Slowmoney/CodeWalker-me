using System.Windows.Forms;

namespace CodeWalker.Rendering
{
    /// <summary>
    /// Optional: a DXForm that wants the 3D view drawn into one of its child controls
    /// (so dock panels / toolbars can sit around it) instead of into the whole form.
    /// </summary>
    public interface IDXHost
    {
        Control RenderControl { get; }
    }
}
