using Microsoft.Data.Sqlite;
using Modules;
using Neo;

namespace Catalog;

internal static class CoveragePolicy
{
    public static IEnumerable<RefreshApproaches> Missing(RefreshApproaches range,
        IReadOnlyDictionary<int, DateTimeOffset> times, DateTimeOffset now, bool force)
    {
        var yesterday = DateOnly.FromDateTime(now.UtcDateTime).DayNumber - 1;
        bool Due(int n) => force || !times.TryGetValue(n, out var stamp) ||
            now - stamp >= (n < yesterday ? TimeSpan.FromDays(30) : TimeSpan.FromHours(6));
        for (int day = range.From.DayNumber; day <= range.To.DayNumber;)
        {
            if (!Due(day)) { day++; continue; }
            var first = day++;
            while (day <= range.To.DayNumber && Due(day)) day++;
            yield return new(DateOnly.FromDayNumber(first), DateOnly.FromDayNumber(day - 1));
        }
    }
}
