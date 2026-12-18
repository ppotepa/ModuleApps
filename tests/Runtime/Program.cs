using Modules;
using Runtime;

await JournalTests.Run();
await CallBudgetTests.Run();
await TransportConformanceTests.Run();
using var app = new Composition(new MessageLimits(MaximumConcurrency: 1, MaximumQueued: 0), new Fixture());
app.Build(new() { ["stubborn"] = "1" });
app.Ready = () => true;
var client = app.Extensions<IClient<Slow, int>>().Single();
var publisher = app.Extensions<IRecipientPublisher<Notice>>().Single();
foreach (var isEvent in new[] { false, true })
{
    Stubborn.Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    Stubborn.Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    using var cancel = new CancellationTokenSource();
    Task call = isEvent ? publisher.PublishToAsync("stubborn", new Notice(), cancel.Token)
        : client.SendAsync(new(true), CancellationToken.None);
    await Stubborn.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
    if (isEvent) cancel.Cancel();
    try { await call.WaitAsync(TimeSpan.FromSeconds(3)); throw new Exception("Expected timeout or cancellation"); }
    catch (ModuleError error) when (!isEvent && error.Message == "timeout") { }
    catch (OperationCanceledException) when (isEvent) { }

    try
    {
        for (var i = 0; i < 100; i++)
        {
            try { await client.SendAsync(new(false), default); throw new Exception("Slot released before work ended"); }
            catch (ModuleError error) when (error.Message == "busy") { }
        }
    }
    finally { Stubborn.Release.TrySetResult(); }

    using var retry = new CancellationTokenSource(TimeSpan.FromSeconds(3));
    while (true)
    {
        try { if (await client.SendAsync(new(false), retry.Token) == 1) break; }
        catch (ModuleError error) when (error.Message == "busy") { await Task.Delay(10, retry.Token); }
    }
    Console.WriteLine($"PASS {(isEvent ? "subscriber cancellation" : "handler timeout")} retains capacity and recovers");
}

[Operation("fixture.slow", 1, "Ignores cancellation", TimeoutMs = 400)]
sealed record Slow(bool Block) : IQuery<int>;
[Operation("fixture.event", 1, "Ignores cancellation")]
sealed record Notice : IEvent;
sealed class Fixture : IAppModule
{
    public void Register(IModuleBuilder b)
    {
        b.WithIdentity("stubborn", "1");
        b.Messages.Require<Slow>().Handle<Slow, int, Stubborn>().Publish<Notice>().Subscribe<Notice, Stubborn>();
    }
}
sealed class Stubborn : IHandler<Slow, int>, ISubscriber<Notice>
{
    public static TaskCompletionSource Started = new();
    public static TaskCompletionSource Release = new();

    public async Task<int> HandleAsync(Slow request, CancellationToken ct)
    {
        if (request.Block) { Started.TrySetResult(); await Release.Task; }
        return 1;
    }

    public Task OnAsync(Notice message, CancellationToken ct)
    {
        Started.TrySetResult();
        return Release.Task;
    }
}
