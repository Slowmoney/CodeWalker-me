


using CodeWalker.Properties;

namespace CodeWalker.GameFiles
{

    public static class GameFileCacheFactory
    {

        private static int created;
        /// <summary>How many caches this process has built (a window that is meant to share one must not add to it).</summary>
        public static int CreatedCount { get { return created; } }

        public static GameFileCache Create()
        {
            System.Threading.Interlocked.Increment(ref created);
            var s = Settings.Default;
            return new GameFileCache(s.CacheSize, s.CacheTime, GTAFolder.CurrentGTAFolder, GTAFolder.IsGen9, s.DLC, s.EnableMods, s.ExcludeFolders);
        }

    }

}