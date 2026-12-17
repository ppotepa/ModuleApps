# NEO Watch

Explore a week of near-Earth asteroid encounters. Select a close approach, follow the asteroid around the Sun, then switch to an Earth-centered view and replay the flyby alongside the Moon.

NEO Watch is also a **.NET 10 modular monolith** built for developers and coding agents. Five modules expose versioned contracts and ship in one release.

[Quick start](#quick-start) · [Git and NuGet](#repository-boundaries) · [Runtime](#runtime-architecture) · [Module guide](#working-on-one-module) · [Deployment](#deployment) · [Tests](#tests)

[![NEO Watch displaying the orbit of 2018 FQ4 and a week of asteroid encounters](docs/images/neo-watch.png)](docs/images/neo-watch.png)

## Quick start

Install the .NET 10 SDK and run this command from the repository root. The compiled browser application is included.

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

**Today** this repository contains the [host](hosts/AppHost/), [platform](platform/) and [five apps](modules/) in one checkout. Local .NET project references connect them. There are no Git submodules or separately published ModuleApps packages.

**Proposed layout** gives each app and shared library its own Git repository. The product repository selects the versions that ship together. Each component can use a NuGet package pinned to a version or a Git submodule pinned to a commit.

[![Proposed ModuleApps Git layout with a product repository, shared libraries, host runtime and five independently versioned apps assembled into one release](docs/images/repositories.svg)](docs/images/repositories.svg)

[Open the repository diagram](docs/images/repositories.svg)

| Owner | What changes here | How the product consumes it |
| --- | --- | --- |
| Product repository | AppHost, version selection, integration tests and deployment | Restore packages, check out pinned source, test and publish one release |
| Shared libraries | Abstractions defines interfaces. SDK provides handler and pipeline helpers. Contracts defines the messages apps exchange. | Each app builds against the public APIs it needs. |
| Runtime library | Core implements routing, module composition and health supervision. | AppHost uses Hosting to compose the product through Core. |
| Individual app | Feature logic, private dependencies, tests and a public manifest | AppHost loads the selected implementation. Other apps use its message contracts. |

For example, the product could restore Core, SDK, Abstractions and Contracts from NuGet and check out Catalog as a Git submodule for active development. A freshness policy change would advance only the Catalog commit in the product repository. A breaking change to the response schema would also need a new Contracts version and a migration plan for callers.

The [build rules](modules/Directory.Build.targets) already reject direct project references from one app to another or from an app to Core or Hosting (`MOD002`). The [host manifest](hosts/AppHost/application.json) checks expected module versions at startup. Git and NuGet would select the actual source and binaries at build time.

### Runtime architecture

Repository boundaries and process boundaries are separate decisions. By default all five apps run inside AppHost, each with its own dependency injection container. Only NasaGateway can currently move to a separate process through [optional IPC](#optional-process-isolation).

[![All five modules in AppHost, the shared platform, SQLite, browser, NASA APIs and optional gateway worker](docs/images/architecture.svg)](docs/images/architecture.svg)

[Open the full-size diagram](docs/images/architecture.svg)

### From a date selection to a flyby

1. **Read locally.** Dashboard serves the browser and exposes `GET /api/approaches`. Catalog owns SQLite. Previously saved days remain available during NASA outages.
2. **Fill gaps.** The browser calls `POST /api/ensure` for the selected week. Synchronization checks the current seven-day window on readiness and every 15 minutes thereafter. Both use the same Catalog operation. `--Prefetch=false` disables the background job only.
3. **Import missing or stale days.** Catalog serializes imports within the process. Days from yesterday UTC onward expire after six hours. Earlier days expire after 30 days. NasaGateway fetches consecutive days together from [NASA NeoWs](https://api.nasa.gov/) and validates completeness. **Refresh** requests all seven days again, subject to rate limits.
4. **Notify after commit.** Catalog saves each contiguous range in its own transaction and publishes `ApproachesChanged`. Dashboard sends a transient server-sent event over `/api/events`. Browsers reload the affected data.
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

**Scaling the team and the runtime.** Teams can work on different modules independently. For a workload that fits on one machine, a single host can reduce infrastructure and operational costs compared with five microservices. Independent horizontal scaling takes additional work. The import lock and event delivery are process-local, and SQLite has a single writer. A heavily loaded module may eventually justify its own service.

Smaller context can reduce repeated searches and token usage. To measure the effect, run the same change with and without the module guide and compare files opened, input tokens, elapsed time and passing tests. This project has no measured speedup or cost benchmark.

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

### Registering an app

[Program.cs](hosts/AppHost/Program.cs) selects the apps for a release with `ModuleApp.CreateBuilder(args)`. The host supplies configuration and chooses the gateway transport. Each app declares its own dependencies once in `IAppModule.Register`.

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
            .AddReadinessCheck<Storage>("catalog.storage");

        builder.Services.AddSingleton(sp => new Store(path, source, sp.GetRequiredService<TimeProvider>()));
        builder.Services.AddSingleton<Importer>();
        builder.Services.AddSingleton(typeof(IPipelineBehavior<,>), typeof(StorageBoundary<,>));
    }
}
```

`Messages` defines the public operations. `Health` declares the checks that gate startup and readiness. `Services` belongs to the module alone. The framework generates the public manifest from these registrations and validates the release before serving requests.

See the [module author guide](MODULE-API.md) for a working subscriber, the registration rules and test helpers.

### Shared platform

- [Hosting](platform/Hosting/ModuleAppBuilder.cs) builds the web host, attaches module endpoints and background services, and exposes diagnostics.

- [Abstractions](platform/Abstractions/Api.cs) defines `IAppModule`, typed requests and events. Callers use `IClient<Q, T>` and providers implement `IHandler<Q, T>`. Publishers and subscribers share an event type.
- [Contracts](platform/Contracts/) defines messages. The build checks [released schemas](platform/Contracts/released.json). Introduce a new version for breaking changes and preserve existing consumers.
- [SDK](platform/SDK/Module.cs) provides handler and pipeline helpers. [Core](platform/Core/Composition.cs) composes modules, checks declarations and connects callers to handlers. The [host manifest](hosts/AppHost/application.json) pins expected module versions.
- The [boundary analyzer](platform/Analyzers/BoundaryAnalyzer.cs) checks module dependencies at build time. [Testing](platform/Testing/ModuleTest.cs) supports isolated module tests.

## Deployment

```powershell
dotnet publish hosts/AppHost -c Release -o publish
.\publish\AppHost.exe --urls=http://127.0.0.1:5081 --DataDir=./data
```

Copy the entire output directory, including `application.json` and `runtimes`. The target needs ASP.NET Core Runtime 10. Relative data paths resolve from the working directory. Keep data outside the release directory and run **one host per data directory**. Press Ctrl+C to stop.

**Keep the host on loopback.** Operator endpoints have no authentication. Avoid exposing the application through a public interface or reverse proxy.

### Startup and diagnostics

Missing modules, mismatched versions or invalid dependency registrations fail before the port opens. Once listening, the host gates application traffic until required checks pass. It checks SQLite every five seconds with a two-second timeout. Results older than 15 seconds lose readiness. The host exits after roughly 60 seconds of failed initial checks. After a successful startup, readiness can recover automatically.

| Local endpoint | What to check |
| --- | --- |
| [`/livez`](http://127.0.0.1:5081/livez) | Is the supervision loop running? |
| [`/startupz`](http://127.0.0.1:5081/startupz) | Did the first complete startup succeed? |
| [`/readyz`](http://127.0.0.1:5081/readyz) · [`/healthz`](http://127.0.0.1:5081/healthz) | Can the application serve traffic? HTTP 200 or 503. |
| [`/healthz/modules`](http://127.0.0.1:5081/healthz/modules) | Which modules and checks are healthy? |

### Optional process isolation

Append `--IsolateGateway=true` to run NasaGateway in a supervised worker from the same release. Only `FetchEarthApproaches` crosses local named pipes. The host checks contract identity and Contracts assembly version. Requests carry IDs and have an 8 MiB limit. A disconnect blocks new work until readiness returns. Interrupted requests are never automatically replayed. Events remain local and transient.

## Tests

On Windows, install PowerShell 7, the .NET 10 SDK, Python 3 and Node.js 22.16+ with npm. From the repository root, run the verification suite.

```powershell
pwsh -File tests/Verify.ps1 -Build .test-release
```

This builds the solution, checks contracts and module boundaries, exports manifests, generates TypeScript types, bundles the UI, publishes the host and tests SQLite and both transport modes. Add `-Live` to exercise external APIs using your NASA quota.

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
