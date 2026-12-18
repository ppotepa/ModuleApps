# neo.nasa-gateway API

## handles neo.nasa.fetch-earth-approaches@1
Fetch Earth encounters for 1–7 inclusive UTC days. Distance in km, speed in km/s, diameter in m.
Request: Neo.FetchEarthApproaches. Response: Neo.Approach[].
Timeout: 25000 ms. Errors: invalid_range, invalid_feed, nasa_rate_limit, nasa_unavailable, retry_later, storage_unavailable.
Example: {"from":"2026-12-17","to":"2026-12-23"}

