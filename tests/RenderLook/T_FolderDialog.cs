using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using CodeWalker;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterFolderDialog()
        {
            Register("FolderDialogOnNet8", T_FolderDialogOnNet8);
            Register("WatchdogModalOnNet8", T_WatchdogModalOnNet8);
        }

        /// <summary>UiWatchdog skips samples where the UI thread sits in a modal dialog. The .NET Framework frame names it
        /// looked for (FileDialogNative.IFileDialog.Show, SafeNativeMethods.MessageBox) don't exist on .NET 8, so every
        /// second with the folder picker, a file dialog or a message box open was logged as a stall.</summary>
        static void T_WatchdogModalOnNet8()
        {
            var mi = typeof(CodeWalker.WorldForm).Assembly.GetType("CodeWalker.UiWatchdog")
                ?.GetMethod("IsIdleOrModal", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Check("watchdog-method", mi != null);
            if (mi == null) return;
            const string tail = "\n   at CodeWalker.WorldForm.OpenFolder()\n   at System.Windows.Forms.Application.ThreadContext.RunMessageLoop()";
            var modal = new[]
            {
                "   at CodeWalker.FolderBrowserExtension.IFileOpenDialog.Show(IntPtr hwndOwner)\n   at CodeWalker.FolderBrowserExtension.ShowDialogCore(FolderBrowserDialog fbd, IntPtr hWndOwner, Boolean multi, String[]& paths)" + tail,
                "   at Windows.Win32.UI.Shell.IFileDialog.Show(HWND hwndOwner)\n   at System.Windows.Forms.FileDialog.TryRunDialogVista(HWND hWndOwner, Boolean& returnValue)" + tail,
                "   at Windows.Win32.PInvoke.MessageBox(HWND hWnd, String lpText, String lpCaption, MESSAGEBOX_STYLE uType)\n   at System.Windows.Forms.MessageBox.ShowCore(IWin32Window owner, String text)" + tail,
            };
            for (int i = 0; i < modal.Length; i++)
                Check("watchdog-modal-" + i, (bool)mi.Invoke(null, new object[] { modal[i] }), modal[i].Substring(0, 60));
            var busy = "   at CodeWalker.Rendering.Renderer.RenderWorld()" + tail;
            Check("watchdog-busy-still-logged", !(bool)mi.Invoke(null, new object[] { busy }));
        }

        [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint threadId, EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        /// <summary>Open Folder (ProjectForm.OpenFolder → ShowDialogMulti) used .NET Framework internals by reflection
        /// (FileDialogNative.IFileDialog), which .NET 8 doesn't have: NullReferenceException before any window showed.
        /// The single and the multi-folder dialogs have to open a window, come back with Cancel when it's cancelled,
        /// and with the folder they opened in when OK is pressed there.</summary>
        static void T_FolderDialogOnNet8()
        {
            var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cw_folder_dialog_test");
            System.IO.Directory.CreateDirectory(dir);
            foreach (var (multi, ok) in new[] { (false, false), (true, false), (false, true), (true, true) })
            {
                string[] got = null; string sel = null;
                Exception err = null; bool seen = false; DialogResult res = DialogResult.None;
                uint tid = 0;
                var t = new Thread(() =>
                {
                    tid = GetCurrentThreadId();
                    try
                    {
                        using var fbd = new FolderBrowserDialog { SelectedPath = dir };
                        string[] paths = null;
                        res = multi ? fbd.ShowDialogMulti(out paths) : fbd.ShowDialogNew();
                        got = paths; sel = fbd.SelectedPath;
                    }
                    catch (Exception ex) { err = ex; }
                });
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
                var until = DateTime.Now.AddSeconds(15);
                while (t.IsAlive && DateTime.Now < until)
                {
                    Thread.Sleep(200);
                    if (tid == 0) continue;
                    EnumThreadWindows(tid, (h, l) =>
                    {
                        var sb = new StringBuilder(64); GetClassName(h, sb, 64);
                        if (sb.ToString() == "#32770" && IsWindowVisible(h))
                        {
                            seen = true;
                            PostMessage(h, 0x0111 /*WM_COMMAND*/, (IntPtr)(ok ? 1 /*IDOK*/ : 2 /*IDCANCEL*/), IntPtr.Zero);
                        }
                        return true;
                    }, IntPtr.Zero);
                }
                t.Join(5000);
                var n = (multi ? "folder-dialog-multi" : "folder-dialog") + (ok ? "-ok" : "-cancel");
                Check(n + "-no-exception", err == null, err == null ? "" : err.GetType().Name + ": " + err.Message);
                Check(n + "-window", seen);
                if (!ok) { Check(n + "-result", res == DialogResult.Cancel, res.ToString()); continue; }
                var want = dir.TrimEnd('\\');
                Check(n + "-result", res == DialogResult.OK, res.ToString());
                Check(n + "-selected", string.Equals(sel?.TrimEnd('\\'), want, StringComparison.OrdinalIgnoreCase), sel);
                if (multi) Check(n + "-paths", got != null && got.Length == 1 && string.Equals(got[0].TrimEnd('\\'), want, StringComparison.OrdinalIgnoreCase), got == null ? "null" : string.Join("|", got));
            }
        }
    }
}
