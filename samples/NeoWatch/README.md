# NEO Watch

Explore a week of near-Earth asteroid encounters. Select a close approach, follow the asteroid around the Sun, then switch to an Earth-centered view and replay the flyby alongside the Moon.

NEO Watch is also a **.NET 10 modular monolith** built for developers and coding agents. Five modules expose versioned contracts and ship in one release.

[Quick start](#quick-start) · [Git and NuGet](#repository-boundaries) · [Runtime](#runtime-architecture) · [Module guide](#working-on-one-module) · [Deployment](#deployment) · [Tests](#tests)

[![NEO Watch displaying the orbit of 2018 FQ4 and a week of asteroid encounters](../../docs/images/neo-watch.png)](../../docs/images/neo-watch.png)

## Quick start

Install the .NET 10 SDK and run this command from `samples/NeoWatch`. The compiled browser application is included.

```powershell
dotnet run --project hosts/AppHost -- --urls=http://127.0.0.1:5081 --DataDir=./data
```

Open [NEO Watch](http://127.0.0.1:5081) in a browser with WebGL 2. Choose a start date and select an encounter from the list or chart. All times are UTC. One lunar distance (LD) is approximately 384,400 km.

- Choose **3D orbits** to see Earth and the asteroid in motion around the Sun. Drag to rotate, right-drag to pan and scroll to zoom.
- Switch to **Flyby ±24 h** and scrub through the encounter. Choose **Earth and Moon** to compare the flyby with the Moon's path.
- Press **Space** to pause or resume, arrow keys to step through time and **Home** to return to closest approach. Click outside form controls first.

The default `DEMO_KEY` has a limited NASA quota. Set `NASA_API_KEY` in the environment before starting to use your own [NASA API key](https://api.nasa.gov/). Append `--Demo=true` for an offline tour with a separate database of synthetic encounters and no 3D trajectories.

## Architecture

### Repository boundaries

**Today** this repository contains the [host](hosts/AppHost/), [platform](../../platform/) and [five apps](modules/) in one checkout. Local .NET project references connect them. There are no Git submodules or separately published ModuleApps packages.

**Proposed layout** gives each app and shared library its own Git repository. The product repository selects the versions that ship together. Each component can use a NuGet package pinned to a version or a Git submodule pinned to a commit.

[![Proposed ModuleApps Git layout with a product repository, shared libraries, host runtime and five independently versioned apps assembled into one release](../../docs/images/repositories.svg)](../../docs/images/repositories.svg)

[Open the repository diagram](../../docs/images/repositories.svg)

| Owner | What changes here | How the product consumes it |
| --- | --- | --- |
| Product repository | AppHost, version selection, integration tests and deployment | Restore packages, check out pinned source, test and publish one release |
| Shared libraries | Abstractions defines interfaces. SDK provides handler and pipeline helpers. Each provider owns a separate contract library. | Each app builds against the public APIs it needs. |
| Runtime library | Core implements routing, module composition and health supervision. | AppHost uses Hosting to compose the product through Core. |
| Individual app | Feature logic, private dependencies, tests and a public manifest | AppHost loads the selected implementation. Other apps use its message contracts. |

For example, the product could restore Core, SDK, Abstractions and the contract libraries from NuGet and check out Catalog as a Git submodule for active development. A freshness policy change would advance only the Catalog commit in the product repository. A breaking change to the response schema would also need a new Catalog.Contracts version and a migration plan for callers.

The [build rules](modules/Directory.Build.targets) already reject direct project references from one app to another or from an app to Core or Hosting (`MOD002`). The [host manifest](hosts/AppHost/application.json) checks expected module versions at startup. Git and NuGet would select the actual source and binaries at build time.

### Runtime architecture

Repository boundaries and process boundaries are separate decisions. By default all five apps run inside AppHost, each with its own dependency injection container. Any of the five apps can run in its own supervised process using [direct IPC](#optional-process-isolation).

[![All five modules in AppHost, the shared platform, SQLite, browser, NASA APIs and optional direct IPC](../../docs/images/architecture.svg)](../../docs/images/architecture.svg)

[Open the full-size diagram](../../docs/images/architecture.svg)

### From a date selection to a flyby

1. **Read locally.** Dashboard serves the browser and exposes `GET /api/approaches`. Catalog owns SQLite. Previously saved days remain available during NASA outages.
2. **Fill gaps.** The browser calls `POST /api/ensure` for the selected week. Synchronization checks the current seven-day window on readiness and every 15 minutes thereafter. Both use the same Catalog operation. `--Prefetch=false` disables the background job only.
3. **Import missing or stale days.** Catalog serializes imports within the process. Days from yesterday UTC onward expire after six hours. Earlier days expire after 30 days. NasaGateway fetches consecutive days together from [NASA NeoWs](https://api.nasa.gov/) and validates completeness. **Refresh** requests all seven days again, subject to rate limits.
4. **Notify after commit.** Catalog commits each range and an `ApproachesChanged` outbox entry in one SQLite transaction. After releasing the import lock, it signals a background worker and returns without waiting for subscribers. Dashboard sends a transient server-sent event over `/api/events`. Browsers reload the affected data.
5. **Load the selected trajectory.** Dashboard exposes `/api/trajectory` and `/api/encounter`. Ephemeris retrieves [JPL Horizons](https://ssd-api.jpl.nasa.gov/doc/horizons.html) vectors and caches results in memory for up to six hours. If vectors are unavailable, the catalog still works.

<details>
<summary>How the viewer reconstructs motion</summary>

The orbit view uses 721 heliocentric samples per body in the J2000 ecliptic frame. The interval is centered on the encounter and spans one year or one asteroid period, whichever is longer, up to 100 years. Hermite interpolation uses both position and velocity. The dashed curve projects the orbit onto the ecliptic.

The Earth-centered view interpolates linearly between samples 30 minutes apart. It uses 97 asteroid positions over 48 hours and 1,345 lunar positions over 28 days. Spatial distances are linear. Body markers are enlarged for visibility. Interpolated distances can differ from the NeoWs catalog minimum. Use the short window to inspect the flyby.

</details>

## Why these boundaries

A small change in a large repository can send a coding agent through unrelated projects to discover who owns a rule, which callers depend on it and how to test it. Each NEO Watch module publishes a map of those relationships. Developers can give an agent one feature, its contracts and focused tests as the starting context.

| Decision | Practical benefit | Trade-off |
| --- | --- | --- |
| Public manifests | Jump from an operation to its owner, schema, examples and errors. | Contract changes require compatibility checks. |
| Separate projects and dependency containers | Test handlers with controlled dependencies. Keep implementation details local. | Modules share process permissions and resources. |
| In-process calls | Avoid network hops, a message broker and separate service deployments for local operations. | A process failure can affect every module. |
| One release and readiness gate | Test a known combination of versions and deploy one directory. | All modules roll out together. |

**Scaling the team and the runtime.** Teams can work on different modules independently. For a workload that fits on one machine, a single host can reduce infrastructure and operational costs compared with five microservices. Independent horizontal scaling takes additional work. The import lock belongs to one Catalog instance, browser notifications are transient and SQLite has a single writer. A heavily loaded module may eventually justify its own service.

Smaller context can reduce repeated searches and token usage. To measure the effect, run the same change with and without the module guide and compare files opened, input tokens, elapsed time and passing tests. The [CLI](../../docs/cli.md) measures context size. LLM speed and cost savings depend on the task and model.

## Working on one module

Start at the [public index](public/index.json). Each context page lists the operations the module handles, calls, publishes or subscribes to. Follow an operation to its versioned JSON schema.

| Module guide | Implementation | Owns |
| --- | --- | --- |
| [Catalog](public/neo.catalog/CONTEXT.md) | [Register](modules/Catalog/CatalogModule.cs) | Coverage rules, SQLite, transactions and events |
| [Synchronization](public/neo.synchronization/CONTEXT.md) | [Register](modules/Synchronization/SynchronizationModule.cs) | Startup and periodic imports |
| [NasaGateway](public/neo.nasa-gateway/CONTEXT.md) | [Register](modules/NasaGateway/GatewayModule.cs) | NeoWs requests, validation and rate limits |
| [Ephemeris](public/neo.ephemeris/CONTEXT.md) | [Register](modules/Ephemeris/EphemerisModule.cs) | Horizons vectors, caching and legacy operations |
| [Dashboard](public/neo.dashboard/CONTEXT.md) | [Register](modules/Dashboard/DashboardModule.cs) | HTTP, live updates, TypeScript and Three.js |

**Example change — adjust the freshness window.** Read the [EnsureCoverage contract](public/contracts/neo.catalog.ensure-coverage/v1.json), open [CoveragePolicy](modules/Catalog/Features/EnsureCoverage/CoveragePolicy.cs), check how [Importer](modules/Catalog/Features/EnsureCoverage/Importer.cs) groups days and update the [module tests](tests/ModuleTests/Program.cs). The scheduler still asks for coverage on the same cadence. The gateway still receives date ranges.

### Contract ownership

| Contract library | Public surface | Direct consumers |
| --- | --- | --- |
| [Catalog.Contracts](contracts/Catalog/) | Read, refresh, coverage and revision events | Catalog, Dashboard, Synchronization |
| [NasaGateway.Contracts](contracts/NasaGateway/) | Fetch encounters from NASA | NasaGateway, Catalog |
| [Ephemeris.Contracts](contracts/Ephemeris/) | Orbit and flyby queries | Ephemeris, Dashboard |
| [Observations.Contracts](contracts/Observations/) | Shared observation DTO and date range rules | Catalog.Contracts and NasaGateway.Contracts |

Dashboard and Synchronization only consume operations. They need no empty contract libraries. The [release inventory](public/release.json) lists module versions, required flags and contract assembly versions. AppHost validates module versions against the release manifest and checks released message schemas at build time.

### Registering an app

[Program.cs](hosts/AppHost/Program.cs) selects the apps for a release with `ModuleApp.CreateBuilder(args)`. The host supplies configuration and selects module placement. See the [transport guide](../../docs/transport.md) for dispatch rules and custom routes. Each app declares its own dependencies once in `IAppModule.Register`.

```csharp
public sealed class CatalogModule(string path, string source) : IAppModule
{
    public void Register(IModuleBuilder builder)
    {
        builder.WithIdentity("neo.catalog", "1.1.0");

        builder.Messages
            .Handle<GetApproaches, ApproachesResult, Read>()
            .Handle<RefreshApproaches, long, Refresh>()
            .Handle<EnsureCoverage, long, Ensure>()
            .Require<FetchEarthApproaches>()
            .Publish<ApproachesChanged>();

        builder.Health
            .AddStartupCheck<Schema>("catalog.schema")
            .AddReadinessCheck<Storage>("catalog.storage")
            .AddReadinessCheck<OutboxHealth>("catalog.outbox");

        builder.Services.AddSingleton(sp => new Store(path, source, sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<IRecipientPublisher<ApproachesChanged>>()));
        builder.Services.AddSingleton<Outbox>();
        builder.Services.AddHostedService<OutboxWorker>();
        builder.Services.AddSingleton<Importer>();
        builder.Services.AddSingleton(typeof(IPipelineBehavior<,>), typeof(StorageBoundary<,>));
    }
}
```

`Messages` defines the public operations. `Health` declares the checks that gate startup and readiness. `Services` belongs to the module alone. The framework generates the public manifest from these registrations and validates the release before serving requests.

See the [module author guide](MODULE-API.md) for a working subscriber, the registration rules and test helpers.

### Framework and tooling

Build [ModuleApps.slnx](../../platform/ModuleApps.slnx) independently. [Stockroom](../Stockroom/) uses the same framework for an inventory lookup with two modules, a separate manifest and no NEO assemblies. The acceptance test runs Warehouse from a directory that omits both Stockroom and Counter.

```powershell
dotnet build ../../platform/ModuleApps.slnx -c Release
python ../../tools/ModuleApps.Cli/moduleapps.py validate
python ../../tools/ModuleApps.Cli/moduleapps.py context Catalog --feature EnsureCoverage
python ../../tools/ModuleApps.Cli/moduleapps.py graph --format mermaid
```

See the [CLI guide](../../docs/cli.md) for scaffolding, impact analysis and read-only MCP tools. See [measurements](../../docs/measurements.md) for the local latency and context experiments.

### Shared platform

- [Hosting](../../platform/Hosting/ModuleAppBuilder.cs) builds the web host, attaches module endpoints and background services, and exposes diagnostics.

- [Abstractions](../../platform/Abstractions/Api.cs) defines `IAppModule`, typed requests and events. Callers use `IClient<Q, T>` and providers implement `IHandler<Q, T>`. Publishers and subscribers share an event type.
- [Contract projects](contracts/) define messages. The build checks [released schemas](contracts/released.json). Introduce a new version for breaking changes and preserve existing consumers.
- [SDK](../../platform/SDK/Module.cs) provides handler and pipeline helpers. [Core](../../platform/Core/Composition.cs) composes modules, checks declarations and connects callers to handlers. The [host manifest](hosts/AppHost/application.json) pins expected module versions.
- The [boundary analyzer](../../platform/Analyzers/BoundaryAnalyzer.cs) checks module dependencies at build time. [Testing](../../platform/Testing/ModuleTest.cs) supports isolated module tests.

## Deployment

```powershell
dotnet publish hosts/AppHost -c Release -o publish
.\publish\AppHost.exe --urls=http://127.0.0.1:5081 --DataDir=./data
```

Copy the entire output directory, including `application.json` and `runtimes`. The target needs ASP.NET Core Runtime 10. Relative data paths resolve from the working directory. Keep data outside the release directory and run **one host per data directory**. Press Ctrl+C to stop.

**Keep the host on loopback.** Operator endpoints have no authentication. Avoid exposing the application through a public interface or reverse proxy.

### Startup and diagnostics

The default is `.Required()`. [Program.cs](hosts/AppHost/Program.cs) marks Ephemeris and Synchronization as `.Optional()`. Losing an isolated Ephemeris process leaves the catalog available. Losing Catalog blocks the application. An optional module is still part of the release and must pass build and composition checks. Modules in the same process share its fate.

The [request graph](../../platform/Core/RequestGraph.cs) rejects cycles between modules during the AppHost build and startup (`MOD004`). Event links are separate. A local adapter can call another operation in the same module. Dispatch rejects recursive operations and limits call chains to 16 operations by default (`--MaxCallDepth=1` through `128`). Nested calls inherit the earliest deadline, including across IPC.


Missing modules, mismatched versions or invalid dependency registrations fail before the port opens. Once listening, the host gates application traffic until required checks pass. It checks SQLite every five seconds with a two-second timeout. Results older than 15 seconds lose readiness. The host exits after roughly 60 seconds of failed initial checks. After a successful startup, readiness can recover automatically.

| Local endpoint | What to check |
| --- | --- |
| [`/livez`](http://127.0.0.1:5081/livez) | Is the supervision loop running? |
| [`/startupz`](http://127.0.0.1:5081/startupz) | Did the first complete startup succeed? |
| [`/readyz`](http://127.0.0.1:5081/readyz) · [`/healthz`](http://127.0.0.1:5081/healthz) | Can the application serve traffic? HTTP 200 or 503. |
| [`/healthz/modules`](http://127.0.0.1:5081/healthz/modules) | Check readiness, process IDs, delivery counts and the last trace ID per operation. |
| [`/healthz/flows`](http://127.0.0.1:5081/healthz/flows) | See observed sender, receiver, transport and volume. The page refreshes every five seconds. |

HTTP responses include `X-Correlation-ID`. Dispatch emits .NET activities through `AppModules` and carries correlation IDs over IPC. The flow view counts deliveries, including retries, for the current receiver process.

### Recovery after an interrupted import

The [Catalog outbox](../../docs/outbox.md) tracks acknowledgements per subscriber. Each recipient has an independent retry budget. Inspect `catalog.outbox` under `/healthz/modules` for pending deliveries and dead letters. Dashboard deduplicates by revision, and browsers reload current state after reconnecting. Back up the data directory before upgrading to schema version 3.

Catalog owns the only business write in this workflow. The gateway performs a read and Dashboard can rebuild from a snapshot. There is no distributed transaction. A future module that performs an external write needs its own idempotency key and domain-specific compensation for partial failure.

### Optional process isolation

Use `--Isolate` to choose which modules run in their own processes. The following example runs the browser UI, Catalog and NasaGateway separately. Ephemeris and Synchronization stay in the host.

```powershell
dotnet run --project hosts/AppHost -- --urls=http://127.0.0.1:5081 --DataDir=./data --Isolate=neo.dashboard,neo.catalog,neo.nasa-gateway
```

| Setting | Process layout |
| --- | --- |
| Omit `--Isolate` | All five modules run in the host. Calls stay in memory. |
| `--Isolate=neo.catalog,neo.nasa-gateway` | Two workers plus the host. Catalog calls NasaGateway directly. |
| `--Isolate=neo.synchronization+neo.ephemeris,neo.nasa-gateway` | One worker shares two optional modules. A second worker runs the gateway. |
| `--Isolate=*` | Five workers plus the host. Each module has a separate process. |
| `--IsolateGateway=true` | Compatibility switch for isolating NasaGateway. |

[![Direct request and event paths for three supervised workers](../../docs/images/direct-ipc.svg)](../../docs/images/direct-ipc.svg)

**Discovery.** AppHost validates the release and sends each [ModuleHost](../../platform/ModuleHost/) a plan over redirected stdin. A worker loads its implementations and the contracts it uses. Remote registrations contain route metadata. The [address book](../../platform/Hosting/Ipc/PeerNetwork.cs) derives private endpoints from a launch ID and sorted group names. Workers verify local module and contract assembly identities. Each peer checks the release fingerprint on IPC requests. Restart the release to change placement.

**Communication.** A typed client resolves a local handler or sends a request directly to its owner. The publisher sends events to each subscriber's process. HTTP/2 multiplexes calls over Windows named pipes or Unix domain sockets. Internal messages are limited to 8 MiB. Clients are created on demand and reuse pooled connections. The framework never resubmits an interrupted business operation. A write might already have committed.

**Supervision.** The host monitors the workers, gates traffic and restarts failed processes. Workers stop accepting new work when their readiness lease expires and exit if the parent disappears. The host keeps the public HTTP address and proxies browser traffic when Dashboard runs separately. The current bridge supports one isolated HTTP module and the endpoints used by NEO Watch, including SSE.

Use `AddConfigured<T>(...)` for JSON-serializable constructor arguments. Use `Add<T>()` for a parameterless module. Preconstructed instances passed to `Add(instance)` are in-process only. The builder rejects incompatible placement before starting workers. The launcher passes basic system variables and the union of secrets declared with `WithSecret(name)` in that process group. AppHost still has its own environment. Use `--WorkerDirectory=...` to select a trusted worker deployment.

Default restart settings allow five retries per 120 seconds with exponential delays starting at 1.5 seconds. Configure them with `--Restart:MaxAttempts`, `--Restart:WindowSeconds` and `--Restart:InitialDelayMs`. Each process defaults to 32 concurrent root dispatches, 256 waiting and an 8 MiB payload limit. Tune `--Messaging:MaxConcurrency`, `--Messaging:QueueCapacity` and `--Messaging:MaxBytes` for the workload.

**Verify the path.** Open [module diagnostics](http://127.0.0.1:5081/healthz/modules), trigger **Refresh**, then inspect `processId`, `isolated`, `incoming` and `lastTrace`. With Catalog and NasaGateway isolated, the gateway counter `neo.catalog/neo.nasa.fetch-earth-approaches@1` identifies Catalog as the caller. Counters reset on worker restart. All processes run under the same user and share a trust boundary.

## Tests

On Windows, install PowerShell 7, the .NET 10 SDK, Python 3 and Node.js 22.16+ with npm. From `samples/NeoWatch`, run the verification suite.

```powershell
pwsh -File ../../tests/Verify.ps1 -Build .test-release
```

This builds the solution, checks contracts and module boundaries, exports manifests, generates TypeScript types, bundles the UI, publishes the host and tests SQLite, mixed placement, direct requests, cross-process events and recovery with all five modules isolated. Add `-Live` to exercise external APIs using your NASA quota.

For frontend changes, edit [Dashboard source](modules/Dashboard/src/) and rebuild the bundle before restarting the host.

```powershell
npm --prefix modules/Dashboard ci
npm --prefix modules/Dashboard run build
```

With the host running on port 5081, Chrome installed, JPL reachable and at least two objects in the current week, run the 3D browser test.

```powershell
npm --prefix tests ci
node tests/Browser.cjs
```
