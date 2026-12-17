using System.Text.Json;
using Catalog;
using Dashboard;
using Ephemeris;
using Synchronization;
using Modules;
using NasaGateway;
using Runtime;
using Broker = Runtime.Ipc.PipeBroker<Neo.FetchEarthApproaches, Neo.Approach[]>;

var builder = WebApplication.CreateBuilder(args);
var demo = builder.Configuration.GetValue("Demo", false);
if (builder.Configuration["WorkerPipe"] is string pipe)
{
    await Broker.ServeAsync(pipe, new GatewayModule(demo));
    return;
}
var broker = builder.Configuration.GetValue("IsolateGateway", false) ? new Broker(demo) : null;
IApplicationModule gateway = broker == null ? new GatewayModule(demo) : new GatewayProxy(broker);
var dir = builder.Configuration["DataDir"] ?? Path.Combine(AppContext.BaseDirectory, "data");
using var composition = new Composition(
    new CatalogModule(Path.Combine(dir, demo ? "demo.db" : "neo.db"), demo ? "demo" : "NASA NeoWs"),
    gateway, new EphemerisModule(demo),
    new SynchronizationModule(builder.Configuration.GetValue("Prefetch", true)), new DashboardModule());
var manifest = Path.Combine(AppContext.BaseDirectory, "application.json");
composition.Build(JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(manifest))!);
if (builder.Configuration["Export"] is string output)
{
    composition.Export(output);
    if (builder.Configuration["VerifyContracts"] is string path)
    {
        try { Compatibility.Verify(path, output); }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine(ex.Message);
            Environment.ExitCode = 1;
        }
    }
    return;
}
var health = new Health(composition, () => broker?.Connected ?? true);
composition.Ready = () => health.Ready;
builder.Services.AddHostedService(_ => health);
foreach (var worker in composition.Extensions<IHostedService>()) builder.Services.AddSingleton<IHostedService>(worker);
var app = builder.Build();
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path;
    if (path == "/livez" || path == "/readyz" || path == "/startupz" || path == "/healthz" || path == "/healthz/modules")
    {
        await next();
        return;
    }
    try
    {
        if (!health.Ready) throw new ModuleError("unavailable");
        await next();
    }
    catch (Exception ex) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested)
    {
        string code = ex switch { ModuleError m => m.Message, OperationCanceledException => "timeout", _ => "internal_error" };
        ctx.Response.StatusCode = code switch
        {
            "invalid_range" => 400,
            "busy" => 409,
            "timeout" => 504,
            "unavailable" or "storage_unavailable" => 503,
            "nasa_rate_limit" or "retry_later" => 429,
            "internal_error" => 500,
            _ => 502
        };
        await ctx.Response.WriteAsJsonAsync(new { code });
    }
});
static IResult Status(bool ok) => Results.Json(new { ok }, statusCode: ok ? 200 : 503);
app.MapGet("/livez", () => Status(health.Live));
app.MapGet("/startupz", () => Status(health.Started));
app.MapGet("/readyz", () => Status(health.Ready));
app.MapGet("/healthz", () => Status(health.Ready));
app.MapGet("/healthz/modules", (HttpContext ctx) =>
{
    var ip = ctx.Connection.RemoteIpAddress;
    if (ip == null || !System.Net.IPAddress.IsLoopback(ip)) return Results.NotFound();
    return Results.Json(health.Details());
});
foreach (var mapper in composition.Extensions<IModuleEndpoints>()) mapper.Map(app, composition);
await app.RunAsync();
