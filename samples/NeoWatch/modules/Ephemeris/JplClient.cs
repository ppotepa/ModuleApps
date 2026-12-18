using System.Globalization;
using Modules;

namespace Ephemeris;

internal sealed class JplClient(HttpClient http)
{
    internal async Task<string[][]> Rows(string url, CancellationToken ct)
    {
        var raw = await http.GetStringAsync(url, ct);
        int start = raw.IndexOf("$$SOE", StringComparison.Ordinal);
        int end = raw.IndexOf("$$EOE", StringComparison.Ordinal);
        if (start < 0 || end <= start + 5) throw new ModuleError("no_ephemeris");
        var rows = raw[(start + 5)..end].Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (rows.Length == 0) throw new ModuleError("incomplete_ephemeris");
        return rows.Select(r => r.Split(',')).ToArray();
    }
    internal static double Number(string[] row, int index) =>
        index < row.Length && double.TryParse(row[index], NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
        && double.IsFinite(n) ? n : throw new ModuleError("invalid_ephemeris");
}
