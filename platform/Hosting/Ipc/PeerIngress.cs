using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Modules;
using Runtime;

namespace Modules.Hosting.Ipc;

internal sealed class PeerIngress
{
    private int httpActive;
    private readonly PeerNetwork network;
    private readonly Composition app;
    internal PeerIngress(Composition app, PeerNetwork network)
        => (this.app, this.network) = (app, network);

    internal void Map(WebApplication web, Health health, WorkerLease? lease)
    {
        web.Use(async (ctx, next) =>
        {
            var headers = ctx.Request.Headers;
            if (headers["X-Module-Release"] != network.Release ||
                !int.TryParse(headers["X-Module-Node"], out var node) || node < 0 || node > network.Workers.Length)
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            if (node == 0 && headers["X-Module-Http"] == "1")
            {
                if (!app.Ready()) { ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable; return; }
                Interlocked.Increment(ref httpActive);
                try { await next(); }
                finally { Interlocked.Decrement(ref httpActive); }
                return;
            }
            if (node == 0 && lease != null && ctx.Request.Path == "/_modules/stop" && HttpMethods.IsPost(ctx.Request.Method))
            {
                ctx.Response.OnCompleted(() => { web.Lifetime.StopApplication(); return Task.CompletedTask; });
                ctx.Response.StatusCode = 204;
                return;
            }
            if (ctx.Request.Path == "/_modules/status" && node == 0 && lease != null)
            {
                network.DirectoryView.Update(ctx.Request.Query["online"].ToString()
                    .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray());
                lease.Update(ctx.Request.Query["grant"] == "1");
                using var process = System.Diagnostics.Process.GetCurrentProcess();
                await ctx.Response.WriteAsJsonAsync(new PeerStatus(Environment.ProcessId, health.Ready, health.Results,
                    app.Local.ToDictionary(u => u.Info.Id, u => new Dictionary<string, long>(u.Traffic)),
                    app.Local.ToDictionary(u => u.Info.Id, u => new Dictionary<string, string>(u.LastTrace)),
                    app.Local.Sum(u => u.Work.Active) + Volatile.Read(ref httpActive),
                    app.Local.Sum(u => u.Work.Waiting), app.Local.Sum(u => u.Work.Peak),
                    app.Local.Max(u => u.Work.Oldest), app.Local.Sum(u => u.Work.Completed),
                    process.WorkingSet64, process.TotalProcessorTime.TotalMilliseconds));
                return;
            }
            if (ctx.Request.Path == "/_modules/send" && HttpMethods.IsPost(ctx.Request.Method))
            {
                if (ctx.Request.ContentLength is > 0 and var length && length > network.MaximumFrameBytes)
                {
                    ctx.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                    return;
                }

                var response = await Receive(ctx, node);
                var bytes = JsonSerializer.SerializeToUtf8Bytes(response);
                if (bytes.LongLength > network.MaximumFrameBytes)
                {
                    ctx.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                    return;
                }
                ctx.Response.ContentType = "application/json";
                await ctx.Response.Body.WriteAsync(bytes, ctx.RequestAborted);
                return;
            }
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        });
    }

    private async Task<TransportReply> Receive(HttpContext ctx, int node)
    {
        if (!app.Ready()) return new(ErrorCode: "unavailable");
        try
        {
            var envelope = await JsonSerializer.DeserializeAsync<TransportEnvelope>(ctx.Request.Body,
                cancellationToken: ctx.RequestAborted).ConfigureAwait(false);
            if (envelope?.Payload == null || envelope.CallPath == null) return new(ErrorCode: "invalid_payload");
            if (envelope.Payload.Length > app.Limits.MaximumBytes) return new(ErrorCode: "message_too_large");
            if (envelope.Depth != envelope.CallPath.Length ||
                app.Receiver.Resolve(envelope) is not { } receiver ||
                !app.Units.Any(unit => unit.Nodes.Contains(node) && unit.Info.Id == envelope.SourceModule && unit.Routes.Any(route =>
                    route.Kind == receiver.SourceKind && Unit.Op(route.Message).Key == envelope.Operation)))
                return new(ErrorCode: "invalid_route");

            using var trace = Telemetry.Traces.StartActivity(envelope.Operation, System.Diagnostics.ActivityKind.Consumer);
            trace?.SetTag("module.target", envelope.TargetModule);
            trace?.SetTag("module.source", envelope.SourceModule);
            trace?.SetTag("module.correlation_id", envelope.CorrelationId);
            using var scope = new CallScope(envelope, app.MaxDepth);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            deadline.CancelAfter(scope.Remaining);
            // Returning branches can reuse their existing slot in this process.
            using var dispatch = await app.Gate.EnterAsync(deadline.Token).ConfigureAwait(false);
            if (!app.Ready()) return new(ErrorCode: "unavailable");
            var address = app.Units.Single(u => u.Info.Id == envelope.TargetModule).Address;
            if (address.Scheme == RemoteExecution.Protocol)
                return await app.Transports.Resolve(address).SendAsync(address, envelope, deadline.Token);
            return await receiver.Invoke(envelope.Payload, deadline.Token).ConfigureAwait(false);
        }
        catch (ModuleError error) { return new(ErrorCode: error.Message); }
        catch (OperationCanceledException) { return new(ErrorCode: "timeout"); }
        catch (JsonException) { return new(ErrorCode: "invalid_payload"); }
        catch (Exception) { return new(ErrorCode: "internal_error"); }
    }
}
