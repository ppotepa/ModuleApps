using System.Globalization;
using Modules;
using Neo;

namespace Ephemeris;

internal sealed class Orbits(JplClient client, EphemerisSettings settings) : IHandler<GetTrajectory, Trajectory>
{
    private const int HalfSteps = 360;
    private const string Base = "https://ssd.jpl.nasa.gov/api/horizons.api?format=text&OBJ_DATA=NO&CSV_FORMAT=YES&REF_PLANE=ECLIPTIC&CENTER='500%4010'";

    public async Task<Trajectory> HandleAsync(GetTrajectory q, CancellationToken ct)
    {
        if (settings.Demo || q.ObjectId.Length is < 1 or > 10 || !q.ObjectId.All(char.IsAsciiDigit))
            throw new ModuleError("no_ephemeris");
        var target = Uri.EscapeDataString($"DES={q.ObjectId};");
        string Stamp(int minutes) => Uri.EscapeDataString(q.AtUtc.UtcDateTime.AddMinutes(minutes)
            .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));

        // The osculating period selects the time window only. All positions come from Horizons.
        var elements = await client.Rows($"{Base}&COMMAND='{target}'&EPHEM_TYPE=ELEMENTS&OUT_UNITS=AU-D" +
            $"&START_TIME='{Stamp(0)}'&STOP_TIME='{Stamp(1440)}'&STEP_SIZE='1%20d'", ct);
        var first = elements[0];
        var period = JplClient.Number(first, 13);
        if (period is <= 0 or > 36525) throw new ModuleError("unsupported_period");
        var step = (int)Math.Ceiling(Math.Max(365.26, period) * 720 / HalfSteps);
        var half = step * HalfSteps;
        async Task<StateVector<Heliocentric>[]> States(string id)
        {
            var rows = await client.Rows($"{Base}&COMMAND='{id}'&EPHEM_TYPE=VECTORS&TIME_TYPE=UT&VEC_TABLE=2&OUT_UNITS=KM-S" +
                $"&START_TIME='{Stamp(-half)}'&STOP_TIME='{Stamp(half)}'&STEP_SIZE='{step}%20m'", ct);
            if (rows.Length != 2 * HalfSteps + 1) throw new ModuleError("incomplete_ephemeris");
            return rows.Select(row => new StateVector<Heliocentric>(new(JplClient.Number(row, 2), JplClient.Number(row, 3), JplClient.Number(row, 4)), new(JplClient.Number(row, 5), JplClient.Number(row, 6), JplClient.Number(row, 7)))).ToArray();
        }
        var orbit = new Trajectory(q.AtUtc, half, period, JplClient.Number(first, 4), JplClient.Number(first, 2), await States(target), await States("399"));
        return orbit;
    }

}
