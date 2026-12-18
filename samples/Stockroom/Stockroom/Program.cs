using Counter;
using Modules.Hosting;
using Warehouse;

var builder = ModuleApp.CreateBuilder(args).UseManifest("application.json");
builder.Modules.Add<CounterModule>().Required().Add<WarehouseModule>().Required();
await using var app = builder.Build();
await app.RunAsync();
