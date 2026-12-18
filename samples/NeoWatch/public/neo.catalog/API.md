# neo.catalog API

## handles neo.catalog.get-approaches@1
Local UTC dates inclusive, 1–7 days. Empty incomplete results mean missing coverage.
Request: Neo.GetApproaches. Response: Neo.ApproachesResult.
Timeout: 3000 ms. Errors: invalid_range, storage_unavailable.
Example: {"from":"2026-12-17","to":"2026-12-23"}

## handles neo.catalog.refresh-approaches@1
Replace complete UTC days from NASA, 1–7 inclusive. Do not retry on unknown outcome.
Request: Neo.RefreshApproaches. Response: System.Int64.
Timeout: 25000 ms. Errors: invalid_range, invalid_feed, nasa_rate_limit, nasa_unavailable, retry_later, storage_unavailable.
Example: {"from":"2026-12-17","to":"2026-12-23"}

## handles neo.catalog.ensure-coverage@1
Fill missing or stale UTC days. Concurrent calls reuse committed days. Returns the current revision.
Request: Neo.EnsureCoverage. Response: System.Int64.
Timeout: 25000 ms. Errors: invalid_range, invalid_feed, nasa_rate_limit, nasa_unavailable, retry_later, storage_unavailable.
Example: {"from":"2026-12-17","to":"2026-12-23"}

## requires neo.nasa.fetch-earth-approaches@1
Fetch Earth encounters for 1–7 inclusive UTC days. Distance in km, speed in km/s, diameter in m.
Request: Neo.FetchEarthApproaches. Response: Neo.Approach[].
Timeout: 25000 ms. Errors: invalid_range, invalid_feed, nasa_rate_limit, nasa_unavailable, retry_later, storage_unavailable.
Example: {"from":"2026-12-17","to":"2026-12-23"}

## publishes neo.catalog.approaches-changed@1
After commit, reload affected days. Delivery can repeat. Deduplicate by revision.
Request: Neo.ApproachesChanged. Response: none.
Timeout: 25000 ms. Errors: invalid_range, invalid_feed, nasa_rate_limit, nasa_unavailable, retry_later, storage_unavailable.
Example: {"from":"2026-12-17","to":"2026-12-23","revision":1}

