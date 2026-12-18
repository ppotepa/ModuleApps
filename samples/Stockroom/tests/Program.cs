using ModuleTesting;
using Warehouse;
using Stock;

using var app = new ModuleTest(new WarehouseModule());
await app.StartAsync();
foreach (var (sku, units) in new[] { ("A12", 14), ("Missing", 0) })
    if (await app.SendAsync<Lookup, Balance>(new(sku)) != new Balance(sku, units))
        throw new InvalidOperationException($"Unexpected balance for {sku}");
Console.WriteLine("PASS Stockroom warehouse balances");
