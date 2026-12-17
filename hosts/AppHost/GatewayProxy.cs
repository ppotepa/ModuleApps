using Modules;
using Neo;
using Modules.Hosting;
using NasaGateway;
using Broker = Runtime.Ipc.PipeBroker<Neo.FetchEarthApproaches, Neo.Approach[]>;

internal sealed class GatewayProxy(Broker broker) : IAppModule
{
    internal static Task RunWorkerAsync(string pipe, bool demo)
        => Broker.ServeAsync(pipe, new GatewayModule(demo));

    internal static IAppModule Select(ModuleAppBuilder host, bool demo)
    {
        if (!host.Configuration.GetValue("IsolateGateway", false)) return new GatewayModule(demo);
        var broker = new Broker(demo);
        host.RequireAvailability(() => broker.Connected);
        return new GatewayProxy(broker);
    }

    public void Register(IModuleBuilder builder)
    {
        builder.WithIdentity(GatewayModule.Id, GatewayModule.Version);
        builder.Messages.Handle<FetchEarthApproaches, Approach[], Forward>();
        builder.Health.AddReadinessCheck<Connection>("gateway.ipc");

        builder.Services.AddSingleton(broker);
        builder.Services.AddSingleton<IHostedService>(broker);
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
