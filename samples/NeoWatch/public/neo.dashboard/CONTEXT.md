# neo.dashboard 2.0.0

Use only these public operations. See ../contracts for JSON examples, schemas and errors.

- requires [neo.catalog.get-approaches@1](../contracts/neo.catalog.get-approaches/v1.json) Local UTC dates inclusive, 1–7 days. Empty incomplete results mean missing coverage.
- requires [neo.catalog.ensure-coverage@1](../contracts/neo.catalog.ensure-coverage/v1.json) Fill missing or stale UTC days. Concurrent calls reuse committed days. Returns the current revision.
- requires [neo.nasa.track@2](../contracts/neo.nasa.track/v2.json) Geocentric J2000 ecliptic XYZ. Uniform 30 minute samples. MoonOrbit covers +/-14 days.
- requires [neo.nasa.track@1](../contracts/neo.nasa.track/v1.json) Geocentric JPL vectors in km, every 30 minutes from 24 h before to 24 h after encounter UTC.
- requires [neo.nasa.orbit@2](../contracts/neo.nasa.orbit/v2.json) Heliocentric J2000 ecliptic XYZ. Uniform samples from epochUtc minus halfMinutes to epochUtc plus halfMinutes.
- requires [neo.nasa.orbit@1](../contracts/neo.nasa.orbit/v1.json) JPL heliocentric ecliptic J2000 states [km, km/s] around encounter UTC. Uniform samples from -HalfMinutes to +HalfMinutes.
- requires [neo.catalog.refresh-approaches@1](../contracts/neo.catalog.refresh-approaches/v1.json) Replace complete UTC days from NASA, 1–7 inclusive. Do not retry on unknown outcome.
- subscribes [neo.catalog.approaches-changed@1](../contracts/neo.catalog.approaches-changed/v1.json) After commit, reload affected days. Delivery can repeat. Deduplicate by revision.
