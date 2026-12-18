using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Modules.Automation;

public sealed class JobQueue : BackgroundService
{
    private readonly JobStore store;
    private readonly AutomationBuilder plan;
    private readonly IServiceProvider services;
    private readonly TimeProvider clock;
    private readonly string lease;
    private readonly object sync = new();
    private Guid current;
    private CancellationTokenSource? active;
    private long Now => clock.GetUtcNow().ToUnixTimeMilliseconds();

    internal JobQueue(string database, AutomationBuilder plan, IServiceProvider services, TimeProvider clock)
    {
        this.plan = plan;
        this.services = services;
        this.clock = clock;
        store = new(database);
        lease = database + ".owner";
        foreach (var t in plan.Timers.Values)
            store.Execute("INSERT OR IGNORE INTO schedules(id,due) VALUES($a,$b)", t.Schedule.Id,t.Schedule.First.ToUnixTimeMilliseconds());
    }

    public IReadOnlyList<JobStatus> Recent(int count = 50) => store.Recent(count);
    public JobStatus? Status(Guid id) => store.Read(id);
    public Guid Enqueue<T>(T request, int priority = 0, DateTimeOffset? due = null)
        => store.Insert(plan.Names[typeof(T)],JsonSerializer.Serialize(request),priority,due?.ToUnixTimeMilliseconds() ?? Now);

    public bool Pause(string timer, bool paused = true)
        => store.Execute("UPDATE schedules SET paused=$a WHERE id=$b",paused,timer) == 1;

    public bool Cancel(Guid id)
    {
        lock (sync)
        {
            if (store.Execute("UPDATE jobs SET state='cancelled' WHERE id=$a AND state='queued'", id.ToString()) == 1)
                return true;
            if (current != id || active == null) return false;
            store.Update(id,"state=$a","cancelling");
            _ = active.CancelAsync();
            return true;
        }
    }

    // Only after an operator reconciles an interrupted side effect.
    public bool Resolve(Guid id, bool replay)
        => store.Execute("UPDATE jobs SET state=$a,due=$b WHERE id=$c AND state='uncertain'",
            replay ? "queued" : "cancelled",Now,id.ToString()) == 1;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var owner = new FileStream(lease,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        store.Execute("UPDATE jobs SET state='uncertain' WHERE state IN ('running','cancelling')");
        var health = services.GetService<IAvailability>();
        while (!stoppingToken.IsCancellationRequested)
        {
            if (health?.Ready != false)
            {
                var now = Now;
                foreach (var timer in plan.Timers.Values) store.Tick(timer,now);
                if (await RunOne(now,stoppingToken)) continue;
            }
            await Task.Delay(TimeSpan.FromMilliseconds(100),clock,stoppingToken);
        }
    }

    private async Task<bool> RunOne(long now,CancellationToken stop)
    {
        using var ct = CancellationTokenSource.CreateLinkedTokenSource(stop);
        (Guid Id,string Kind,string Data,int Attempts) job;
        lock (sync)
        {
            if (store.Claim(now) is not { } found) return false;
            job = found;
            current = job.Id;
            active = ct;
        }
        var state = "failed";
        string? result = null, error = null;
        var due = now;
        try
        {
            if (!plan.Handlers.TryGetValue(job.Kind,out var handler)) error = "missing_handler";
            else
            {
                try
                {
                    using var scope = services.CreateScope();
                    result = await handler.Run(scope.ServiceProvider, job.Data, new JobContext(store,job.Id), ct.Token);
                    state = "completed";
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    state = stop.IsCancellationRequested ? "uncertain" : "cancelled";
                }
                catch (Exception ex)
                {
                    error = ex is ModuleError m ? m.Message : ex.GetType().Name;
                    if (ex is WorkflowUncertainException || stop.IsCancellationRequested) state = "uncertain";
                    else if (job.Attempts < handler.Attempts && !ct.IsCancellationRequested)
                    {
                        state = "queued";
                        due = Now + (100L << Math.Min(job.Attempts, 9));
                    }
                }
            }
        }
        finally
        {
            lock (sync)
            {
                active = null;
                store.Execute("""
                    UPDATE jobs SET state=$a,result=$b,error=$c,due=$d,
                       progress=CASE WHEN $a='completed' THEN 100 ELSE progress END WHERE id=$e
                    """,state,result,error,due,job.Id.ToString());
            }
        }
        return true;
    }

    public override void Dispose()
    {
        base.Dispose();
        store.Dispose();
    }
}
