using Microsoft.Data.Sqlite;
using Modules;
using Neo;

namespace Catalog;

internal sealed class Importer(TimeProvider clock, Store store, IClient<FetchEarthApproaches, Approach[]> gateway,
    Outbox outbox)
{
    private readonly SemaphoreSlim mutex = new(1);
    private DateTimeOffset retryAfter;
    public async Task<long> Run(RefreshApproaches q, bool force, CancellationToken ct)
    {
        Dates.Validate(q.From, q.To);
        await mutex.WaitAsync(ct);
        bool committed = false;
        try
        {
            var now = clock.GetUtcNow();
            var (rev, times) = store.Coverage(q);
            foreach (var part in CoveragePolicy.Missing(q, times, now, force))
            {
                if (now < retryAfter) throw new ModuleError("retry_later");
                Approach[] data;
                try { data = await gateway.SendAsync(new(part.From, part.To), ct); }
                catch (ModuleError e) when (e.Message != "unavailable")
                {
                    retryAfter = now.AddMinutes(e.Message == "nasa_rate_limit" ? 30 : 2);
                    throw;
                }
                retryAfter = default;
                if (data.Any(a => string.IsNullOrWhiteSpace(a.ObjectId) || string.IsNullOrWhiteSpace(a.Name)
                    || a.DistanceKm < 0 || a.SpeedKmPerSecond < 0
                    || DateOnly.FromDateTime(a.AtUtc.UtcDateTime) < part.From
                    || DateOnly.FromDateTime(a.AtUtc.UtcDateTime) > part.To))
                    throw new ModuleError("invalid_feed");
                rev = store.Save(part, data, ct);
                committed = true;
            }
            return rev;
        }
        finally
        {
            mutex.Release();
            if (committed) await outbox.FlushAsync(CancellationToken.None);
        }
    }
}
