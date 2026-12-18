# neo.catalog 1.1.0

Use only these public operations. See ../contracts for JSON examples, schemas and errors.

- handles [neo.catalog.get-approaches@1](../contracts/neo.catalog.get-approaches/v1.json) Local UTC dates inclusive, 1–7 days. Empty incomplete results mean missing coverage.
- handles [neo.catalog.refresh-approaches@1](../contracts/neo.catalog.refresh-approaches/v1.json) Replace complete UTC days from NASA, 1–7 inclusive. Do not retry on unknown outcome.
- handles [neo.catalog.ensure-coverage@1](../contracts/neo.catalog.ensure-coverage/v1.json) Fill missing or stale UTC days. Concurrent calls reuse committed days. Returns the current revision.
- requires [neo.nasa.fetch-earth-approaches@1](../contracts/neo.nasa.fetch-earth-approaches/v1.json) Fetch Earth encounters for 1–7 inclusive UTC days. Distance in km, speed in km/s, diameter in m.
- publishes [neo.catalog.approaches-changed@1](../contracts/neo.catalog.approaches-changed/v1.json) After commit, reload affected days. Delivery can repeat. Deduplicate by revision.
