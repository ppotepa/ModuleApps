using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Modules;

namespace Runtime;

internal static class Telemetry
{
    internal static readonly ActivitySource Traces = new("AppModules");
    private static readonly Meter Meter = new("AppModules");
    internal static readonly Counter<long> Failures = Meter.CreateCounter<long>("module.failures");
    internal static readonly UpDownCounter<long> Active = Meter.CreateUpDownCounter<long>("module.active");
    internal static readonly Counter<long> Completions = Meter.CreateCounter<long>("module.completed");
    internal static readonly Counter<long> Retries = Meter.CreateCounter<long>("module.retries");
    internal static readonly Counter<long> Restarts = Meter.CreateCounter<long>("module.restarts");
    internal static readonly Counter<long> Rejections = Meter.CreateCounter<long>("module.rejections");
    internal static readonly Histogram<double> Latency = Meter.CreateHistogram<double>("module.duration", "ms");
}

internal sealed class Client<Q, T>(Composition app, string source = "host") : IClient<Q, T>
    where Q : IRequest<T>
{
    private static readonly OperationAttribute Operation = Unit.Op(typeof(Q));

    public async Task<T> SendAsync(Q request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!app.Ready()) throw new ModuleError("unavailable");
        if (!app.Handlers.TryGetValue(typeof(Q), out var target)) throw new ModuleError("invalid_route");

        using var trace = Telemetry.Traces.StartActivity(Operation.Key) ?? new Activity(Operation.Key).Start();
        using var scope = new CallScope(source, Operation, app.MaxDepth);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(scope.Remaining);
        var started = Stopwatch.GetTimestamp();
        IDisposable? dispatch = null;

        try
        {
            if (scope.IsRoot) dispatch = await app.Gate.EnterAsync(limit.Token).ConfigureAwait(false);
            var requestBytes = MessageCodec.Encode(request, app.Limits);
            var envelope = EnvelopeFactory.Create(source, target.Info.Id, requestBytes, Operation)
                with { PartitionKey = (request as IPartitionedMessage)?.PartitionKey };
            var result = await app.Transports.Resolve(target.Address)
                .SendAsync(target.Address, envelope, limit.Token).ConfigureAwait(false);
            if (result.ErrorCode is { } error) throw new ModuleError(error);
            if (result.Payload == null) throw new ModuleError("invalid_payload");
            if (result.Payload.Length > app.Limits.MaximumBytes) throw new ModuleError("message_too_large");
            return MessageCodec.Decode<T>(result.Payload);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            trace?.SetStatus(ActivityStatusCode.Error, "timeout");
            throw new ModuleError("timeout");
        }
        catch (OperationCanceledException) { throw; }
        catch (ModuleError ex)
        {
            Telemetry.Failures.Add(1, new KeyValuePair<string, object?>("operation", Operation.Key));
            trace?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }
        catch (Exception)
        {
            trace?.SetStatus(ActivityStatusCode.Error, "internal_error");
            throw new ModuleError("internal_error");
        }
        finally
        {
            dispatch?.Dispose();
            Telemetry.Latency.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                new KeyValuePair<string, object?>("operation", Operation.Key));
        }
    }

    internal static async Task<T> HandleAsync(Composition app, Unit target, Q request, CancellationToken ct)
    {
        try
        {
            if (!target.Available) throw new ModuleError("unavailable");
            target.Record(CallScope.Current?.Source ?? "host", Operation.Key);
            foreach (var validator in target.Services.GetServices<IValidator<Q>>()) validator.Validate(request);
            Next<T> invoke = token => target.Services.GetRequiredService<IHandler<Q, T>>().HandleAsync(request, token);
            foreach (var behavior in target.Services.GetServices<IPipelineBehavior<Q, T>>().Reverse())
            {
                var next = invoke;
                invoke = token => behavior.InvokeAsync(request, next, token);
            }
            return await app.Gate.RunAsync(() => target.Work.Run(Operation.Key, () => invoke(ct), ct), ct).ConfigureAwait(false);
        }
        catch (ModuleError) { throw; }
        catch (OperationCanceledException) { throw; }
        catch { throw new ModuleError("internal_error"); }
    }
}

internal static class EnvelopeFactory
{
    internal static TransportEnvelope Create(string source, string target, byte[] payload,
        OperationAttribute operation)
    {
        var context = CallScope.Current ?? throw new ModuleError("invalid_route");
        return new(context.MessageId, source, target, operation.Key, context.TraceId,
            context.Deadline, context.Path.Length, context.Path, payload, context.DispatchId);
    }
}
