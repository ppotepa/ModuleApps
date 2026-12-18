# Authoring a ModuleApps module

Open the [public index](public/index.json), then read the module's `CONTEXT.md` and the schemas for the operations you need. The [builder interfaces](../../platform/Abstractions/Api.cs) describe what a module can register. The [SDK](../../platform/SDK/Module.cs) supplies handler helpers, validators and pipeline hooks.

## A complete subscriber

This module listens for a committed catalog change and asks Catalog for the affected days. It can compile using only SDK and Catalog.Contracts as project references.

```csharp
using Modules;
using Neo;

namespace Watchlist;

public sealed class WatchlistModule : IAppModule
{
    public void Register(IModuleBuilder builder)
    {
        builder.WithIdentity("neo.watchlist", "1.0.0");
        builder.Messages
            .Require<GetApproaches>()
            .Subscribe<ApproachesChanged, UpdateWatchlist>();
    }
}

internal sealed class UpdateWatchlist(IClient<GetApproaches,ApproachesResult> catalog)
    : ISubscriber<ApproachesChanged>
{
    public async Task OnAsync(ApproachesChanged change, CancellationToken ct)
    {
        var result = await catalog.SendAsync(new(change.From,change.To),ct);
        if (result.IsComplete)
            Console.WriteLine($"Revision {result.Revision}: {result.Items.Length}");
    }
}
```

1. Copy the [template](templates/AppModule/) to `modules/Watchlist`. Remove the `.template` suffixes and name the project `Watchlist.csproj`.
2. Add the project to the solution and as a project reference in [AppHost](hosts/AppHost/AppHost.csproj).
3. Import `Watchlist` in [Program.cs](hosts/AppHost/Program.cs) and chain `.Add<WatchlistModule>()` onto `builder.Modules`. For modules that need settings, use `.AddConfigured<MyModule>(settings)` with a JSON-serializable constructor argument. Pass secret names with `.WithSecret("EXAMPLE_API_KEY")`. A prebuilt instance passed to `.Add(instance)` is restricted to the host process.
4. Add `"neo.watchlist": "1.0.0"` to [application.json](hosts/AppHost/application.json). Run the [verification suite](README.md#tests) and review the generated files under `public/` before committing.

## Registration rules

The framework calls `Register` once for each module in a composition, including during manifest export. Keep it deterministic and free of network calls, database changes and background work. Register factories for expensive resources and use startup checks for initialization.

| Builder API | Purpose |
| --- | --- |
| `WithIdentity(id, version)` | Declare one module identity matching the release manifest. |
| `Services` | Register private Microsoft DI services, pipeline behaviors, endpoints or hosted workers. |
| `Messages.Handle<Q,T,H>()` | Provide a request handler implementing `IHandler<Q,T>`. |
| `Messages.Require<Q>()` | Inject `IClient<Q,T>` for a request implementing `IRequest<T>`. |
| `Messages.Publish<E>()` | Inject `IPublisher<E>` for the event this module owns. |
| `Messages.Subscribe<E,H>()` | Receive events through `ISubscriber<E>`. |
| `Health.AddStartupCheck<H>(id)` | Check initialization before accepting requests. |
| `Health.AddReadinessCheck<H>(id)` | Check ongoing availability. Check IDs must be unique within the module. |

Each module has its own service provider. Core supplies time, logging, availability and the declared messaging interfaces. Handlers and subscribers are singletons and must support concurrent use. Hosting connects `IModuleEndpoints` and `IHostedService` to the web application.

Keep one module per project. Declare `Require` and `Publish` directly in `Register`. The analyzer checks typed client and publisher parameters against those declarations (`MOD003`). It does not evaluate arbitrary control flow or reflection. Project rules reject direct dependencies on Core, Hosting and sibling implementations (`MOD002`). At startup, Core checks the actual registrations, provider uniqueness, dependency injection and module versions.

## Dispatch and compatibility

Core checks readiness, applies the timeout from `OperationAttribute`, runs local `IValidator<Q>` and `IPipelineBehavior<Q,T>` implementations, then calls the handler. Both the activity source and meter use `AppModules`. Pass cancellation tokens through to I/O. A timed-out write may already have committed. A failed subscriber causes publication to fail. For durable notifications, persist an outbox entry in the same transaction as the state change and record each subscriber’s acknowledgement independently. [Catalog](../../docs/outbox.md) uses `IRecipientPublisher<E>` for targeted delivery. Consumers must tolerate duplicates.

Call `.Optional()` or `.Required()` immediately after adding an app to the host. Readiness is evaluated for the required set. Keep synchronous dependencies acyclic across modules. The AppHost build rejects cycles with `MOD004`. Use the [observed flows](http://127.0.0.1:5081/healthz/flows) to investigate unexpected traffic.

Module versions and message versions evolve independently. AppHost checks operation kinds and schemas against [released.json](contracts/released.json). Add a new operation version for a breaking change and preserve released entries. Review units and semantics even when the JSON shape is unchanged.

For example, Dashboard uses `track@2` and `orbit@2` through `/api/encounter` and `/api/trajectory`. The legacy endpoints remain available through adapters.

## Isolated tests

[ModuleTest](../../platform/Testing/ModuleTest.cs) uses the same registration path as the host. Use `WithClock` for deterministic time, `Mock<Q,T>` to replace a required client and `Observe<E>` to record publications. See the [Catalog and gateway tests](tests/ModuleTests/Program.cs) and [boundary tests](tests/ModuleTests/RegistrationTests.cs). They run without a web server or external APIs.
