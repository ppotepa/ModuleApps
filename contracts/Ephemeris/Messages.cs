using Modules;

namespace Neo;

[Operation("neo.nasa.track", 1, "Geocentric JPL vectors in km, every 30 minutes from 24 h before to 24 h after encounter UTC.",
    Example = """{"objectId":"3802084","atUtc":"2026-12-19T00:36:00Z"}""", Errors = new string[] { "no_ephemeris", "jpl_unavailable", "incomplete_ephemeris", "invalid_ephemeris", "unsupported_period" }, TimeoutMs = 25000)]
public sealed record GetTrack(string ObjectId, DateTimeOffset AtUtc) : IQuery<Track>;
public sealed record Track(double[][] Asteroid, double[][] Moon);
[Operation("neo.nasa.orbit", 1, "JPL heliocentric ecliptic J2000 states [km, km/s] around encounter UTC. Uniform samples from -HalfMinutes to +HalfMinutes.",
    Example = """{"objectId":"3802084","atUtc":"2026-12-19T00:36:00Z"}""", Errors = new string[] { "no_ephemeris", "jpl_unavailable", "incomplete_ephemeris", "invalid_ephemeris", "unsupported_period" }, TimeoutMs = 25000)]
public sealed record GetOrbit(string ObjectId, DateTimeOffset AtUtc) : IQuery<Orbit>;
public sealed record Orbit(double[][] Asteroid, double[][] Earth, int HalfMinutes, double PeriodDays, double Inclination, double Eccentricity);

public interface IReferenceFrame;
public sealed class Geocentric : IReferenceFrame;
public sealed class Heliocentric : IReferenceFrame;
public interface IUnit;
public sealed class Kilometers : IUnit;
public sealed class KilometersPerSecond : IUnit;
public readonly record struct Vector3<TUnit>(double X, double Y, double Z) where TUnit : IUnit;
public sealed record Position<TFrame>(Vector3<Kilometers> PositionKm) where TFrame : IReferenceFrame;
public sealed record StateVector<TFrame>(Vector3<Kilometers> PositionKm, Vector3<KilometersPerSecond> VelocityKmPerSecond) where TFrame : IReferenceFrame;

[Operation("neo.nasa.track", 2, "Geocentric J2000 ecliptic XYZ. Uniform 30 minute samples. MoonOrbit covers +/-14 days.",
    Example = """{"objectId":"3802084","atUtc":"2026-12-19T00:36:00Z"}""", Errors = new string[] { "no_ephemeris", "jpl_unavailable", "incomplete_ephemeris", "invalid_ephemeris", "unsupported_period" }, TimeoutMs = 25000)]
public sealed record GetEncounter(string ObjectId, DateTimeOffset AtUtc) : IQuery<Encounter>;
public sealed record Encounter(DateTimeOffset EpochUtc, int StepMinutes, Position<Geocentric>[] Asteroid,
    Position<Geocentric>[] Moon, Position<Geocentric>[] MoonOrbit);

[Operation("neo.nasa.orbit", 2, "Heliocentric J2000 ecliptic XYZ. Uniform samples from epochUtc minus halfMinutes to epochUtc plus halfMinutes.",
    Example = """{"objectId":"3802084","atUtc":"2026-12-19T00:36:00Z"}""", Errors = new string[] { "no_ephemeris", "jpl_unavailable", "incomplete_ephemeris", "invalid_ephemeris", "unsupported_period" }, TimeoutMs = 25000)]
public sealed record GetTrajectory(string ObjectId, DateTimeOffset AtUtc) : IQuery<Trajectory>;
public sealed record Trajectory(DateTimeOffset EpochUtc, int HalfMinutes, double PeriodDays, double InclinationDegrees,
    double Eccentricity, StateVector<Heliocentric>[] Asteroid, StateVector<Heliocentric>[] Earth);
