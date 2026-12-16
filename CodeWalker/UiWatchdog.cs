using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CodeWalker
{
    /// <summary>
    /// Diagnostic aid: finds out what the UI thread is doing when the window "hangs".
    /// A background thread watches a heartbeat that the UI thread gives from a timer and from every rendered frame.
    /// When the UI thread has not answered for a while, or frames are slow, it writes a line with the state of the process
    /// (garbage collections, memory) to %LOCALAPPDATA%\CodeWalker\ui-stalls.log.
    /// It costs one timer tick every 250 ms and a sleeping thread; nothing is written unless the UI really stalls.
    ///
    /// It does NOT look at the stacks of the other threads by default: that needs Thread.Suspend, and a thread that is suspended
    /// inside the graphics driver (the render thread is, most of the time) or while it holds a lock of the runtime deadlocks the whole
    /// process (a window that cannot be restored, 0 % CPU): the watchdog itself was the cause of such a hang. Set the environment
    /// variable CW_STALL_STACKS=1 to get the stacks anyway, knowing that.
    /// </summary>
    public static class UiWatchdog
    {
        private const int StallMs = 1500;     //how long the UI thread must be silent before the first sample
        private const int SampleEveryMs = 1000;
        private const int MaxSamplesPerStall = 6;
        private const double SlowFrameMs = 100.0; //frames slower than this on average (under 10 fps) count as "slow"
        private const int SlowSampleEveryMs = 300;
        private const int MaxSlowSamples = 40;

        //Thread.Suspend is a risk (see above): only on request
        private static readonly bool WithStacks = Environment.GetEnvironmentVariable("CW_STALL_STACKS") == "1";

        private static Thread uiThread;
        private static long beat;
        private static volatile bool started;
        private static int generation; //a new Start() gives the watchdog thread of an earlier run a reason to end
        private static System.Windows.Forms.Timer ticker;

        public static string LogPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodeWalker", "ui-stalls.log"); }
        }

        public static bool IsRunning { get { return started; } }

        //must be called on the UI thread
        public static void Start()
        {
            if (started) return;
            started = true;
            int gen = Interlocked.Increment(ref generation);
            uiThread = Thread.CurrentThread;
            Interlocked.Exchange(ref lastFrame, 0);
            Interlocked.Exchange(ref avgFrameTicks, 0);
            Beat();

            ticker = new System.Windows.Forms.Timer();
            ticker.Interval = 250;
            ticker.Tick += (s, e) => Beat();
            ticker.Start();

            var wd = new Thread(() => Loop(gen));
            wd.IsBackground = true;
            wd.Name = "UiWatchdog";
            wd.Priority = ThreadPriority.AboveNormal;
            wd.Start();
        }

        public static void Stop()
        {
            if (!started) return;
            started = false;
            Interlocked.Increment(ref generation);
            var t = ticker;
            ticker = null;
            if (t != null) { t.Stop(); t.Dispose(); }
        }

        public static void Beat()
        {
            Interlocked.Exchange(ref beat, Stopwatch.GetTimestamp());
        }

        //called once per rendered frame: also tracks the average time between frames, to catch "slow but not frozen" periods
        private static volatile Thread frameThread; //the thread that draws the frames (DXManager.RenderLoop), not the UI thread
        private static long lastFrame;
        private static long avgFrameTicks; //exponential moving average of the frame interval
        public static void FrameBeat()
        {
            if (!started) return;
            frameThread = Thread.CurrentThread;
            long now = Stopwatch.GetTimestamp();
            long last = Interlocked.Exchange(ref lastFrame, now);
            Interlocked.Exchange(ref beat, now);
            if (last == 0) return;
            long dt = now - last;
            long avg = Interlocked.Read(ref avgFrameTicks);
            avg = (avg == 0) ? dt : avg + (dt - avg) / 6;
            Interlocked.Exchange(ref avgFrameTicks, avg);
        }

#pragma warning disable 618 //Thread.Suspend/Resume and StackTrace(Thread) are obsolete but are the only way to look at another thread's stack on .NET Framework
        private static string Capture(Thread th = null)
        {
            if (!WithStacks) return null;
            th = th ?? uiThread;
            try
            {
                th.Suspend();
                try
                {
                    return new StackTrace(th, true).ToString();
                }
                finally
                {
                    th.Resume();
                }
            }
            catch (Exception ex)
            {
                return "(could not capture: " + ex.Message + ")";
            }
        }
#pragma warning restore 618

        //what can be told without touching the other threads
        private static string Info()
        {
            try
            {
                long ws = Process.GetCurrentProcess().WorkingSet64 >> 20;
                return "process: garbage collections " + GC.CollectionCount(0) + "/" + GC.CollectionCount(1) + "/" + GC.CollectionCount(2)
                    + ", managed " + (GC.GetTotalMemory(false) >> 20) + " MB, working set " + ws + " MB, UI thread " + uiThread.ThreadState
                    + ((frameThread != null) ? ", render thread " + frameThread.ThreadState : "") + "  (CW_STALL_STACKS=1 adds the stacks of the threads)";
            }
            catch (Exception ex) { return "(" + ex.Message + ")"; }
        }

        private static bool AppIsActive()
        {
            try { return Form.ActiveForm != null; } catch { return false; }
        }

        private static void Loop(int gen)
        {
            int samples = 0;
            int slowSamples = 0;
            long lastSample = 0;
            while (started && (gen == Volatile.Read(ref generation)))
            {
                Thread.Sleep(100);
                if (!started || (gen != Volatile.Read(ref generation))) break;
                long now = Stopwatch.GetTimestamp();
                double silentMs = (now - Interlocked.Read(ref beat)) * 1000.0 / Stopwatch.Frequency;
                double avgFrameMs = Interlocked.Read(ref avgFrameTicks) * 1000.0 / Stopwatch.Frequency;
                bool framesRecent = ((now - Interlocked.Read(ref lastFrame)) * 1000.0 / Stopwatch.Frequency) < 2000;

                if ((silentMs < StallMs) && framesRecent && (avgFrameMs > SlowFrameMs))
                {
                    //not frozen, but rendering slowly: sample where the UI thread spends its time
                    if (slowSamples < MaxSlowSamples && ((now - lastSample) * 1000.0 / Stopwatch.Frequency >= SlowSampleEveryMs))
                    {
                        //The frames are drawn by their own render thread, so that is the stack that says why they are slow;
                        //the UI thread's stack is kept as well because it can be holding the render thread up (locks, the message pump).
                        if (!WithStacks)
                        {
                            lastSample = Stopwatch.GetTimestamp();
                            if (!AppIsActive()) continue; //an inactive window: the render loop sleeps 100 ms by design
                            slowSamples++;
                            Write("==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  SLOW FRAMES, avg " + ((int)avgFrameMs) + " ms/frame  (sample " + slowSamples + ")", Info());
                            continue;
                        }
                        var rt = frameThread;
                        string rst = ((rt != null) && (rt != uiThread)) ? Capture(rt) : null;
                        string st = Capture();
                        lastSample = Stopwatch.GetTimestamp();
                        if (IsIdleOrModal(st) && ((rst == null) || IsRenderWaiting(rst))) continue; //inactive window (the render loop sleeps 100 ms by design) or a dialog
                        slowSamples++;
                        Write("==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  SLOW FRAMES, avg " + ((int)avgFrameMs) + " ms/frame  (sample " + slowSamples + ")",
                            (rst != null) ? "[render thread]\r\n" + rst + "\r\n[UI thread]\r\n" + st : st);
                    }
                    continue;
                }
                if ((avgFrameMs > 0) && (avgFrameMs < SlowFrameMs * 0.7)) slowSamples = 0; //the slow period is over

                if (silentMs < StallMs)
                {
                    samples = 0;
                    continue;
                }
                if (samples >= MaxSamplesPerStall) continue;
                if ((samples > 0) && ((now - lastSample) * 1000.0 / Stopwatch.Frequency < SampleEveryMs)) continue;

                string trace = Capture(); //the UI thread is resumed before anything is written
                lastSample = Stopwatch.GetTimestamp();
                if (WithStacks && IsIdleOrModal(trace)) { samples++; continue; }
                samples++;
                if (!WithStacks) trace = Info();

                Write("==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  UI thread silent for " + ((int)silentMs) + " ms  (sample " + samples + ")", trace);
            }
        }

        //The stack of a window that waits for input, or that sits in a modal dialog (file dialog, message box), says nothing about slowness.
        //Without this check ~75% of the log was such samples: the frame rate average goes stale whenever drawing pauses.
        private static bool IsIdleOrModal(string trace)
        {
            if (string.IsNullOrEmpty(trace)) return true;
            int eol = trace.IndexOf('\n');
            string top = (eol > 0) ? trace.Substring(0, eol) : trace;
            if (top.Contains("WaitMessage") || top.Contains("GetMessageW") || top.Contains("MsgWaitForMultipleObjects")) return true;
            return trace.Contains("FileDialogNative.IFileDialog.Show") || trace.Contains("SafeNativeMethods.MessageBox(") || trace.Contains("Form.ShowDialog(");
        }

        //the render thread is only waiting for the next frame (vsync in Present, or its sleep when the window is inactive)
        private static bool IsRenderWaiting(string trace)
        {
            if (string.IsNullOrEmpty(trace)) return true;
            int eol = trace.IndexOf('\n');
            string top = (eol > 0) ? trace.Substring(0, eol) : trace;
            return top.Contains("Thread.Sleep") || top.Contains("SleepInternal") || top.Contains("Present(") || top.Contains("WaitHandle") || top.Contains("WaitOne");
        }

        private const long MaxLogBytes = 1024 * 1024; //the previous log is kept as ui-stalls.old.log

        private static void Write(string header, string trace)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine(header);
                sb.AppendLine(trace);
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                var fi = new FileInfo(LogPath);
                if (fi.Exists && (fi.Length > MaxLogBytes))
                {
                    var old = Path.Combine(fi.DirectoryName, "ui-stalls.old.log");
                    if (File.Exists(old)) File.Delete(old);
                    fi.MoveTo(old);
                }
                File.AppendAllText(LogPath, sb.ToString());
            }
            catch { }
        }
    }
}
