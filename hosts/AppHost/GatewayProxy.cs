using Modules;
using Neo;
using Runtime.Ipc;
using Broker = Runtime.Ipc.PipeBroker<Neo.FetchEarthApproaches, Neo.Approach[]>;

[AppModule("neo.nasa-gateway", "1.1.0")]
[Handles<FetchEarthApproaches, Approach[], Forward>]
[ReadinessCheck<Connection>("gateway.ipc")]
internal sealed class GatewayProxy(Broker broker) : AppModule
{
    public override void Configure(IServiceCollection services)
    {
        services.AddSingleton(broker);
        services.AddSingleton<IHostedService>(broker);
    }
}

internal sealed class Forward(Broker broker) : IHandler<FetchEarthApproaches, Approach[]>
{
    public Task<Approach[]> HandleAsync(FetchEarthApproaches request, CancellationToken ct)
        => broker.HandleAsync(request, ct);
}
internal sealed class Connection(Broker broker) : IReadinessCheck
{
    public Task<CheckResult> CheckAsync(CancellationToken ct) => broker.CheckAsync(ct);
}
