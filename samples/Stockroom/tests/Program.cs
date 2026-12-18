using ModuleTesting;
using Warehouse;
using Stock;

if (args.Length != 0 && args is not ["--feature", "stock.warehouse/lookup"])
    throw new ArgumentException("Unknown test selection");
using var feature = ModuleTest.ForFeature<LookupFeature>();
await feature.StartAsync();
if (await feature.SendAsync<Lookup, Balance>(new("A12")) != new Balance("A12", 14))
    throw new InvalidOperationException("Isolated lookup failed");
Console.WriteLine("PASS isolated LookupFeature");

if (args.Length != 0) return;

using var app = new ModuleTest(new WarehouseModule());
await app.StartAsync();
foreach (var (sku, units) in new[] { ("A12", 14), ("Missing", 0) })
    if (await app.SendAsync<Lookup, Balance>(new(sku)) != new Balance(sku, units))
        throw new InvalidOperationException($"Unexpected balance for {sku}");
Console.WriteLine("PASS Stockroom warehouse balances");
