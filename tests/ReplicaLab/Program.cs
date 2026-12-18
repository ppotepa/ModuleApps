using Modules;
using Modules.Diagnostics;
using Modules.Hosting;

var builder = ModuleApp.CreateBuilder(args).UseManifest("application.json");
builder.Modules.Add<Probe>().Add<Compute>();
if (builder.Configuration.GetValue("Trace", false)) builder.UseExtension<ModuleTelemetry>();
await using var app = builder.Build();
await app.RunAsync();

[Operation("fixture.work", 1, "Run deterministic test work", TimeoutMs = 10000)]
public sealed record Work(int Delay, string PartitionKey) : IQuery<int>, IPartitionedMessage;
[Operation("fixture.fanout", 1, "Fan out")]
public sealed record Fanout : IBroadcastEvent;
[Operation("fixture.one", 1, "One subscriber")]
public sealed record One : IEvent;

public sealed class Compute : IStatelessModule
{
    public void Register(IModuleBuilder b)
    {
        b.WithIdentity("compute", "1");
        b.Messages.Handle<Work, int, Execute>().Subscribe<Fanout, Sink>().Subscribe<One, Sink>();
    }
}
public sealed class Execute : IHandler<Work,int>
{
    public async Task<int> HandleAsync(Work work, CancellationToken ct)
    {
        if (work.Delay == -1) throw new ModuleError("unavailable");
        if (work.Delay == -2) throw new ModuleError("internal_error");
        if (work.Delay == -3) await Task.Delay(TimeSpan.FromSeconds(15));
        if (work.Delay > 0) await Task.Delay(work.Delay, ct);
        return Environment.ProcessId;
    }
}
public sealed class Sink : ISubscriber<Fanout>, ISubscriber<One>
{
    public Task OnAsync(Fanout message, CancellationToken ct) => Task.CompletedTask;
    public Task OnAsync(One message, CancellationToken ct) => Task.CompletedTask;
}
public sealed class Probe : IAppModule
{
    public void Register(IModuleBuilder b)
    {
        b.WithIdentity("probe", "1");
        b.Messages.Require<Work>().Publish<Fanout>().Publish<One>();
        b.Services.AddSingleton<IModuleEndpoints,Api>();
    }
}
public sealed class Api(IClient<Work,int> client, IPublisher<Fanout> all, IPublisher<One> one) : IModuleEndpoints
{
    public void Map(IEndpointRouteBuilder routes, IAvailability application)
    {
        routes.MapGet("/run/{delay:int}/{key}", (int delay, string key, CancellationToken ct) => client.SendAsync(new(delay, key), ct));
        routes.MapPost("/all", (CancellationToken ct) => all.PublishAsync(new(), ct));
        routes.MapPost("/one", (CancellationToken ct) => one.PublishAsync(new(), ct));
    }
}
