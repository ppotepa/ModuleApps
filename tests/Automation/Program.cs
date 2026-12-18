using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Runtime;
using ModuleTesting;
using Warehouse;
using Modules;
using Modules.Automation;
using Stock;

if (args is ["--interrupt", var database])
{
    var registration = new ServiceCollection();
    registration.AddAutomation(database, b => b.Job<Work,int>("work.v1", async (_,_,ctx,ct) =>
    {
        ctx.Save(42);
        Console.WriteLine(ctx.Id);
        await Task.Delay(Timeout.Infinite,ct);
        return 0;
    }));
    using var service = registration.BuildServiceProvider();
    var worker = service.GetRequiredService<JobQueue>();
    worker.Enqueue(new Work("wait"));
    await worker.StartAsync(default);
    await Task.Delay(Timeout.Infinite);
    return;
}

try
{
    using var invalid = new ModuleTest(new DuplicateModule());
    throw new Exception("Duplicate feature accepted");
}
catch (InvalidOperationException e) when (e.Message.Contains("Duplicate feature")) { }
using var consumers = new ModuleTest(new Consumers());
await consumers.StartAsync();
Console.WriteLine("PASS duplicate feature rejection and shared requirements");

var directory = Directory.CreateTempSubdirectory("jobs-");
var path = Path.Combine(directory.FullName,"queue.db");
var history = new List<string>();
var calls = 0;
ServiceProvider Provider()
{
    var services = new ServiceCollection();
    services.AddAutomation(path, plan =>
    {
        plan.Job<Work,int>("work.v1", async (_,q,ctx,ct) =>
        {
            ctx.Report(30,q.Name);
            if (q.Name == "wait" && ctx.Restore<int>() != 42)
            {
                ctx.Save(42);
                await Task.Delay(TimeSpan.FromSeconds(30),ct);
            }
            if (q.Name == "retry" && ctx.Restore<int>() == 0)
            {
                ctx.Save(1);
                throw new ModuleError("temporary");
            }
            if (q.Name == "timer") Interlocked.Increment(ref calls);
            return 42;
        }, attempts:2);
        plan.Schedule(new Schedule("once", DateTimeOffset.UtcNow),new Work("timer"));
        Workflow<Order>.Action action(string step) => (_,_,_,_) =>
        {
            history.Add(step);
            return Task.CompletedTask;
        };
        new Workflow<Order>()
            .Step("reserve",action("reserve"),action("release"))
            .Step("charge",action("charge"),action("refund"))
            .Step("ship",(_,order,_,_) => order.Reject ? throw new StepRejectedException() :
                Task.CompletedTask,action("recall"))
            .Register(plan,"order.v1");
    });
    return services.BuildServiceProvider();
}
static async Task<JobStatus> Until(JobQueue queue,Guid id,string state)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    while (!timeout.IsCancellationRequested)
    {
        var job = queue.Status(id);
        if (job?.State == state && (state != "running" || job.Progress == 30)) return job;
        await Task.Delay(25);
    }
    throw new Exception($"Expected {state}, got {queue.Status(id)}");
}
try
{
    Guid crashed;
    var start = new ProcessStartInfo("dotnet")
    {
        UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true,
        ArgumentList = { typeof(Work).Assembly.Location, "--interrupt", path }
    };
    using (var child = Process.Start(start)!)
    {
        try
        {
            crashed = Guid.Parse((await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)))!);
        }
        finally
        {
            if (!child.HasExited) child.Kill();
            await child.WaitForExitAsync();
        }
    }
    Guid first, interrupted;
    using (var provider = Provider())
    {
        var queue = provider.GetRequiredService<JobQueue>();
        queue.Pause("once");
        first = provider.GetRequiredService<ITrigger<Work>>().Enqueue(new("retry"));
        var skip = queue.Enqueue(new Work("skip"));
        if (!queue.Cancel(skip)) throw new Exception("cancel failed");
        await queue.StartAsync(default);
        await Until(queue,crashed,"uncertain");
        if (!queue.Resolve(crashed,true)) throw new Exception("Recovery not accepted");
        var recovered = await Until(queue,crashed,"completed");
        if (recovered.Attempts != 2) throw new Exception("Lost crash checkpoint");
        Console.WriteLine("PASS process crash, explicit resolution and durable resume");
        var done = await Until(queue,first,"completed");
        if (done.Attempts != 2 || done.Result != "42" || done.Progress != 100 || calls != 0 ||
            queue.Status(skip)?.State != "cancelled") throw new Exception("retry or pause failed");
        queue.Pause("once",false);
        var order = queue.Enqueue(new Order(true));
        var rejected = await Until(queue,order,"failed");
        if (rejected.Error != "workflow_compensated" || !history.SequenceEqual(["reserve","charge","refund","release"]))
            throw new Exception("unexpected compensation order");
        await Until(queue,queue.Enqueue(new Order(false)),"completed");
        var cancel = queue.Enqueue(new Work("wait"));
        await Until(queue,cancel,"running");
        queue.Cancel(cancel);
        await Until(queue,cancel,"cancelled");
        interrupted = queue.Enqueue(new Work("wait"));
        await Until(queue,interrupted,"running");
        await queue.StopAsync(default);
        await Until(queue,interrupted,"uncertain");
        Console.WriteLine("PASS triggers, pause, retries, cancellation and reverse compensation");
    }
    using (var provider = Provider())
    {
        var queue = provider.GetRequiredService<JobQueue>();
        await queue.StartAsync(default);
        if (queue.Status(first)?.State != "completed" || !queue.Resolve(interrupted,true)) throw new Exception("restart");
        await Until(queue,interrupted,"completed");
        await Task.Delay(200);
        if (calls != 1) throw new Exception("one-shot schedule repeated");
        await queue.StopAsync(default);
        Console.WriteLine("PASS persisted receipts, checkpoint replay and one-shot schedule after restart");
    }
    using var app = new Composition(new ScheduledLookup(Path.Combine(directory.FullName,"lookup.db")),new WarehouseModule());
    app.Build(new() { ["scheduler"]="1", ["stock.warehouse"]="1.0.0" });
    var scheduler = app.Extensions<JobQueue>().Single();
    await scheduler.StartAsync(default);
    await Task.Delay(160);
    if (scheduler.Recent().Count != 0) throw new Exception("scheduled work before ready");
    app.Ready = () => true;
    for (var i = 0; i < 100 && scheduler.Recent().Count(j => j.State=="completed") < 2; i++) await Task.Delay(50);
    await scheduler.StopAsync(default);
    if (scheduler.Recent().Count(j => j.State=="completed" && j.Result?.Contains("14") == true) < 2)
        throw new Exception("missing operation");
    Console.WriteLine("PASS periodic Stockroom query via IClient");
}
finally { directory.Delete(true); }

internal record Work(string Name);
internal record Order(bool Reject);
internal sealed class ScheduledLookup(string database) : IAppModule
{
    public void Register(IModuleBuilder module)
    {
        module.WithIdentity("scheduler","1");
        module.Messages.Require<Lookup>();
        module.Services.AddAutomation(database, b => b.Operation<Lookup,Balance>("lookup.v1")
            .Schedule(new("poll",DateTimeOffset.UtcNow,TimeSpan.FromMilliseconds(150)),new Lookup("A12")));
    }
}

internal sealed class DuplicateModule : IAppModule
{
    public void Register(IModuleBuilder b)
        => b.WithIdentity("duplicate", "1").Features.Add<LookupFeature>().Add<LookupFeature>();
}

internal sealed class Consumers : IAppModule
{
    public void Register(IModuleBuilder b)
        => b.WithIdentity("consumers", "1").Features.Add<First>().Add<Second>();
}

internal sealed class First : IFeature
{
    public void Register(IFeatureBuilder b) => b.WithIdentity("first", "First consumer").Messages.Require<Lookup>();
}

internal sealed class Second : IFeature
{
    public void Register(IFeatureBuilder b) => b.WithIdentity("second", "Second consumer").Messages.Require<Lookup>();
}
