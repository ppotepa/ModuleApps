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
[Operation("neo.catalog.approaches-changed", 1, "After commit, reload affected days. Delivery can repeat. Deduplicate by revision.",
    Example = """{"from":"2026-12-17","to":"2026-12-23","revision":1}""", Errors = new string[] { "invalid_range", "invalid_feed", "nasa_rate_limit", "nasa_unavailable", "retry_later", "storage_unavailable" }, TimeoutMs = 25000)]
public sealed record ApproachesChanged(DateOnly From, DateOnly To, long Revision) : IEvent;
public sealed record ApproachesResult(Approach[] Items, bool IsComplete, DateTimeOffset? LastSyncUtc, long Revision, string Source);
