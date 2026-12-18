# Operating ModuleApps on one machine

A module ID names an API. A stable slot such as `stock.warehouse/02` names a replica in this deployment. Its PID changes on restart. Workers exchange messages directly. The AppHost distributes membership through heartbeat responses, controls child lifetimes and owns the public HTTP listener.

```mermaid
flowchart LR
  Browser --> H[AppHost / Counter]
  H -->|one query per request| R{Client router}
  R --> A[Warehouse /01]
  R --> B[Warehouse /02]
  R -. scale out .-> C[Warehouse /03]
  S[Supervisor in AppHost] -. health and drain .-> A & B & C
  S -. membership .-> R
```

## Placement

Use the [Stockroom quick start](../README.md#run-two-warehouse-replicas). Implement `IStatelessModule` for handlers that can run anywhere without losing required state. Review writes, caches and concurrency first. A local file or a singleton held by one process is not shared across replicas. The host rejects replication of regular modules and modules registering a hosted service. NEO Watch retains its existing writer ownership.

Pass `--Deployment=<absolute path>` to read [this configuration](../samples/Stockroom/deployment.json) at startup. Every key in `modules` names a module to isolate. Existing `--Isolate` groups can coexist for other modules. Unknown fields and invalid limits fail startup. Reserve up to 256 slots across configured modules.

| Property | Default | Effect |
|---|---|---|
| replicas / maxReplicas | 1 / replicas | Initial count and reserved capacity, up to 64 per pool |
| minimumReady | 1 | Required pool threshold, at most replicas. Optional pools can fail independently |
| routing | round-robin | Rotate per pool, use least-loaded for fewest outstanding calls in this client, or partition for key affinity |
| maxConcurrency / queueCapacity | 32 / 256 | Concurrent handler and subscriber executions per replica and waiting allowance per gate |
| operations | empty | Additional operation limits keyed by versioned name, e.g. `stock.lookup@1` |
| targetConcurrency | 0 | Enable autoscaling with a positive target per desired replica |
| scaleUpSeconds / scaleDownSeconds | 2 / 60 | Sustained high or low load before adding or removing a slot |
| drainSeconds / stuckSeconds | 15 / 0 | Drain grace and oldest handler threshold for recycling. Zero disables stuck detection |
| failureThreshold / breakSeconds | 3 / 10 | Consecutive failures before blocking a peer and cooldown before a trial |
| queryRetries | 1 | Extra attempts on distinct replicas, from 0 to 3 |

The controller sums recent peak active operations and current waiters. It adds one instance at or above target and removes one below one third of target. Automatic scaling respects the initial replica floor. Tune the target using real traffic. More processes compete for the same memory, cores and disk. A saturated host, a shared database or the single AppHost can still limit throughput and availability.

## Delivery and failure

* A normal event goes to one instance of each subscriber module. `IBroadcastEvent` targets every ready instance in the sender's snapshot. A partial failure can leave some subscribers updated. Use [durable delivery](outbox.md) for business events needing recovery.
* With partition routing, `IPartitionedMessage.PartitionKey` selects a slot by rendezvous hashing. Membership changes can remap keys. This gives affinity without ordering or exclusive ownership. Unkeyed messages rotate.
* Only `IQuery<T>` retries busy or unavailable responses within the original deadline. Open circuits skip a peer. Timeout, internal error and unavailable count toward opening. Circuit state is per caller process and peer. Commands and HTTP requests get no automatic replay.
* On removal or restart the supervisor revokes admission, waits for tracked work and asks the worker to stop. After the grace period forced termination can interrupt work. Heartbeat views converge asynchronously. Plan for transient unavailability. Set stuckSeconds above legitimate long-running work.
* For explicit command deduplication implement `IIdempotentCommand<T>` and register `builder.Services.AddCommandJournal<Debit, int>(absoluteDirectory)` in the module. Use a private durable directory per module, shared by its replicas. Scope keys by tenant and operation. An identical request returns the stored result. A changed payload conflicts. A pending claim without a receipt blocks another attempt. Reconcile the business effect before removing such a claim. Plan retention for both files and protect stored results. For atomic writes use a transaction with the domain store. File claims cannot guarantee exactly-once side effects.

## Diagnostics and control

On loopback, use `/healthz/instances` for PID, working set, CPU time and per-slot counters, `/healthz/dashboard` for control, `/healthz/modules` for checks and `/healthz/flows` for actual traffic. The dashboard refreshes every two seconds. Keep these paths and `/_admin/*` off public reverse proxies.

Set `MODULEAPPS_ADMIN_TOKEN` to a random secret of at least 24 characters before starting AppHost to enable writes. Supply it in the dashboard or send `Authorization: Bearer <secret>` on a loopback POST. The routes are `/_admin/scale/stock.warehouse/3`, `/_admin/restart/1` (node number) and `/_admin/stop` (whole host). A manual count between minimumReady and capacity suspends automatic decisions for that pool until AppHost restarts. Accepted actions are asynchronous.

For OTLP reference `ModuleApps.Diagnostics` in the host and call `builder.UseExtension<Modules.Diagnostics.ModuleTelemetry>()` before Build. Configure a local collector with `OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4318` and `OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf`. The extension registers trace, metric and log export in AppHost and workers. Track `module.duration`, `module.active`, `module.completed`, `module.rejections`, `module.failures`, `module.retries` and `module.restarts`. [The integration fixture](../tests/Resilience.py) checks traces and metrics against a local receiver.

## Local updates and rollback

Use one [release supervisor](../tools/Release.py) per private store. Each version has a separate immutable publish directory. Keep data outside it. Run from the repository root in PowerShell.

```powershell
dotnet publish samples/Stockroom/Stockroom -c Release -o .test-store/releases/v1
python tools/Release.py lock .test-store/releases/v1 Stockroom.dll
python tools/Release.py verify .test-store/releases/v1
python tools/Release.py select .test-store v1
python tools/Release.py serve .test-store --port 5094
```

From another terminal publish a new build into `releases/v2` and lock it as above. Submit one action at a time.

```powershell
python tools/Release.py select .test-store v2
Get-Content .test-store/result.json
python tools/Release.py rollback .test-store
python tools/Release.py stop .test-store
```

Wait for the requested version in result.json and confirm active.json before the next change. The supervisor checks the SHA-256 inventory, stops the old host and verifies the new PID and readiness before committing the active pointer. Failed startup triggers a restart of the previous verified release. Allow downtime. Configure a service manager to restart the supervisor after unexpected exit. Use `--option=--Demo=true` to forward a startup argument. A generated admin secret is used when the environment provides none.

The lock detects accidental changes. It provides no provenance if an attacker can replace the lock. Trust and protect the store, including control files. Data migrations must remain compatible with both versions. Rollback restores binaries only. Test recovery from backups separately.
