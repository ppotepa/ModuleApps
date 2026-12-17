using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Modules;
using Neo;

namespace Dashboard;

[AppModule("neo.dashboard", "2.0.0")]
[Requires<GetApproaches>]
[Requires<EnsureCoverage>]
[Requires<GetEncounter>]
[Requires<GetTrack>]
[Requires<GetTrajectory>]
[Requires<GetOrbit>]
[Requires<RefreshApproaches>]
[Subscribes<ApproachesChanged, Changes>]
public sealed class DashboardModule : AppModule
{
    public override void Configure(IServiceCollection services)
    {
        services.AddSingleton<Signal>();
        services.AddSingleton<IModuleEndpoints, Endpoints>();
    }
}
internal sealed class Signal { public long Version; }
internal sealed class Changes(Signal signal) : ISubscriber<ApproachesChanged>
{
    public Task OnAsync(ApproachesChanged message, CancellationToken ct)
    {
        Interlocked.Increment(ref signal.Version);
        return Task.CompletedTask;
    }
}

internal sealed class Endpoints(Signal signal, IClient<GetEncounter, Encounter> encounter,
    IClient<GetTrajectory, Trajectory> trajectory, IClient<GetApproaches, ApproachesResult> read,
    IClient<EnsureCoverage, long> ensure, IClient<GetTrack, Track> track,
    IClient<GetOrbit, Orbit> orbit, IClient<RefreshApproaches, long> refresh) : IModuleEndpoints
{
    public void Map(IEndpointRouteBuilder routes, IAvailability application)
    {

        routes.MapGet("/", () => Results.Stream(typeof(Endpoints).Assembly.GetManifestResourceStream("Dashboard.index.html")!, "text/html; charset=utf-8"));
        foreach (var file in new[] { "style.css", "app.js" })
            routes.MapGet("/" + file, () => Results.Stream(typeof(Endpoints).Assembly.GetManifestResourceStream("Dashboard." + file)!,
                file.EndsWith(".js") ? "text/javascript" : "text/css"));
        routes.MapPost("/api/ensure", (EnsureCoverage range, CancellationToken ct) => ensure.SendAsync(range, ct));
        routes.MapGet("/api/{view:regex(^(track|orbit|encounter|trajectory)$)}", async (string view, string id, DateTimeOffset at, CancellationToken ct) =>
        {
            var day = DateOnly.FromDateTime(at.UtcDateTime);
            var data = await read.SendAsync(new(day, day), ct);
            if (!data.Items.Any(a => a.ObjectId == id && a.AtUtc == at)) return Results.NotFound();
            if (view == "encounter") return Results.Ok(await encounter.SendAsync(new(id, at), ct));
            if (view == "trajectory") return Results.Ok(await trajectory.SendAsync(new(id, at), ct));
            if (view == "orbit") return Results.Ok(await orbit.SendAsync(new(id, at), ct));
            var legacy = await track.SendAsync(new(id, at), ct);
            var positions = await encounter.SendAsync(new(id, at), ct);
            return Results.Ok(new
            {
                legacy.Asteroid,
                legacy.Moon,
                moonOrbit = positions.MoonOrbit.Select(p =>
                new[] { p.PositionKm.X, p.PositionKm.Y, p.PositionKm.Z })
            });
        });
        routes.MapGet("/api/approaches", (DateOnly from, DateOnly to, CancellationToken ct) =>
            read.SendAsync(new(from, to), ct));
        routes.MapPost("/api/refresh", (RefreshApproaches range, CancellationToken ct) => refresh.SendAsync(range, ct));
        routes.MapGet("/api/events", async (HttpContext ctx) =>
        {
            var ct = ctx.RequestAborted;
            ctx.Response.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            long last = -1;
            while (application.Ready && !ct.IsCancellationRequested)
            {
                var version = Interlocked.Read(ref signal.Version);
                await ctx.Response.WriteAsync(version == last ? ": ping\n\n" : $"data: {version}\n\n", ct);
                await ctx.Response.Body.FlushAsync(ct);
                last = version;
                await Task.Delay(1500, ct);
            }
        });
    }
}
