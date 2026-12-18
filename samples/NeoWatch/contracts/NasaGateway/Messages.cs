using Modules;

namespace Neo;

[Operation("neo.nasa.fetch-earth-approaches", 1, "Fetch Earth encounters for 1–7 inclusive UTC days. Distance in km, speed in km/s, diameter in m.",
    Example = """{"from":"2026-12-17","to":"2026-12-23"}""", Errors = new string[] { "invalid_range", "invalid_feed", "nasa_rate_limit", "nasa_unavailable", "retry_later", "storage_unavailable" }, TimeoutMs = 25000)]
public sealed record FetchEarthApproaches(DateOnly From, DateOnly To) : IQuery<Approach[]>;
