using Modules;

namespace Neo;

public sealed record Approach(string ObjectId, string Name, DateTimeOffset AtUtc, decimal DistanceKm,
    decimal SpeedKmPerSecond, decimal? DiameterMinM, decimal? DiameterMaxM);

public static class Dates
{
    public static void Validate(DateOnly from, DateOnly to)
    {
        if (to.DayNumber - from.DayNumber is < 0 or > 6) throw new ModuleError("invalid_range");
    }
}
