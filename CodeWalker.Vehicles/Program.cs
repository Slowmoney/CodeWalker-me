using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CodeWalker.Vehicles
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            //Process.Start("CodeWalker.exe", "vehicles");

            CodeWalker.SettingsImport.ImportFromNetFramework(); //before anything reads the settings
            //keep the .NET Framework look: no DPI scaling by WinForms and the old default font (.NET Core switched it to Segoe UI 9)
            Application.SetHighDpiMode(HighDpiMode.DpiUnaware);
            Application.SetDefaultFont(new System.Drawing.Font("Microsoft Sans Serif", 8.25f));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new VehicleForm());

            GTAFolder.UpdateSettings();
        }
    }
}
