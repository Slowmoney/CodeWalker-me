using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace CodeWalker
{
    /// <summary>
    /// The "data loop": a small pool of worker threads that keeps the application's derived data (what is visible, what a model
    /// needs, answers for the MCP server...) up to date, so the UI thread and the render thread don't have to.
    ///
    ///  * Work is grouped in partitions. Jobs of one partition always run one at a time, in order, so the data a partition owns
    ///    needs no locks. Different partitions run in parallel on different workers. More workers / more partitions = more
    ///    data loops, without any new thread code.
    ///  * A job can carry a key. While a job with that key is waiting, a new one with the same key replaces it (the latest wins);
    ///    while one is running, at most one follow-up is queued. So repeated invalidations never pile up into duplicate work.
    ///  * Results are published as immutable snapshots (DataCell). Readers just read the newest one; they never wait for a writer.
    /// </summary>
    public sealed class DataLoop : IDisposable
    {
        private readonly List<Thread> threads = new List<Thread>();
        private readonly SemaphoreSlim readySignal = new SemaphoreSlim(0);
        private readonly ConcurrentQueue<DataPartition> readyHigh = new ConcurrentQueue<DataPartition>();
        private readonly ConcurrentQueue<DataPartition> readyNormal = new ConcurrentQueue<DataPartition>();
        private readonly ConcurrentDictionary<string, DataPartition> partitions = new ConcurrentDictionary<string, DataPartition>();
        private readonly List<Timer> timers = new List<Timer>();
        private volatile bool stopped;

        public string Name { get; private set; }
        public int Workers { get; private set; }
        public long JobsRun;

        public DataLoop(string name, int workers)
        {
            Name = name;
            Workers = Math.Max(1, workers);
            for (int i = 0; i < Workers; i++)
            {
                var t = new Thread(Work) { IsBackground = true, Name = name + " " + (i + 1), Priority = ThreadPriority.BelowNormal };
                threads.Add(t);
                t.Start();
            }
        }

        /// <summary>The partition with this name (created on first use). high: served before the normal ones.</summary>
        public DataPartition Partition(string name, bool high = false)
        {
            return partitions.GetOrAdd(name, n => new DataPartition(this, n, high));
        }

        /// <summary>Runs the action on the partition now and then, without ever stacking up runs.</summary>
        public void Every(DataPartition p, TimeSpan period, Action a, string key)
        {
            var timer = new Timer(_ => { if (!stopped) p.Post(a, key); }, null, period, period);
            lock (timers) timers.Add(timer);
        }

        internal void MakeReady(DataPartition p)
        {
            if (stopped) return;
            (p.High ? readyHigh : readyNormal).Enqueue(p);
            readySignal.Release();
        }

        private void Work()
        {
            while (!stopped)
            {
                try { readySignal.Wait(); }
                catch (ObjectDisposedException) { return; }
                if (stopped) return;
                DataPartition p;
                if (!readyHigh.TryDequeue(out p) && !readyNormal.TryDequeue(out p)) continue;
                p.RunSlice();
            }
        }

        public void Dispose()
        {
            if (stopped) return;
            stopped = true;
            lock (timers) { foreach (var t in timers) t.Dispose(); timers.Clear(); }
            try { readySignal.Release(Workers); } catch { }
        }
    }

    public sealed class DataPartition
    {
        private readonly DataLoop loop;
        private readonly ConcurrentQueue<DataJob> queue = new ConcurrentQueue<DataJob>();
        private readonly Dictionary<string, DataJob> keyed = new Dictionary<string, DataJob>();
        private readonly object sync = new object(); //held for a few instructions at a time: swapping a queued job, start/finish bookkeeping
        private int scheduled;
        public readonly string Name;
        public readonly bool High;

        internal DataPartition(DataLoop l, string name, bool high) { loop = l; Name = name; High = high; }

        /// <summary>Runs the function on this partition and returns its result. Same key while waiting: the newest function replaces the older one and both callers get its result.</summary>
        public Task<T> Query<T>(Func<T> f, string key = null)
        {
            var task = Submit(() => (object)f(), key);
            return Cast<T>(task);
        }

        public Task Post(Action a, string key = null)
        {
            return Submit(() => { a(); return null; }, key);
        }

        /// <summary>Waits for the answer (for threads that are allowed to wait, like the MCP request threads).</summary>
        public T QueryWait<T>(Func<T> f, int timeoutMs, string key = null)
        {
            var t = Query(f, key);
            try
            {
                if (!t.Wait(timeoutMs)) throw new TimeoutException("The data loop didn't answer in " + (timeoutMs / 1000) + "s");
            }
            catch (AggregateException ex)
            {
                throw ex.InnerException ?? ex;
            }
            return t.Result;
        }

        private static async Task<T> Cast<T>(Task<object> t)
        {
            return (T)await t.ConfigureAwait(false);
        }

        private Task<object> Submit(Func<object> run, string key)
        {
            Task<object> result;
            lock (sync)
            {
                DataJob existing;
                if ((key != null) && keyed.TryGetValue(key, out existing))
                {
                    if (!existing.Started)
                    {
                        existing.Run = run; //the newest request replaces the one that hasn't started
                        return existing.Tcs.Task;
                    }
                    //it is running: one follow-up at most
                    if (existing.Follow == null) existing.Follow = new DataJob(key, run);
                    else existing.Follow.Run = run;
                    return existing.Follow.Tcs.Task;
                }
                var job = new DataJob(key, run);
                if (key != null) keyed[key] = job;
                queue.Enqueue(job);
                result = job.Tcs.Task;
            }
            Schedule();
            return result;
        }

        private void Schedule()
        {
            if (Interlocked.CompareExchange(ref scheduled, 1, 0) == 0) loop.MakeReady(this);
        }

        //called by a worker thread: run jobs for a short while, then let other partitions have the worker
        internal void RunSlice()
        {
            var sw = Stopwatch.StartNew();
            while (true)
            {
                DataJob job;
                if (!queue.TryDequeue(out job))
                {
                    Volatile.Write(ref scheduled, 0);
                    if (queue.IsEmpty || (Interlocked.CompareExchange(ref scheduled, 1, 0) != 0)) return; //a job arrived meanwhile: keep going
                    continue;
                }

                Func<object> run;
                lock (sync)
                {
                    job.Started = true;
                    run = job.Run;
                }
                try
                {
                    var r = run();
                    job.Tcs.TrySetResult(r);
                }
                catch (Exception ex)
                {
                    job.Tcs.TrySetException(ex);
                }
                Interlocked.Increment(ref loop.JobsRun);

                lock (sync)
                {
                    if (job.Key != null)
                    {
                        keyed.Remove(job.Key);
                        if (job.Follow != null)
                        {
                            keyed[job.Key] = job.Follow;
                            queue.Enqueue(job.Follow);
                        }
                    }
                }

                if (sw.ElapsedMilliseconds > 8 && !queue.IsEmpty)
                {
                    loop.MakeReady(this); //still marked as scheduled; go to the back of the line
                    return;
                }
            }
        }
    }

    internal sealed class DataJob
    {
        public readonly string Key;
        public Func<object> Run;
        public bool Started;
        public DataJob Follow;
        public readonly TaskCompletionSource<object> Tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        public DataJob(string key, Func<object> run) { Key = key; Run = run; }
    }

    /// <summary>One immutable result of a computation, with the version it was published as.</summary>
    public sealed class DataSnapshot<T>
    {
        public readonly T Value;
        public readonly long Version;
        public DataSnapshot(T value, long version) { Value = value; Version = version; }
    }

    /// <summary>
    /// A piece of derived data: computed on its partition, published as a snapshot that anybody can read at any time without locks.
    /// Invalidate() asks for a recalculation; many invalidations while one is running become a single follow-up.
    /// </summary>
    public sealed class DataCell<T>
    {
        private readonly DataPartition partition;
        private readonly Func<T> compute;
        private readonly string key;
        private volatile DataSnapshot<T> current;
        private long version;

        public DataCell(DataPartition p, string name, Func<T> computeFunc)
        {
            partition = p;
            key = "cell:" + name;
            compute = computeFunc;
        }

        public DataSnapshot<T> Snapshot { get { return current; } }
        public T Value { get { var s = current; return (s != null) ? s.Value : default(T); } }
        public long Version { get { var s = current; return (s != null) ? s.Version : 0; } }

        public Task Invalidate()
        {
            return partition.Post(Recompute, key);
        }

        private void Recompute()
        {
            var v = compute();
            current = new DataSnapshot<T>(v, Interlocked.Increment(ref version));
        }
    }
}
