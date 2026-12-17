using Modules;
using Neo;

namespace Ephemeris;

internal sealed class LegacyTrack(IClient<GetEncounter, Encounter> client) : QueryHandler<GetTrack, Track>
{
    protected override async Task<Track> ExecuteAsync(GetTrack q, CancellationToken ct)
    {
        var data = await client.SendAsync(new(q.ObjectId, q.AtUtc), ct);
        return new(Legacy.Positions(data.Asteroid), Legacy.Positions(data.Moon));
    }
}
internal sealed class LegacyOrbit(IClient<GetTrajectory, Trajectory> client) : QueryHandler<GetOrbit, Orbit>
{
    protected override async Task<Orbit> ExecuteAsync(GetOrbit q, CancellationToken ct)
    {
        var data = await client.SendAsync(new(q.ObjectId, q.AtUtc), ct);
        return new(Legacy.States(data.Asteroid), Legacy.States(data.Earth), data.HalfMinutes,
            data.PeriodDays, data.InclinationDegrees, data.Eccentricity);
    }
}
internal static class Legacy
{
    public static double[][] Positions(Position<Geocentric>[] values) =>
        values.Select(p => new[] { p.PositionKm.X, p.PositionKm.Y, p.PositionKm.Z }).ToArray();
    public static double[][] States(StateVector<Heliocentric>[] values) =>
        values.Select(p => new[]{p.PositionKm.X,p.PositionKm.Y,p.PositionKm.Z,
            p.VelocityKmPerSecond.X,p.VelocityKmPerSecond.Y,p.VelocityKmPerSecond.Z}).ToArray();
}
