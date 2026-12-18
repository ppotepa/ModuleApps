using Modules;


namespace Warehouse;

public sealed class WarehouseModule : IStatelessModule
{
    public void Register(IModuleBuilder builder)
    {
        builder.WithIdentity("stock.warehouse", "1.0.0");
        builder.Features.Add<LookupFeature>();
    }
}
