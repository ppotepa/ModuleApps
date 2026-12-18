# Local measurements

## Stockroom request latency

The [test harness](../tests/Stockroom.py) starts each placement separately, waits for readiness, checks a missing SKU, verifies the same 413 response for oversized requests and replies, and warms up with ten successful requests. It then measures 200 sequential HTTP requests over one loopback connection, validating the response every time. Each request includes the Counter endpoint, the Warehouse query, JSON serialization and the HTTP response. Two workers also exercise the HTTP bridge.

```powershell
dotnet publish samples/Stockroom/Stockroom -c Release -o .test-stockroom
python tests/Stockroom.py .test-stockroom --samples 200 --clients 64 --report .test-stockroom/latency.json
```

Windows x64, .NET SDK 10.0.403, Release build. One local run gave these results.

| Placement | Processes | Median | p95 |
|---|---:|---:|---:|
| Counter and Warehouse inside the host | 1 | 0.374 ms | 0.446 ms |
| Warehouse in its own ModuleHost | 2 | 0.914 ms | 1.195 ms |
| Counter and Warehouse in separate workers | 3 | 1.683 ms | 3.091 ms |

Each extra process added latency in this run. Choose isolation for failure containment or resource ownership. Measure the actual workload before choosing a placement. This small, single-client experiment excludes NASA traffic and SQLite. It cannot establish throughput, multi-host scalability or a service-level objective.

## Concurrent load and failure recovery

After each sequential phase, 64 clients started together and each issued 20 alternating lookups for known and missing items. All 3,840 responses matched the expected SKU and quantity. The observed client-side rates were 5,621, 5,654 and 5,254 requests per second respectively. These short bursts include the Python client, connection setup and scheduling. They do not measure sustained capacity. Rates vary between runs.

The [headless runtime tests](../tests/Runtime/) saturate 32 active slots plus 256 waiting calls and reject the next request. Separate checks force an uncooperative handler past its deadline and cancel a subscriber. Both must hold the only available slot through 100 further attempts and allow new work after completing. [NEO Watch smoke tests](../samples/NeoWatch/tests/Smoke.ps1) exercise worker termination, degraded availability and recovery.

## Fixed replica counts

Run [Soak.py](../tests/Soak.py) after publishing Stockroom as above. It fixes the replica count, disables automatic scaling, and validates every lookup of A12 through the host. One local Windows Release run used eight concurrent Python clients with a new HTTP connection per request. Each placement started fresh. Timing includes initial requests after readiness.

```powershell
foreach ($n in 1,2,4) {
    python tests/Soak.py .test-stockroom --clients 8 --seconds 12 --replicas $n
}
```

| Warehouse replicas | Successes | Errors | Requests/s | p95 upper bound | Peak sampled RSS | CPU seconds |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 29,737 | 0 | 2,447.8 | 6 ms | 166.6 MiB | 27.27 |
| 2 | 31,484 | 0 | 2,593.4 | 5 ms | 246.1 MiB | 34.75 |
| 4 | 30,920 | 0 | 2,545.5 | 6 ms | 401.9 MiB | 40.53 |

CPU and working set include AppHost and the sampled workers. Summed working sets may count shared pages multiple times. Worker counters arrive by heartbeat. The load generator and operating system also affect throughput. Two replicas delivered about 6% more requests per second than one in this run. Four cost more memory and CPU with no further gain. This small lookup and a single run cannot predict scaling for CPU-heavy handlers or establish statistical significance.

For a separate 24-hour stability run, use `python tests/Soak.py .test-stockroom --seconds 86400 --clients 8 --replicas 2`. Monitor the machine and collect telemetry during the run. The table covers short tests only.

## Context size

```powershell
python tools/ModuleApps.Cli/moduleapps.py context-benchmark Catalog --feature EnsureCoverage
```

The [context generator](../tools/ModuleApps.Cli/context.py) counts source files under the product directories listed in the [CLI guide](cli.md). It compares their character count with the generated feature packet, including its headings, manifest, schemas and relevant tests. Results change with the checkout.

In the measured checkout, `Catalog / EnsureCoverage` selected **18 files and 26,429 characters** from a baseline of 94 files and 191,320 characters. The packet used **13.81%** of the baseline character count. This deliberately broad baseline includes unrelated modules. It does not represent the context a developer would normally supply by hand.

A smaller packet can reduce the amount of code an agent needs to read. A controlled comparison of model time, cost and patch quality would require repeated runs of the same tasks against both contexts.
