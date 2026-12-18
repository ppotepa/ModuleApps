# Local measurements

## Stockroom request latency

The [test harness](../tests/Stockroom.py) starts each placement separately, waits for readiness, checks a missing SKU, verifies the same 413 response for oversized requests and replies, and warms up with ten successful requests. It then measures 200 sequential HTTP requests over one loopback connection, validating the response every time. Each request includes the Counter endpoint, the Warehouse query, JSON serialization and the HTTP response. Two workers also exercise the HTTP bridge.

```powershell
dotnet publish samples/Stockroom/Stockroom -c Release -o .test-stockroom
python tests/Stockroom.py .test-stockroom --samples 200 --report .test-stockroom/latency.json
```

Windows x64, .NET SDK 10.0.403, Release build. One local run gave these results.

| Placement | Processes | Median | p95 |
|---|---:|---:|---:|
| Counter and Warehouse inside the host | 1 | 0.290 ms | 0.417 ms |
| Warehouse in its own ModuleHost | 2 | 1.172 ms | 1.894 ms |
| Counter and Warehouse in separate workers | 3 | 1.356 ms | 3.724 ms |

Each extra process added latency in this run. Choose isolation for failure containment or resource ownership. Measure the actual workload before choosing a placement. This small, single-client experiment excludes NASA traffic and SQLite. It cannot establish throughput, multi-host scalability or a service-level objective.

## Context size

```powershell
python tools/ModuleApps.Cli/moduleapps.py context-benchmark Catalog --feature EnsureCoverage
```

The [context generator](../tools/ModuleApps.Cli/context.py) counts source files under the five roots listed in the [CLI guide](cli.md). It compares their character count with the generated feature packet, including its headings, manifest, schemas and relevant tests. Results change with the checkout.

In the measured checkout, `Catalog / EnsureCoverage` selected **18 files and 25,971 characters** from a baseline of 153 files and 316,373 characters. The packet used **8.21%** of the baseline character count. This deliberately broad baseline includes unrelated modules. It does not represent the context a developer would normally supply by hand.

A smaller packet can reduce the amount of code an agent needs to read. A controlled comparison of model time, cost and patch quality would require repeated runs of the same tasks against both contexts.
