using Modules;

namespace Neo;

[Operation("neo.catalog.get-approaches", 1, "Local UTC dates inclusive, 1–7 days. Empty incomplete results mean missing coverage.",
    Example = """{"from":"2026-12-17","to":"2026-12-23"}""", Errors = new string[] { "invalid_range", "storage_unavailable" }, TimeoutMs = 3000)]
public sealed record GetApproaches(DateOnly From, DateOnly To) : IQuery<ApproachesResult>;
[Operation("neo.catalog.refresh-approaches", 1, "Replace complete UTC days from NASA, 1–7 inclusive. Do not retry on unknown outcome.",
    Example = """{"from":"2026-12-17","to":"2026-12-23"}""", Errors = new string[] { "invalid_range", "invalid_feed", "nasa_rate_limit", "nasa_unavailable", "retry_later", "storage_unavailable" }, TimeoutMs = 25000)]
public sealed record RefreshApproaches(DateOnly From, DateOnly To) : ICommand<long>;
[Operation("neo.catalog.ensure-coverage", 1, "Fill missing or stale UTC days. Concurrent calls reuse committed days. Returns the current revision.",
    Example = """{"from":"2026-12-17","to":"2026-12-23"}""", Errors = new string[] { "invalid_range", "invalid_feed", "nasa_rate_limit", "nasa_unavailable", "retry_later", "storage_unavailable" }, TimeoutMs = 25000)]
public sealed record EnsureCoverage(DateOnly From, DateOnly To) : ICommand<long>;
[Operation("neo.nasa.fetch-earth-approaches", 1, "Fetch Earth encounters for 1–7 inclusive UTC days. Distance in km, speed in km/s, diameter in m.",
    Example = """{"from":"2026-12-17","to":"2026-12-23"}""", Errors = new string[] { "invalid_range", "invalid_feed", "nasa_rate_limit", "nasa_unavailable", "retry_later", "storage_unavailable" }, TimeoutMs = 25000)]
public sealed record FetchEarthApproaches(DateOnly From, DateOnly To) : IQuery<Approach[]>;
[Operation("neo.catalog.approaches-changed", 1, "After commit, reload affected days. Notifications are transient.",
    Example = """{"from":"2026-12-17","to":"2026-12-23","revision":1}""", Errors = new string[] { "invalid_range", "invalid_feed", "nasa_rate_limit", "nasa_unavailable", "retry_later", "storage_unavailable" }, TimeoutMs = 25000)]
public sealed record ApproachesChanged(DateOnly From, DateOnly To, long Revision) : IEvent;
public sealed record ApproachesResult(Approach[] Items, bool IsComplete, DateTimeOffset? LastSyncUtc, long Revision, string Source);
public sealed record Approach(string ObjectId, string Name, DateTimeOffset AtUtc, decimal DistanceKm,
    decimal SpeedKmPerSecond, decimal? DiameterMinM, decimal? DiameterMaxM);

public static class Dates
{
    public static void Validate(DateOnly from, DateOnly to)
    {
        if (to.DayNumber - from.DayNumber is < 0 or > 6) throw new ModuleError("invalid_range");
    }
}
