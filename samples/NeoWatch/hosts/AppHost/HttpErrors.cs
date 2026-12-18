internal static class HttpErrors
{
    internal static readonly Dictionary<string, int> Codes = new()
    {
        ["invalid_range"] = 400, ["busy"] = 409, ["timeout"] = 504,
        ["unavailable"] = 503, ["storage_unavailable"] = 503,
        ["nasa_rate_limit"] = 429, ["retry_later"] = 429,
        ["internal_error"] = 500, ["message_too_large"] = 413,
        ["invalid_feed"] = 502, ["nasa_unavailable"] = 502, ["jpl_unavailable"] = 502,
        ["incomplete_ephemeris"] = 502, ["invalid_ephemeris"] = 502,
        ["no_ephemeris"] = 502, ["unsupported_period"] = 502
    };
}
