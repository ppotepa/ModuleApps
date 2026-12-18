using Modules;

namespace Stock;

[Operation("stock.lookup", 1, "Units on hand for a SKU. Unknown SKUs return zero.")]
public sealed record Lookup(string Sku) : IQuery<Balance>;

public sealed record Balance(string Sku, int Units);
