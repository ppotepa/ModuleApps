using System.Collections.Concurrent;
using System.Diagnostics;
using Modules;

namespace Runtime;

internal sealed class WorkTracker
{
    private readonly ConcurrentDictionary<long,long> running = new();
    private long sequence;
    private int peak;
    private long completed;
    private readonly Dictionary<string, Limit> limits = [];
    internal int Active => running.Count;
    internal int Waiting => limits.Values.Sum(l => l.Waiting);
    internal int Peak => Interlocked.Exchange(ref peak, Active);
    internal long Completed => Interlocked.Read(ref completed);
    internal double Oldest => running.Values.Select(t => Stopwatch.GetElapsedTime(t).TotalSeconds).DefaultIfEmpty().Max();

    internal void Configure(int parallel, int queue, Dictionary<string,int>? operations)
    {
        limits.Add("", new Limit(parallel, queue));
        foreach (var (key, count) in operations ?? []) limits.Add(key, new Limit(count, queue));
    }

    internal async Task<T> Run<T>(string operation, Func<Task<T>> work, CancellationToken ct)
    {
        using var op = limits.TryGetValue(operation, out var narrow) ? await narrow.Enter(ct) : null;
        using var module = limits.TryGetValue("", out var wide) ? await wide.Enter(ct) : null;
        ct.ThrowIfCancellationRequested();
        var ticket = Interlocked.Increment(ref sequence);
        running[ticket] = Stopwatch.GetTimestamp();
        var count = Active;
        int previous;
        while ((previous = Volatile.Read(ref peak)) < count && Interlocked.CompareExchange(ref peak, count, previous) != previous) { }
        var tag = new KeyValuePair<string, object?>("operation", operation);
        Telemetry.Active.Add(1, tag);
        try { return await work().ConfigureAwait(false); }
        finally
        {
            running.TryRemove(ticket, out _);
            Interlocked.Increment(ref completed);
            Telemetry.Active.Add(-1, tag);
            Telemetry.Completions.Add(1, tag);
        }
    }

    private sealed class Limit(int count, int queue)
    {
        private readonly SemaphoreSlim semaphore = new(count);
        private int outstanding;
        internal int Waiting => Math.Max(0, Volatile.Read(ref outstanding) - count);
        internal async Task<IDisposable> Enter(CancellationToken ct)
        {
            if (Interlocked.Increment(ref outstanding) > count + queue)
            {
                Interlocked.Decrement(ref outstanding);
                Telemetry.Rejections.Add(1);
                throw new ModuleError("busy");
            }
            try { await semaphore.WaitAsync(ct); return new Lease(this); }
            catch { Interlocked.Decrement(ref outstanding); throw; }
        }
        private sealed class Lease(Limit owner) : IDisposable
        {
            public void Dispose()
            {
                Interlocked.Decrement(ref owner.outstanding);
                owner.semaphore.Release();
            }
        }
    }
}
