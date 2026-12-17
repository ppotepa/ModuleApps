using Catalog;
using Dashboard;
using Ephemeris;
using Modules.Hosting;
using Synchronization;

var builder = ModuleApp.CreateBuilder(args)
    .UseManifest("application.json")
    .UseErrorStatus(HttpErrors.Status);
var config = builder.Configuration;
var demo = config.GetValue("Demo", false);
if (config["WorkerPipe"] is string pipe)
{
    await GatewayProxy.RunWorkerAsync(pipe, demo);
    return;
}

var dir = config["DataDir"] ?? Path.Combine(AppContext.BaseDirectory, "data");

builder.Modules
    .Add(new CatalogModule(Path.Combine(dir, demo ? "demo.db" : "neo.db"), demo ? "demo" : "NASA NeoWs"))
    .Add(GatewayProxy.Select(builder, demo))
    .Add(new EphemerisModule(demo))
    .Add(new SynchronizationModule(config.GetValue("Prefetch", true)))
    .Add<DashboardModule>();

await using var app = builder.Build();
await app.RunAsync();
