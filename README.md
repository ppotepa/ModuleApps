# ModuleApps

Build .NET 10 applications from modules that own their contracts, declare their dependencies and ship together. Start in one process. Move individual modules into supervised workers when a failure or workload justifies isolation.

[NEO Watch](samples/NeoWatch/) · [Stockroom](samples/Stockroom/) · [Scaling and operations](docs/operations.md) · [Transport](docs/transport.md) · [CLI and MCP](docs/cli.md) · [Measurements](docs/measurements.md)

[![ModuleApps direct IPC and worker supervision](docs/images/direct-ipc.svg)](docs/images/direct-ipc.svg)

## Try it

Run one of these commands from the repository root. The [NEO Watch dashboard](http://127.0.0.1:5081/) shows synthetic asteroid encounters in demo mode. Omit `--Demo=true` to fetch live observations. [Stockroom](http://127.0.0.1:5094/stock/A12) looks up inventory with Warehouse in a separate worker.

```powershell
dotnet run --project samples/NeoWatch/hosts/AppHost -- --Demo=true --urls=http://127.0.0.1:5081
dotnet run --project samples/Stockroom/Stockroom -- --Isolate=stock.warehouse --urls=http://127.0.0.1:5094
```

Use `--Isolate=*` for one process per module. Open `/healthz/modules` on loopback for checks and process IDs or `/healthz/flows` for traffic. Workers run under the host account and share its trust boundary. The built-in IPC transport connects processes on one machine.

## Run two Warehouse replicas

```powershell
$deployment = (Resolve-Path samples/Stockroom/deployment.json).Path
dotnet run --project samples/Stockroom/Stockroom -- --Deployment=$deployment --urls=http://127.0.0.1:5094
```

Open the [operations dashboard](http://127.0.0.1:5094/healthz/dashboard) and request [SKU A12](http://127.0.0.1:5094/stock/A12). Counter sends one typed query to a healthy Warehouse instance. Both workers share the same public contract. Their counters and PIDs are independent. The [operations guide](docs/operations.md) covers placement, manual scaling, failure handling, telemetry and local rollback.

## Framework

| Project | Responsibility |
|---|---|
| [Abstractions](platform/Abstractions/) and [SDK](platform/SDK/) | Typed messages, registration, handlers and pipeline hooks |
| [Core](platform/Core/) | Composition, private DI containers, operation routing, deadlines and admission |
| [Transport.InProcess](platform/Transport.InProcess/) and [Transport.IPC](platform/Transport.IPC/) | Local delivery and direct HTTP/2 over named pipes or Unix sockets |
| [AspNetCore](platform/AspNetCore/) and [Hosting](platform/Hosting/) | HTTP endpoints, health, worker supervision and orchestration |
| [Automation](platform/Automation/) | SQLite schedules, typed jobs and compensating workflows |
| [Diagnostics](platform/Diagnostics/) | Optional OpenTelemetry export for the host and workers |
| [ModuleHost](platform/ModuleHost/) | Product-independent worker entry point |
| [Testing](platform/Testing/) and [Analyzers](platform/Analyzers/) | Module fixtures and compile-time boundary checks |

The [NEO Watch guide](samples/NeoWatch/README.md) explains the Git and NuGet layout, public contracts, registration API and deployment. [Catalog delivery](docs/outbox.md) demonstrates asynchronous notifications with per-recipient acknowledgements in SQLite.

## Build and package

```powershell
dotnet build ModuleApps.slnx -c Release
pwsh -File tools/Pack.ps1
python tests/Packages.py
```

Build just the framework with `dotnet build platform/ModuleApps.slnx -c Release`. The [shared version](platform/Directory.Build.props) defaults to `0.4.0`. Pack writes twelve NuGet packages to `artifacts/packages`. Use `-Version 0.4.0-preview.1` for an explicit build version. Publish packages only after reviewing the release. Reference `ModuleApps.SDK` in modules, `ModuleApps.Core` for headless composition, and `ModuleApps.Hosting` plus `ModuleApps.ModuleHost` in a supervised web application. HTTP modules reference `ModuleApps.AspNetCore`. Use the same version throughout the product. Portable workers require the .NET runtime and a discoverable `dotnet` executable.

## Work on one feature

A module can register a feature with `builder.Features.Add<LookupFeature>()`. Each feature declares its operations once. The host exports them in the module manifest, and the CLI uses that list to select the relevant schemas. By default features share their module's process and service container. A deployment can place an independent feature in its own worker pool or route it to a remote host.

```powershell
python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom inspect Warehouse/lookup
python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom context Warehouse/lookup
python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom test Warehouse/lookup
```

See the [registration and testing guide](docs/features.md) and [Stockroom feature](samples/Stockroom/Warehouse/Features/Lookup/LookupFeature.cs).

## Feature execution

Use [feature placement and flags](docs/features.md#placement-and-flags) to run two isolated Lookup workers. The [remote example](docs/features.md#remote-execution) describes authenticated host-to-host requests. Add [Automation](docs/automation.md) for scheduled operations, durable jobs and workflows with compensation.

## Work on one module

```powershell
python tools/ModuleApps.Cli/moduleapps.py context Catalog --feature EnsureCoverage
python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom graph
python tools/ModuleApps.Cli/moduleapps.py validate
```

Each product supplies its own [workspace configuration](docs/cli.md). Generated manifests, schemas and focused tests give a coding agent a starting point for a change. See the [context measurement](docs/measurements.md) for what the size comparison covers.

## Verify

Run `pwsh -File tests/Verify.ps1` on Windows with PowerShell 7, .NET 10 SDK, Python 3.10+ and Node.js 22.16+ with npm. The suite restores dependencies, builds both products, tests local packages in a separate workspace, runs load tests, and checks restart, SQLite recovery and delivery under failure. Set `-Clients 100` to change concurrency. Use `-Live` to include NASA and JPL checks.
