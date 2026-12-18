using Catalog;
using Dashboard;
using Ephemeris;
using Modules.Hosting;
using Synchronization;
using NasaGateway;

var builder = ModuleApp.CreateBuilder(args)
    .UseManifest("application.json")
    .UseErrorStatus(HttpErrors.Codes);
var config = builder.Configuration;
var demo = config.GetValue("Demo", false);
if (config.GetValue("IsolateGateway", false)) builder.Isolate(GatewayModule.Id);

var dir = config["DataDir"] ?? Path.Combine(AppContext.BaseDirectory, "data");

builder.Modules
    .AddConfigured<CatalogModule>(Path.GetFullPath(Path.Combine(dir, demo ? "demo.db" : "neo.db")), demo ? "demo" : "NASA NeoWs")
    .AddConfigured<GatewayModule>(demo).WithSecret("NASA_API_KEY")
    .AddConfigured<EphemerisModule>(demo).Optional()
    .AddConfigured<SynchronizationModule>(config.GetValue("Prefetch", true)).Optional()
    .Add<DashboardModule>().Required();

await using var app = builder.Build();
await app.RunAsync();
