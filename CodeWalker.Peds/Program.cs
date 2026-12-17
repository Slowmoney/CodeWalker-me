using CodeWalker.GameFiles;
using CodeWalker.Properties;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CodeWalker.Peds
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            //Process.Start("CodeWalker.exe", "peds");

            CodeWalker.SettingsImport.ImportFromNetFramework(); //before anything reads the settings
            //keep the .NET Framework look: no DPI scaling by WinForms and the old default font (.NET Core switched it to Segoe UI 9)
            Application.SetHighDpiMode(HighDpiMode.DpiUnaware);
            Application.SetDefaultFont(new System.Drawing.Font("Microsoft Sans Serif", 8.25f));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            //Same check the main CodeWalker.exe does before opening any form. Without it the
            //Ped Viewer relied on PedsForm.Init() to choose the folder, which happens *after*
            //the form constructor has already created its GameFileCache - so the cache could be
            //built with a stale/default path and then fail to scan the game folder.
            if (!GTAFolder.UpdateGTAFolder(Settings.Default.RememberGTAFolder))
            {
                MessageBox.Show("Could not load CodeWalker because no valid GTA 5 folder was selected. CodeWalker will now exit.", "GTA 5 Folder Not Found", MessageBoxButtons.OK, MessageBoxIcon.Stop);
                return;
            }

            Application.Run(new PedsForm());

            GTAFolder.UpdateSettings();
        }
    }
}
