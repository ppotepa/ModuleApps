using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Modules;
using Stock;

namespace Counter;

public sealed class CheckStockFeature : IFeature
{
    public void Register(IFeatureBuilder feature)
    {
        feature.WithIdentity("checkstock", "Look up a SKU through the HTTP counter.");
        feature.Messages.Require<Lookup>();
        feature.Services.AddSingleton<IModuleEndpoints, CounterApi>();
    }
}

internal sealed class CounterApi(IClient<Lookup, Balance> stock) : IModuleEndpoints
{
    public void Map(IEndpointRouteBuilder routes, IAvailability application)
        => routes.MapGet("/stock/{sku}", (string sku, CancellationToken ct) => stock.SendAsync(new(sku), ct));
}
