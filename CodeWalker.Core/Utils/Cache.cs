using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CodeWalker
{
    /// <summary>
    /// A memory-budgeted cache of loaded files that readers can use from any thread without ever waiting.
    ///
    ///  * Lookups (TryGet) are lock-free: a concurrent dictionary, and "used just now" is a time stamp written on the item.
    ///    There is no recency list to reorder, so a lookup never touches shared structure.
    ///  * Forgetting (Compact / making room) is the writer's job: it scans the stamps. It runs at most one at a time, never from a lookup,
    ///    and BeginFrame only does it a couple of times a second.
    /// </summary>
    public class Cache<TKey, TVal> where TVal : Cacheable<TKey>
    {
        public long MaxMemoryUsage = 536870912; //512mb
        public long CurrentMemoryUsage = 0;
        public long LastRefusedTicks = 0; //UtcNow ticks of the last time an item was turned away because the cache was full
        public double CacheTime = 10.0; //seconds to keep something that's not used
        public DateTime CurrentTime = DateTime.Now;

        private readonly ConcurrentDictionary<TKey, TVal> items = new ConcurrentDictionary<TKey, TVal>();
        private readonly object evictLock = new object();
        private long lastCompactStamp;   //Stopwatch ticks
        private long lastMakeRoomTicks;  //UtcNow ticks
        private const double CompactEverySeconds = 0.5;
        private const long MakeRoomEveryTicks = 2000000; //200 ms: a full cache that can't free anything isn't searched again for every request

        public int Count
        {
            get
            {
                return items.Count;
            }
        }

        public Cache()
        {
        }
        public Cache(long maxMemoryUsage, double cacheTime)
        {
            MaxMemoryUsage = maxMemoryUsage;
            CacheTime = cacheTime;
        }

        public void BeginFrame()
        {
            CurrentTime = DateTime.Now;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if ((now - Interlocked.Read(ref lastCompactStamp)) < (long)(CompactEverySeconds * System.Diagnostics.Stopwatch.Frequency)) return;
            if (!Monitor.TryEnter(evictLock)) return;   //somebody else is forgetting things right now
            try
            {
                Interlocked.Exchange(ref lastCompactStamp, now);
                Compact();
            }
            finally
            {
                Monitor.Exit(evictLock);
            }
        }

        public TVal TryGet(TKey key)
        {
            TVal v;
            if (items.TryGetValue(key, out v))
            {
                v.LastUseTime = CurrentTime;
                return v;
            }
            return null;
        }

        public bool TryAdd(TKey key, TVal item)
        {
            item.Key = key;
            item.LastUseTime = DateTime.Now; //a brand new item counts as used just now - otherwise the next Compact() throws it out before it is ever touched
            if (!CanAdd()) MakeRoom();
            if (CanAdd())
            {
                if (!items.TryAdd(key, item)) return false; //already there
                Interlocked.Add(ref CurrentMemoryUsage, item.MemoryUsage);
                return true;
            }
            //really shouldn't get here, but it's possible under stress.
            Interlocked.Exchange(ref LastRefusedTicks, DateTime.UtcNow.Ticks);
            return false;
        }

        public bool CanAdd()
        {
            return Interlocked.Read(ref CurrentMemoryUsage) < MaxMemoryUsage;
        }

        //cache full: forget what hasn't been used for the longest, as long as it hasn't been used for CacheTime (then for half of it)
        private void MakeRoom()
        {
            if (!Monitor.TryEnter(evictLock)) return;
            try
            {
                if (CanAdd()) return;
                long nowTicks = DateTime.UtcNow.Ticks;
                if ((nowTicks - Interlocked.Read(ref lastMakeRoomTicks)) < MakeRoomEveryTicks) return;
                Interlocked.Exchange(ref lastMakeRoomTicks, nowTicks);
                var oldest = items.Values.OrderBy(v => v.LastUseTime).ToList();
                double cachetime = CacheTime;
                for (int iter = 0; (iter < 2) && !CanAdd(); iter++)
                {
                    foreach (var v in oldest)
                    {
                        if (CanAdd()) break;
                        if ((CurrentTime - v.LastUseTime).TotalSeconds <= cachetime) break;
                        RemoveItem(v);
                    }
                    cachetime *= 0.5;
                }
            }
            finally
            {
                Monitor.Exit(evictLock);
            }
        }

        private void RemoveItem(TVal v)
        {
            //only if the cache still holds this very item (it may have been replaced meanwhile)
            if (((ICollection<KeyValuePair<TKey, TVal>>)items).Remove(new KeyValuePair<TKey, TVal>(v.Key, v)))
            {
                Interlocked.Add(ref CurrentMemoryUsage, -v.MemoryUsage);
            }
        }

        public void Clear()
        {
            items.Clear();
            Interlocked.Exchange(ref CurrentMemoryUsage, 0);
        }

        public void Remove(TKey key)
        {
            TVal v;
            if (items.TryRemove(key, out v))
            {
                Interlocked.Add(ref CurrentMemoryUsage, -v.MemoryUsage);
            }
        }

        public void Compact()
        {
            var now = CurrentTime;
            foreach (var kv in items)
            {
                var v = kv.Value;
                if ((now - v.LastUseTime).TotalSeconds >= CacheTime) RemoveItem(v);
            }
        }

    }

    public abstract class Cacheable<TKey>
    {
        public TKey Key;
        public DateTime LastUseTime;
        public long MemoryUsage;
    }

}
