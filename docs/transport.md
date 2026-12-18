# Module message transport

ModuleApps sends requests and events through a transport selected by each module's address. The message API does not depend on a concrete `Unit`, worker host, HTTP client, or broker.

```text
IClient / IPublisher
        │ typed message
        ▼
 serialize + validate size + attach deadline and call path
        │ TransportEnvelope
        ▼
 ModuleTransportRegistry ── address scheme ──► IModuleTransport
        │                                      ├─ inproc
        │                                      ├─ local-ipc
        │                                      └─ application transport
        ▼
 shared receiver table ──► validators / pipeline / handler or subscriber
```

## The transport boundary

`ModuleAddress` identifies a target module, a transport scheme, and an endpoint understood by that transport. `TransportEnvelope` carries a message ID and a dispatch ID shared by nested calls, source and target module IDs, operation key, correlation ID, deadline, call depth/path, optional partition key and serialized payload. See [replica routing and delivery](operations.md#delivery-and-failure) for retry, affinity and broadcast semantics. A transport returns either response bytes or a stable error code in `TransportReply`.

```csharp
public interface IModuleTransport
{
    string Scheme { get; }
    ValueTask<TransportReply> SendAsync(
        ModuleAddress destination,
        TransportEnvelope envelope,
        CancellationToken cancellationToken);
}
```

The framework registers `inproc` automatically. When process isolation is enabled, the host also registers `local-ipc`, which uses named pipes on Windows and Unix domain sockets on Unix-like systems. Both reach the same typed receiver table and run the same handler, validation, behavior, and subscriber code. The receiver gets a deserialized copy in either mode, so mutating a request object cannot mutate the sender's instance.

## Add a transport or route a module

An application can register a transport and assign a module to its scheme before building the host:

```csharp
var builder = ModuleApp.CreateBuilder(args);
builder.Transports
    .Add(new ClusterTransport())
    .Route(new ModuleAddress("neo.catalog", "cluster", "catalog-v1"));

await using var app = builder.Build();
await app.RunAsync();
```

Custom registrations apply to calls originating in the product host. Worker launch plans carry built-in routes only. The `Route` module ID must match the module's registered ID. The scheme must match one registered transport. Endpoint strings are opaque to ModuleApps; the selected transport interprets them. The host does not dispose custom transport instances; the caller that supplied one owns its lifetime. Instances should be safe for concurrent calls.

Custom adapters should preserve the contract at the boundary: enforce the supplied cancellation token and envelope deadline, return a `TransportReply.ErrorCode` or throw `ModuleError` with a stable code when delivery fails, avoid reporting success before the destination accepted the message, and reject payloads that exceed the configured limits. They should not retry a request unless its operation contract permits duplicate execution.

## Assembly boundaries

[Transport.InProcess](../platform/Transport.InProcess/) delivers serialized payloads through registered delegates. [Transport.IPC](../platform/Transport.IPC/) owns the HTTP/2 client, pipe and Unix socket connections, and request serialization. Hosting owns the Kestrel listener and admission policy. Core owns the typed receiver table. Only the HTTP endpoint contract and web hosting layer require ASP.NET Core.

## Shared execution rules

| Rule | Behavior |
|---|---|
| Serialization | JSON copy at every message boundary, including `inproc` |
| Payload size | `Messaging.WithMaxBytes(...)` applies before dispatch and to responses |
| Call deadline | `OperationAttribute.TimeoutMs` flows through nested calls and IPC |
| Event deadline | A broadcast shares one two-second budget across its recipients |
| Recursion | Repeating an operation in the active call path returns `recursive_call` |
| Depth | Calls deeper than `Messaging.WithMaxDepth(...)` return `max_depth` |
| Active work | `WithMaxConcurrency(n)` bounds active dispatches per process |
| Waiting work | `WithQueueCapacity(n)` bounds queued dispatches; excess returns `busy` |
| Process boundary | Each active dispatch tree occupies a slot in each process it visits. A nested call returning to an occupied process reuses its own slot. |
| Nested local calls | Reuse the root dispatch slot so concurrency one does not deadlock |

Configure the limits on the host builder:

```csharp
builder.Messaging
    .WithMaxBytes(8 * 1024 * 1024)
    .WithMaxConcurrency(32)
    .WithQueueCapacity(256)
    .WithMaxDepth(16);
```

An event can also be delivered to one declared subscriber through `IRecipientPublisher<E>`. Its `Recipients` list is derived from the composition's subscriber registrations and `PublishToAsync` uses the same addressed transport path as ordinary messages. This lets a durable outbox checkpoint each recipient independently.

A timeout ends the caller's wait. An unfinished handler or subscriber keeps its dispatch slot until its task completes. An operation that ignores cancellation indefinitely can exhaust capacity. Use cooperative cancellation and isolate modules that require process-level recovery. Fire-and-forget work spawned independently by handlers is outside this accounting.

## Error codes

The framework uses `ModuleError` with the same code in local and process dispatch. Common codes are `invalid_route`, `transport_unavailable`, `unavailable`, `busy`, `timeout`, `max_depth`, `recursive_call`, `message_too_large`, `invalid_payload`, `delivery_failed`, and `internal_error`. Applications can map these codes to their HTTP status policy through `UseErrorStatus`.

## Conformance coverage

`tests/Runtime` checks copied in-process payloads, size rejection, a custom transport routed to a same-process module, and bounded queue rejection. `tests/Stockroom.py` runs the same product in-process, with one isolated worker, and with every module isolated; `samples/NeoWatch/tests/Delivery.py` checks the call-depth budget and a round trip back to the host with one active slot and zero queue capacity.
