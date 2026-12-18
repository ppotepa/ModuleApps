# neo.synchronization API

## requires neo.catalog.ensure-coverage@1
Fill missing or stale UTC days. Concurrent calls reuse committed days. Returns the current revision.
Request: Neo.EnsureCoverage. Response: System.Int64.
Timeout: 25000 ms. Errors: invalid_range, invalid_feed, nasa_rate_limit, nasa_unavailable, retry_later, storage_unavailable.
Example: {"from":"2026-12-17","to":"2026-12-23"}

