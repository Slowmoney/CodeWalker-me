using System;
using CodeWalker.GameFiles;
using CodeWalker.World;

namespace CodeWalker.Studio
{
    /// <summary>
    /// Loads a vehicle by model name: a game vehicle through its vehicles.meta entry, otherwise a model that only the project has
    /// (a pack opened in Project form registers its .yft files in the game cache, but has no vehicles.meta there).
    /// </summary>
    public static class VehicleLoader
    {
        public const string ProjectMake = "(project)";

        public static bool IsProject(Vehicle v) { return (v != null) && (v.InitData == null) && (v.Yft != null) && (v.DisplayMake == ProjectMake); }

        /// <summary>True when the project has a .yft for this model name (car.yft or car_hi.yft).</summary>
        public static bool HasProjectModel(GameFileCache gfc, string name)
        {
            if (gfc == null || string.IsNullOrEmpty(name)) return false;
            var lower = name.ToLowerInvariant();
            return gfc.HasProjectFile(JenkHash.GenHash(lower), GameFileType.Yft) || gfc.HasProjectFile(JenkHash.GenHash(lower + "_hi"), GameFileType.Yft);
        }

        /// <param name="cancel">Polled while waiting for the model; when it returns true the wait ends and Yft stays null.</param>
        public static void Init(Vehicle v, string name, GameFileCache gfc, bool hi, Func<bool> cancel)
        {
            Func<bool> stop = () => (cancel != null) && cancel();
            v.Init(name, gfc, hi, cancel);
            if ((v.InitData != null) && (v.Yft == null) && hi && !stop()) v.Init(name, gfc, false, cancel);   //no _hi model: use the normal one
            if ((v.InitData != null) || (v.Yft != null)) return;
            InitFromProject(v, name, gfc, hi, stop);
        }

        private static void InitFromProject(Vehicle v, string name, GameFileCache gfc, bool hi, Func<bool> stop)
        {
            var lower = name.ToLowerInvariant();
            var basehash = JenkHash.GenHash(lower);
            var hihash = JenkHash.GenHash(lower + "_hi");
            var order = hi ? new[] { hihash, basehash } : new[] { basehash, hihash };
            foreach (uint hash in order)
            {
                if (!gfc.HasProjectFile(hash, GameFileType.Yft)) continue;
                var yft = gfc.GetYft(hash);
                while ((yft != null) && !yft.Loaded)
                {
                    if (stop()) return;
                    System.Threading.Thread.Sleep(1);
                    yft = gfc.GetYft(hash);
                }
                if (yft?.Fragment?.Drawable == null) continue;
                v.Name = lower;
                v.NameHash = basehash;
                v.ModelHash = hash;
                v.Yft = yft;
                v.InitData = null;
                v.DisplayMake = ProjectMake;
                v.DisplayName = lower;
                v.UpdateEntity();
                return;
            }
        }
    }
}
