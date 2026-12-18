# neo.dashboard API

## requires neo.catalog.get-approaches@1
Local UTC dates inclusive, 1–7 days. Empty incomplete results mean missing coverage.
Request: Neo.GetApproaches. Response: Neo.ApproachesResult.
Timeout: 3000 ms. Errors: invalid_range, storage_unavailable.
Example: {"from":"2026-12-17","to":"2026-12-23"}

## requires neo.catalog.ensure-coverage@1
Fill missing or stale UTC days. Concurrent calls reuse committed days. Returns the current revision.
Request: Neo.EnsureCoverage. Response: System.Int64.
Timeout: 25000 ms. Errors: invalid_range, invalid_feed, nasa_rate_limit, nasa_unavailable, retry_later, storage_unavailable.
Example: {"from":"2026-12-17","to":"2026-12-23"}

## requires neo.nasa.track@2
Geocentric J2000 ecliptic XYZ. Uniform 30 minute samples. MoonOrbit covers +/-14 days.
Request: Neo.GetEncounter. Response: Neo.Encounter.
Timeout: 25000 ms. Errors: no_ephemeris, jpl_unavailable, incomplete_ephemeris, invalid_ephemeris, unsupported_period.
Example: {"objectId":"3802084","atUtc":"2026-12-19T00:36:00Z"}

## requires neo.nasa.track@1
Geocentric JPL vectors in km, every 30 minutes from 24 h before to 24 h after encounter UTC.
Request: Neo.GetTrack. Response: Neo.Track.
Timeout: 25000 ms. Errors: no_ephemeris, jpl_unavailable, incomplete_ephemeris, invalid_ephemeris, unsupported_period.
Example: {"objectId":"3802084","atUtc":"2026-12-19T00:36:00Z"}

## requires neo.nasa.orbit@2
Heliocentric J2000 ecliptic XYZ. Uniform samples from epochUtc minus halfMinutes to epochUtc plus halfMinutes.
Request: Neo.GetTrajectory. Response: Neo.Trajectory.
Timeout: 25000 ms. Errors: no_ephemeris, jpl_unavailable, incomplete_ephemeris, invalid_ephemeris, unsupported_period.
Example: {"objectId":"3802084","atUtc":"2026-12-19T00:36:00Z"}

## requires neo.nasa.orbit@1
JPL heliocentric ecliptic J2000 states [km, km/s] around encounter UTC. Uniform samples from -HalfMinutes to +HalfMinutes.
Request: Neo.GetOrbit. Response: Neo.Orbit.
Timeout: 25000 ms. Errors: no_ephemeris, jpl_unavailable, incomplete_ephemeris, invalid_ephemeris, unsupported_period.
Example: {"objectId":"3802084","atUtc":"2026-12-19T00:36:00Z"}

## requires neo.catalog.refresh-approaches@1
Replace complete UTC days from NASA, 1–7 inclusive. Do not retry on unknown outcome.
Request: Neo.RefreshApproaches. Response: System.Int64.
Timeout: 25000 ms. Errors: invalid_range, invalid_feed, nasa_rate_limit, nasa_unavailable, retry_later, storage_unavailable.
Example: {"from":"2026-12-17","to":"2026-12-23"}

## subscribes neo.catalog.approaches-changed@1
After commit, reload affected days. Delivery can repeat. Deduplicate by revision.
Request: Neo.ApproachesChanged. Response: none.
Timeout: 25000 ms. Errors: invalid_range, invalid_feed, nasa_rate_limit, nasa_unavailable, retry_later, storage_unavailable.
Example: {"from":"2026-12-17","to":"2026-12-23","revision":1}

