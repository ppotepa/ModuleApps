using Modules;

namespace Runtime;

/// <summary>Bounds active and queued work and rejects excess load without unbounded memory growth.</summary>
internal sealed class DispatchGate
{
    private readonly SemaphoreSlim active;
    private readonly int maximumOutstanding;
    private int outstanding;
    private readonly Dictionary<Guid, int> leases = [];

    internal DispatchGate(MessageLimits limits)
    {
        limits.Validate();
        active = new SemaphoreSlim(limits.MaximumConcurrency, limits.MaximumConcurrency);
        maximumOutstanding = checked(limits.MaximumConcurrency + limits.MaximumQueued);
    }

    internal async ValueTask<IDisposable> EnterAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var context = CallScope.Current ?? throw new ModuleError("invalid_route");
        var id = context.DispatchId;
        // A -> B -> C may re-enter A's process even when the module graph is acyclic.
        // Count one slot per active call tree, independent of user-supplied trace IDs.
        lock (leases)
        {
            if (context.Path.Length > 1 && leases.TryGetValue(id, out var references))
            {
                leases[id] = references + 1;
                return new Lease(this, id);
            }
        }
        if (Interlocked.Increment(ref outstanding) > maximumOutstanding)
        {
            Interlocked.Decrement(ref outstanding);
            Telemetry.Rejections.Add(1);
            throw new ModuleError("busy");
        }

        try
        {
            await active.WaitAsync(ct).ConfigureAwait(false);
            lock (leases)
            {
                // Concurrent branches can acquire separate permits before either registers.
                if (leases.TryGetValue(id, out var references))
                {
                    leases[id] = references + 1;
                    active.Release();
                    Interlocked.Decrement(ref outstanding);
                }
                else leases.Add(id, 1);
            }
            return new Lease(this, id);
        }
        catch
        {
            Interlocked.Decrement(ref outstanding);
            throw;
        }
    }

    // A caller may stop waiting before a handler observes cancellation. Keep its slot
    // until the actual task completes, including late faults and nested deliveries.
    internal Task<T> RunAsync<T>(Func<Task<T>> start, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var id = CallScope.Current?.DispatchId ?? throw new ModuleError("invalid_route");
        lock (leases)
        {
            if (!leases.TryGetValue(id, out var references)) throw new ModuleError("unavailable");
            leases[id] = references + 1;
        }
        Task<T> work;
        try { work = start(); }
        catch { Exit(id); throw; }
        if (work.IsCompleted)
        {
            Exit(id);
            return work;
        }
        _ = work.ContinueWith(completed =>
        {
            _ = completed.Exception;
            Exit(id);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return work.WaitAsync(ct);
    }

    private void Exit(Guid id)
    {
        lock (leases)
        {
            if (--leases[id] != 0) return;
            leases.Remove(id);
        }
        active.Release();
        Interlocked.Decrement(ref outstanding);
    }

    private sealed class Lease(DispatchGate owner, Guid id) : IDisposable
    {
        private DispatchGate? current = owner;
        public void Dispose() => Interlocked.Exchange(ref current, null)?.Exit(id);
    }
}
