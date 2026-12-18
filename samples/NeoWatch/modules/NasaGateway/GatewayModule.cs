using Microsoft.Extensions.DependencyInjection;
using Modules;
using Neo;

namespace NasaGateway;

public sealed class GatewayModule(bool demo, HttpMessageHandler? transport = null) : IAppModule
{
    public const string Id = "neo.nasa-gateway";
    public const string Version = "1.1.0";

    public void Register(IModuleBuilder builder)
    {
        builder.WithIdentity(Id, Version);

        builder.Messages.Handle<FetchEarthApproaches, Approach[], Fetch>();

        builder.Services.AddSingleton(new Settings(demo, Environment.GetEnvironmentVariable("NASA_API_KEY") ?? "DEMO_KEY"));
        builder.Services.AddSingleton(_ =>
        {
            var client = transport == null ? new HttpClient() : new HttpClient(transport, false);
            client.Timeout = TimeSpan.FromSeconds(18);
            return client;
        });
    }
}
