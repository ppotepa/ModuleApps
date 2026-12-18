using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Modules;
using Stock;

namespace Counter;

public sealed class CounterModule : IAppModule
{
    public void Register(IModuleBuilder builder)
    {
        builder.WithIdentity("stock.counter", "1.0.0");
        builder.Messages.Require<Lookup>();
        builder.Services.AddSingleton<IModuleEndpoints, CounterApi>();
    }
}

internal sealed class CounterApi(IClient<Lookup, Balance> stock) : IModuleEndpoints
{
    public void Map(IEndpointRouteBuilder routes, IAvailability application)
        => routes.MapGet("/stock/{sku}", (string sku, CancellationToken ct) => stock.SendAsync(new(sku), ct));
}
