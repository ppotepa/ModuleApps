# neo.ephemeris 1.0.0

Use only these public operations. See ../contracts for JSON examples, schemas and errors.

- handles [neo.nasa.track@2](../contracts/neo.nasa.track/v2.json) Geocentric J2000 ecliptic XYZ. Uniform 30 minute samples. MoonOrbit covers +/-14 days.
- handles [neo.nasa.orbit@2](../contracts/neo.nasa.orbit/v2.json) Heliocentric J2000 ecliptic XYZ. Uniform samples from epochUtc minus halfMinutes to epochUtc plus halfMinutes.
- handles [neo.nasa.track@1](../contracts/neo.nasa.track/v1.json) Geocentric JPL vectors in km, every 30 minutes from 24 h before to 24 h after encounter UTC.
- handles [neo.nasa.orbit@1](../contracts/neo.nasa.orbit/v1.json) JPL heliocentric ecliptic J2000 states [km, km/s] around encounter UTC. Uniform samples from -HalfMinutes to +HalfMinutes.
- requires [neo.nasa.orbit@2](../contracts/neo.nasa.orbit/v2.json) Heliocentric J2000 ecliptic XYZ. Uniform samples from epochUtc minus halfMinutes to epochUtc plus halfMinutes.
- requires [neo.nasa.track@2](../contracts/neo.nasa.track/v2.json) Geocentric J2000 ecliptic XYZ. Uniform 30 minute samples. MoonOrbit covers +/-14 days.
