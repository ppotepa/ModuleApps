# neo.ephemeris API

## handles neo.nasa.track@2
Geocentric J2000 ecliptic XYZ. Uniform 30 minute samples. MoonOrbit covers +/-14 days.
Request: Neo.GetEncounter. Response: Neo.Encounter.
Timeout: 25000 ms. Errors: no_ephemeris, jpl_unavailable, incomplete_ephemeris, invalid_ephemeris, unsupported_period.
Example: {"objectId":"3802084","atUtc":"2026-12-19T00:36:00Z"}

## handles neo.nasa.orbit@2
Heliocentric J2000 ecliptic XYZ. Uniform samples from epochUtc minus halfMinutes to epochUtc plus halfMinutes.
Request: Neo.GetTrajectory. Response: Neo.Trajectory.
Timeout: 25000 ms. Errors: no_ephemeris, jpl_unavailable, incomplete_ephemeris, invalid_ephemeris, unsupported_period.
Example: {"objectId":"3802084","atUtc":"2026-12-19T00:36:00Z"}

## handles neo.nasa.track@1
Geocentric JPL vectors in km, every 30 minutes from 24 h before to 24 h after encounter UTC.
Request: Neo.GetTrack. Response: Neo.Track.
Timeout: 25000 ms. Errors: no_ephemeris, jpl_unavailable, incomplete_ephemeris, invalid_ephemeris, unsupported_period.
Example: {"objectId":"3802084","atUtc":"2026-12-19T00:36:00Z"}

## handles neo.nasa.orbit@1
JPL heliocentric ecliptic J2000 states [km, km/s] around encounter UTC. Uniform samples from -HalfMinutes to +HalfMinutes.
Request: Neo.GetOrbit. Response: Neo.Orbit.
Timeout: 25000 ms. Errors: no_ephemeris, jpl_unavailable, incomplete_ephemeris, invalid_ephemeris, unsupported_period.
Example: {"objectId":"3802084","atUtc":"2026-12-19T00:36:00Z"}

## requires neo.nasa.orbit@2
Heliocentric J2000 ecliptic XYZ. Uniform samples from epochUtc minus halfMinutes to epochUtc plus halfMinutes.
Request: Neo.GetTrajectory. Response: Neo.Trajectory.
Timeout: 25000 ms. Errors: no_ephemeris, jpl_unavailable, incomplete_ephemeris, invalid_ephemeris, unsupported_period.
Example: {"objectId":"3802084","atUtc":"2026-12-19T00:36:00Z"}

## requires neo.nasa.track@2
Geocentric J2000 ecliptic XYZ. Uniform 30 minute samples. MoonOrbit covers +/-14 days.
Request: Neo.GetEncounter. Response: Neo.Encounter.
Timeout: 25000 ms. Errors: no_ephemeris, jpl_unavailable, incomplete_ephemeris, invalid_ephemeris, unsupported_period.
Example: {"objectId":"3802084","atUtc":"2026-12-19T00:36:00Z"}

