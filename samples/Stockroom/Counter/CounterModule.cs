using Modules;

namespace Counter;

public sealed class CounterModule : IAppModule
{
    public void Register(IModuleBuilder builder)
        => builder.WithIdentity("stock.counter", "1.0.0").Features.Add<CheckStockFeature>();
}
