using System;
using System.Diagnostics;
using System.Text;

namespace CodeWalker.Rendering
{
    /// <summary>
    /// Cheap per-phase timing of the render thread's frame (smoothed milliseconds), shown in the status bar,
    /// so it is visible where the CPU time of a frame goes and whether a change helped.
    /// Written by the render thread, read by the UI timer.
    /// </summary>
    public static class FrameProfiler
    {
        public const int Update = 0;  //input, space, camera, weather
        public const int World = 1;   //visibility / LOD hand-over, building the draw lists
        public const int Draw = 2;    //issuing the draw calls
        public const int Frame = 3;   //the whole frame's CPU time (without waiting for vsync)
        private static readonly string[] names = { "update", "world", "draw", "frame" };
        private static readonly double[] avg = new double[names.Length];
        private static readonly double tickMs = 1000.0 / Stopwatch.Frequency;

        public static long Begin()
        {
            return Stopwatch.GetTimestamp();
        }
        public static void End(int phase, long start)
        {
            double ms = (Stopwatch.GetTimestamp() - start) * tickMs;
            double a = avg[phase];
            avg[phase] = (a == 0) ? ms : a + (ms - a) * 0.1;
        }

        public static string Summary()
        {
            var sb = new StringBuilder();
            sb.Append("CPU ").Append(avg[Frame].ToString("0.0")).Append(" ms (");
            for (int i = 0; i < Frame; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(names[i]).Append(' ').Append(avg[i].ToString("0.0"));
            }
            return sb.Append(')').ToString();
        }
    }
}
