# Scheduling, jobs and workflows

Reference `ModuleApps.Automation` in the module that owns the queue. The package uses SQLite and .NET background services. The [executable examples](../tests/Automation/Program.cs) run a periodic Stockroom query, a retryable task, cancellation, recovery after a forced process exit and a compensating workflow.

```powershell
dotnet run --project tests/Automation -c Release
```

## Trigger an operation

Register a typed dependency and schedule it from a module or feature. Supply an absolute path on a private, persistent volume outside published files.

```csharp
module.Messages.Require<Lookup>();
module.Services.AddAutomation(database, jobs => jobs
    .Operation<Lookup, Balance>("read-stock.v1")
    .Schedule(new Schedule("poll-a12", DateTimeOffset.UtcNow, TimeSpan.FromMinutes(15)),
              new Lookup("A12")));
```

The scheduler submits a durable job. Its handler uses `IClient<Lookup, Balance>` so local, worker and remote destinations follow normal routing. A manual endpoint or event subscriber can inject `ITrigger<Lookup>` and call `Enqueue(new Lookup("A12"))` to queue the same operation. The return value is the job ID.

Each schedule has a persistent ID and first UTC instant. Omit Interval for a one-time run. A first instant of now runs on initial installation once ready. The stored next instant survives restarts. A new ID starts a fresh schedule. By default missed intervals coalesce into one run. Set `CatchUp: true` to enqueue missed occurrences sequentially. Every occurrence and the cursor advance commit in one transaction. A pending, running or unresolved occurrence blocks overlap. `queue.Pause("poll-a12")` and `queue.Pause("poll-a12", false)` suspend and resume new occurrences.

## Queue semantics

One local owner per database executes one job at a time. Use separate module queues for independent work and scale stateless handlers behind them. Keep schedule IDs, job kinds and serialized payloads compatible across updates. Use one job kind per request type. The runner waits for application readiness. An OS file lease protects against a second runner on the same local filesystem.

```csharp
jobs.Job<Report, string>("report.v1", async (services, request, context, ct) =>
{
    var page = context.Restore<int>();
    context.Report(25, "Reading rows");
    var file = await WriteReportAsync(request, page, context.Id, ct);
    context.Save(page + 1);
    return file;
});
```

Read `JobQueue.Status(id)` or `Recent(count)` for attempts, state, progress, detail, serialized result and error. Higher priority runs first among due jobs. Cancellation is cooperative. A handler that returns successfully after cancellation has completed. Persist checkpoints only after the corresponding work is safe to repeat or already deduplicated.

Failures stop after one attempt by default. Set `attempts` above one only for replay-safe operations. Retries use capped exponential delays. Exhausted jobs remain in the failed state. Interrupted jobs are marked uncertain. Reconcile effects first, then call `Resolve(id, replay: true)` to resume from a checkpoint or `Resolve(id, replay: false)` to retire the job. Protect input, result and checkpoint data. Plan backups and retention because records are retained. The queue database is separate from application transactions.

## Workflows

```csharp
new Workflow<Order>()
    .Step("reserve", Reserve, Release)
    .Step("charge", Charge, Refund)
    .Step("ship", Ship, Recall)
    .Register(jobs, "fulfill.v1");
```

Each delegate receives the scoped service provider, original input, stable job ID and cancellation token. Persist business state under that ID. Deduplicate each action by job ID, step name and direction. The runner checkpoints after successful steps and compensations. A confirmed `StepRejectedException` starts reverse compensation of completed steps. An ambiguous failure or failed compensation requires reconciliation. Replay checks the ordered step names before resuming. Use a new versioned kind when changing semantics.

These workflows coordinate independent effects. They cannot roll back a database transaction on another machine.
