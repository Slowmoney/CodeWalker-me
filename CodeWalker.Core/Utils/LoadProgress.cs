using System;

namespace CodeWalker
{
    /// <summary>
    /// Start-up progress (scanning the game archives, building the caches, loading the world).
    /// Only exact counts are reported: "done of total" for something that has a known total. A stage whose size isn't
    /// known hides the bar instead of guessing. Does nothing until a UI turns it on with <see cref="Enabled"/>.
    /// </summary>
    public static class LoadProgress
    {
        public static volatile bool Enabled;
        public static Action<int, int> Changed; //done, total; total <= 0 hides the bar

        /// <summary>A stage with no known total starts.</summary>
        public static void Begin(string stage)
        {
            if (!Enabled) return;
            Changed?.Invoke(0, 0);
        }
        /// <summary>done of total items of the current stage are finished.</summary>
        public static void Report(int done, int total)
        {
            if (!Enabled) return;
            Changed?.Invoke(done, total);
        }
        /// <summary>Start-up is over: hides the bar and stops reporting.</summary>
        public static void Done()
        {
            if (!Enabled) return;
            Enabled = false;
            Changed?.Invoke(0, 0);
        }
    }
}
