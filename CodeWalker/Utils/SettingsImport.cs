using System;
using System.Configuration;
using System.IO;
using System.Linq;

namespace CodeWalker
{
    //.NET 8 keeps user.config in a different folder than the .NET Framework build did, so on the first start of the
    //.NET 8 build the settings (GTA folder, keys, layout...) would be gone. Before the settings are read for the first time,
    //copy the most recently written user.config of a .NET Framework build in, once. Anything going wrong leaves the defaults.
    public static class SettingsImport
    {
        public static void ImportFromNetFramework()
        {
            try
            {
                var cfg = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal);
                var target = cfg.FilePath;
                if (string.IsNullOrEmpty(target) || File.Exists(target)) return;

                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var roots = new[] { "dexyfex_software", "CodeWalker" }.Select(n => Path.Combine(local, n)).Where(Directory.Exists);
                var newest = roots
                    .SelectMany(r => Directory.GetDirectories(r, "CodeWalker.exe_Url_*"))
                    .SelectMany(d => Directory.GetFiles(d, "user.config", SearchOption.AllDirectories))
                    .Where(f => !string.Equals(Path.GetFullPath(f), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                if (newest == null) return;

                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(newest, target);
            }
            catch
            {
            }
        }
    }
}
