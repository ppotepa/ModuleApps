using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Runtime;

namespace Modules.Hosting;

internal static class HttpPipeline
{
    internal static void Map(WebApplication app, Composition composition, Health health, Func<string, int> errorStatus)
    {
        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers["X-Correlation-ID"] = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? ctx.TraceIdentifier;
            var path = ctx.Request.Path;
            if (path == "/healthz/instances" || path == "/healthz/dashboard" || path.StartsWithSegments("/_admin") || path == "/livez" || path == "/readyz" || path == "/startupz" || path == "/healthz" || path == "/healthz/modules" || path == "/healthz/flows")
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
                ctx.Response.StatusCode = errorStatus(code);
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
        app.MapGet("/healthz/flows", (HttpContext ctx) =>
        {
            var ip = ctx.Connection.RemoteIpAddress;
            if (ip == null || !System.Net.IPAddress.IsLoopback(ip)) return Results.NotFound();
            return Results.Content(FlowView.Render(composition, health), "text/html; charset=utf-8");
        });
        foreach (var mapper in composition.Extensions<IModuleEndpoints>()) mapper.Map(app, composition);
    }
}
