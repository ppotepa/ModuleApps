using System.Globalization;
using Modules;
using Neo;

namespace Ephemeris;

internal sealed class Horizons(JplClient client, EphemerisSettings settings) : IHandler<GetEncounter, Encounter>
{

    public async Task<Encounter> HandleAsync(GetEncounter q, CancellationToken ct)
    {
        if (settings.Demo || q.ObjectId.Length is < 1 or > 10 || !q.ObjectId.All(char.IsAsciiDigit))
            throw new ModuleError("no_ephemeris");
        var asteroid = await Vectors("DES=" + q.ObjectId + ";", q.AtUtc, ct);
        var moon = await Vectors("301", q.AtUtc, ct, 14 * 24);
        var center = moon.Length / 2;
        var track = new Encounter(q.AtUtc, 30, asteroid, moon[(center - 48)..(center + 49)], moon);
        return track;
    }

    private async Task<Position<Geocentric>[]> Vectors(string target, DateTimeOffset center, CancellationToken ct, int hours = 24)
    {
        string Stamp(int h) => Uri.EscapeDataString(center.UtcDateTime.AddHours(h).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        var url = "https://ssd.jpl.nasa.gov/api/horizons.api?format=text&EPHEM_TYPE=VECTORS&TIME_TYPE=UT&OBJ_DATA=NO"
            + "&CENTER='500%40399'&VEC_TABLE=1&CSV_FORMAT=YES&OUT_UNITS=KM-S&STEP_SIZE='30%20m'"
            + $"&COMMAND='{Uri.EscapeDataString(target)}'&START_TIME='{Stamp(-hours)}'&STOP_TIME='{Stamp(hours)}'";
        var rows = await client.Rows(url, ct);
        if (rows.Length != hours * 4 + 1) throw new ModuleError("incomplete_ephemeris");
        return rows.Select(row => new Position<Geocentric>(
            new(JplClient.Number(row, 2), JplClient.Number(row, 3), JplClient.Number(row, 4)))).ToArray();
    }
}
