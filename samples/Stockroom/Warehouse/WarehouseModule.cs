using Modules;
using Stock;

namespace Warehouse;

public sealed class WarehouseModule : IStatelessModule
{
    public void Register(IModuleBuilder builder)
    {
        builder.WithIdentity("stock.warehouse", "1.0.0");
        builder.Messages.Handle<Lookup, Balance, FindStock>();
    }
}

internal sealed class FindStock : QueryHandler<Lookup, Balance>
{
    protected override Task<Balance> ExecuteAsync(Lookup query, CancellationToken ct)
        => Task.FromResult(new Balance(query.Sku, query.Sku == "A12" ? 14 : 0));
}
