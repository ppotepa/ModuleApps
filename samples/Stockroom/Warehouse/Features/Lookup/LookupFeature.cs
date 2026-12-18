using Modules;
using Stock;

namespace Warehouse;

public sealed class LookupFeature : IStatelessFeature
{
    public void Register(IFeatureBuilder feature)
    {
        feature.WithIdentity("lookup", "Read the available quantity for a SKU.");
        feature.Messages.Handle<Lookup, Balance, FindStock>();
    }
}

internal sealed class FindStock : QueryHandler<Lookup, Balance>
{
    protected override Task<Balance> ExecuteAsync(Lookup query, CancellationToken ct)
        => Task.FromResult(new Balance(query.Sku, query.Sku == "A12" ? 14 : 0));
}
