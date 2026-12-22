using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace RenderLookTests
{
    static partial class Program
    {
        static void RegisterBrowseForm()
        {
            Register("BrowseFormOnNet8", T_BrowseFormOnNet8);
        }

        /// <summary>The RPF Browser widened its property grid's label column through PropertyGridView.labelRatio, a public
        /// field on .NET Framework; .NET 8 calls it _labelRatio, so GetField returned null and the form's Load threw.
        /// On x64 an exception in Load under Show() is swallowed, so the browser opened half set up (no GTA folder, no keys).
        /// The form has to finish its Load, and the label column still gets the wide ratio (4).</summary>
        static void T_BrowseFormOnNet8()
        {
            Exception err = null; double? ratio = null; string folder = null;
            var t = new Thread(() =>
            {
                try
                {
                    using var f = new CodeWalker.Tools.BrowseForm { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Left = -3000 };
                    f.Show();
                    Application.DoEvents();
                    folder = (typeof(CodeWalker.Tools.BrowseForm).GetField("FolderTextBox", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(f) as TextBox)?.Text;
                    var pgf = typeof(CodeWalker.Tools.BrowseForm).GetField("DetailsPropertyGrid", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    var pg = pgf?.GetValue(f) as PropertyGrid;
                    if (pg != null)
                    {
                        foreach (Control c in pg.Controls)
                        {
                            if (c.GetType().Name != "PropertyGridView") continue;
                            var fi = c.GetType().GetField("_labelRatio", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                                ?? c.GetType().GetField("labelRatio", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                            if (fi != null) ratio = (double)fi.GetValue(c);
                        }
                    }
                    f.Close();
                }
                catch (Exception ex) { err = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join(60000);
            Check("browse-form-opens", err == null, err == null ? "" : err.GetType().Name + ": " + err.Message);
            //an exception in Load under Show() is swallowed on x64 Windows: the form opens, but Load stops where it threw
            Check("browse-form-load-completed", !string.IsNullOrEmpty(folder) && folder == CodeWalker.GTAFolder.CurrentGTAFolder, folder ?? "null");
            Check("browse-form-label-ratio", ratio == 4.0, ratio?.ToString() ?? "null");
        }
    }
}
