using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodeWalker.Rendering;
using Vortice.Direct3D11;

class HostForm : Form, DXForm, IDXHost
{
    public DXManager Dx = new DXManager();
    public Panel Surface = new Panel();
    public Form Form { get { return this; } }
    public Control RenderControl { get { return Surface; } }
    public HostForm(bool useHost)
    {
        ClientSize = new Size(400, 300);
        Surface.Location = new Point(0, 40); Surface.Size = new Size(300, 200);
        Controls.Add(Surface);
        var h = Handle; Surface.CreateControl();
        Dx.Init(useHost ? (DXForm)this : new Plain(this));
    }
    public void InitScene(ID3D11Device d) { }
    public void CleanupScene() { }
    public void RenderScene(ID3D11DeviceContext c) { Dx.ClearRenderTarget(c); }
    public void BuffersResized(int w, int h) { }
    public bool ConfirmQuit() { return true; }
}
class Plain : DXForm   // same form, but without IDXHost: the legacy path
{
    HostForm f; public Plain(HostForm f) { this.f = f; }
    public Form Form { get { return f; } }
    public void InitScene(ID3D11Device d) { } public void CleanupScene() { }
    public void RenderScene(ID3D11DeviceContext c) { f.Dx.ClearRenderTarget(c); }
    public void BuffersResized(int w, int h) { } public bool ConfirmQuit() { return true; }
}
static class P
{
    static int fails = 0;
    static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " " + info); if (!ok) fails++; }
    static Size Shot(bool useHost)
    {
        var f = new HostForm(useHost);
        Size res = Size.Empty;
        f.Shown += (s, e) => Task.Run(() =>
        {
            var t = f.Dx.CaptureNextFrame();
            if (t.Wait(8000)) res = t.Result.Size;
            f.BeginInvoke((Action)(() => f.Close()));
        });
        Application.Run(f);
        return res;
    }
    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        var a = Shot(true);
        Check("host-size", a == new Size(300, 200), a.ToString());
        var b = Shot(false);
        Check("legacy-size", b == new Size(400, 300), b.ToString());
        return fails;
    }
}
