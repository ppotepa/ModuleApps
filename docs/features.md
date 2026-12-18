# Features

Use a feature to group the operations and registration code for one capability. The module owns storage, health checks and versioning. Placement can be overridden for independent features. Existing registrations through `builder.Messages` continue to work alongside features.

```csharp
public sealed class WarehouseModule : IStatelessModule
{
    public void Register(IModuleBuilder builder)
    {
        builder.WithIdentity("stock.warehouse", "1.0.0");
        builder.Features.Add<LookupFeature>();
    }
}

public sealed class LookupFeature : IFeature
{
    public void Register(IFeatureBuilder feature)
    {
        feature.WithIdentity("lookup", "Read the available quantity for a SKU.");
        feature.Messages.Handle<Lookup, Balance, FindStock>();
    }
}
```

Feature types need a public parameterless constructor. Place their code under `Features/<id>/`. The folder match ignores case. IDs start with an ASCII letter or digit and may contain letters, digits, hyphens and underscores. They must be unique within the module, ignoring case.

Register dependencies through `feature.Services`. All registrations share the module container, so singleton handlers must be safe for concurrent calls. Multiple features can require the same query or publish the same event. One request has one handler. Feature metadata records declared bindings. It provides no access-control boundary.

## Export and inspect

Run this from the repository root after changing registrations.

```powershell
dotnet run --project samples/Stockroom/Stockroom -- --Export "$PWD/samples/Stockroom/public"
python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom validate
python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom inspect Warehouse/lookup
python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom context Warehouse/lookup
```

The [module manifest](../samples/Stockroom/public/stock.warehouse/module.json) includes a features array. The focused context uses the selected entry, its schemas, module registration, project dependencies, feature sources and matching tests. Products without feature registrations keep folder-based context discovery. MCP clients can pass `Warehouse/lookup` to `module_inspect` or `module_context` as the module argument.

## Isolated test

```csharp
using var fixture = ModuleTest.ForFeature<LookupFeature>();
await fixture.StartAsync();
var result = await fixture.SendAsync<Lookup, Balance>(new("A12"));
```

This fixture constructs only the selected feature in a temporary in-process module. Use `Mock`, `Observe` and `WithClock` for dependencies. Module-level registrations and checks require a separate module test.

For CLI selection, list the canonical target in `featureTests` in [moduleapps.json](../samples/Stockroom/moduleapps.json). The configured test executable receives `--feature stock.warehouse/lookup` and must implement that selection. See [the sample runner](../samples/Stockroom/tests/Program.cs). The CLI rejects unsupported selections.

## Placement and flags

Run the [Stockroom feature deployment](../samples/Stockroom/features.json) from the repository root.

```powershell
$plan = (Resolve-Path samples/Stockroom/features.json).Path
dotnet run --project samples/Stockroom/Stockroom -- --Deployment=$plan --urls=http://127.0.0.1:5094
```

Open [operations](http://127.0.0.1:5094/healthz/dashboard) and request [stock](http://127.0.0.1:5094/stock/A12). Counter stays in the public host. Two ModuleHost processes each own one copy of Lookup.

```mermaid
flowchart LR
  Browser --> C["stock.counter/checkstock"]
  C -->|stock.lookup@1| R{Router}
  R --> L1["stock.warehouse.lookup/01"]
  R --> L2["stock.warehouse.lookup/02"]
  A["Scheduled lookup"] -->|IClient| R
```

The scheduler above is an optional caller demonstrated in [automation tests](../tests/Automation/Program.cs). The exported [Stockroom graph](images/stockroom-features.svg) shows the declared request. Generate Mermaid or SVG from the same manifest.

```powershell
python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom graph --features
python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom graph --features --format svg > features.svg
python tools/ModuleApps.Cli/moduleapps.py --root samples/Stockroom impact stock.lookup@1
```

MCP accepts `module_graph` with `{"features":true}`. Edges represent declared messages. The graph reflects the exported source, while the operations dashboard reflects active processes.

The deployment file uses canonical IDs. Keep a `modules` object even when it is empty. Modes are read at startup.

| Mode in features | Effect |
|---|---|
| inline or absent | Shares the module process and service provider |
| disabled | Omits feature routes and services. A remaining consumer of a missing operation prevents startup |
| process | Creates a supervised unit with ID `<module>.<feature>` and the parent version |
| expose | Enables inbound remote execution of the handler through AppHost |
| HTTPS origin | Routes calls to the specified AppHost |

To remove the HTTP endpoint, use `{"modules":{},"features":{"stock.counter/checkstock":"disabled"}}`. Disabling Lookup while CheckStock remains active fails composition. IDs and modes are case sensitive. Restart to apply flag changes. Keep registration side-effect free because the builder must discover the feature ID before applying the flag.

Implement `IIsolatedFeature` only if all dependencies are provided by the feature or typed messages. Its own registrations travel with it. Parent service instances, ambient transactions, locks and check registrations do not. Workers inherit the parent's explicitly allowed environment variables. Use `IStatelessFeature` to opt into replication. Configure the generated ID in `modules` using [placement policies](operations.md). The worker pool can scale independently. An extracted handler cannot rely on its parent's in-memory state.

## Remote execution

Run two copies of the same product with compatible contracts. One explicitly exposes a feature. The second selects a remote origin. Each file below is a separate deployment.

Server

```json
{"modules": {}, "features": {"stock.warehouse/lookup": "expose"}}
```

Client

```json
{"modules": {}, "features": {"stock.warehouse/lookup": "https://warehouse.example.org:5443"}}
```

Set `MODULEAPPS_REMOTE_TOKEN` to the same random secret of at least 32 characters on both hosts. Keep it outside version control. Use HTTPS with a trusted server certificate. Only numeric loopback endpoints permit HTTP for local testing. Protect the server and its other product endpoints with network access controls. The token grants access to the exposed set as one trust domain. A caller name in a message is metadata, not an independently authenticated identity.

Only self-contained stateless request handlers with no outgoing bindings are eligible. The remote unit must remain in AppHost on each side. Other local workers can call through their host over IPC. The server checks its explicit allowlist, declared consumer, versioned operation, payload size, depth and deadline. It does not dynamically load types from the request. Failed connectivity returns unavailable without replaying on local code. Host readiness does not probe the other machine. The transport uses static destinations and does not implement a distributed scheduler, service discovery or cross-host failover.

[Integration tests](../tests/Features.py) cover two loopback hosts, authentication rejection, service outage, feature flags, direct worker placement and replica counts.
