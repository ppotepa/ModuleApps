using Modules;

namespace Ephemeris;

// Both queries share a session. Queue only cache misses so a slow request cannot block a cache hit.
internal sealed class JplCache<Q, T>(JplSession session, TimeProvider clock, int capacity)
    : IPipelineBehavior<Q, T> where Q : class, IRequest<T>
{
    private readonly Dictionary<Q, (T Value, DateTimeOffset Until)> entries = new();

    private bool TryGet(Q key, out T value)
    {
        lock (entries)
        {
            if (entries.TryGetValue(key, out var hit) && hit.Until > clock.GetUtcNow())
            {
                value = hit.Value;
                return true;
            }
        }
        value = default!;
        return false;
    }

    public async Task<T> InvokeAsync(Q request, Next<T> next, CancellationToken ct)
    {
        if (TryGet(request, out var hit)) return hit;
        await session.Gate.WaitAsync(ct);
        try
        {
            if (TryGet(request, out hit)) return hit;
            var result = await next(ct);
            lock (entries)
            {
                if (entries.Count >= capacity) entries.Remove(entries.MinBy(x => x.Value.Until).Key);
                entries[request] = (result, clock.GetUtcNow().AddHours(6));
            }
            return result;
        }
        catch (HttpRequestException) { throw new ModuleError("jpl_unavailable"); }
        finally { session.Gate.Release(); }
    }
}
