internal static class HttpErrors
{
    internal static int Status(string code) => code switch
    {
        "invalid_range" => 400,
        "busy" => 409,
        "timeout" => 504,
        "unavailable" or "storage_unavailable" => 503,
        "nasa_rate_limit" or "retry_later" => 429,
        "internal_error" => 500,
        _ => 502
    };
}
