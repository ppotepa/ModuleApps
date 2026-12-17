using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Modules;

namespace Runtime;

internal static class Telemetry
{
    internal static readonly ActivitySource Traces = new("AppModules");
    private static readonly Meter Meter = new("AppModules");
    internal static readonly Histogram<double> Latency = Meter.CreateHistogram<double>("module.duration", "ms");
}

internal sealed class Client<Q, T>(Composition app) : IClient<Q, T> where Q : IRequest<T>
{
    private static readonly OperationAttribute Operation = Unit.Op(typeof(Q));
    public async Task<T> SendAsync(Q request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!app.Ready()) throw new ModuleError("unavailable");
        var target = app.Handlers[typeof(Q)];
        var services = target.Services;
        using var trace = Telemetry.Traces.StartActivity(Operation.Key);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Operation.TimeoutMs);
        var started = Stopwatch.GetTimestamp();
        try
        {
            foreach (var validator in services.GetServices<IValidator<Q>>()) validator.Validate(request);
            Next<T> invoke = token => services.GetRequiredService<IHandler<Q, T>>().HandleAsync(request, token);
            foreach (var behavior in services.GetServices<IPipelineBehavior<Q, T>>().Reverse())
            {
                var next = invoke;
                invoke = token => behavior.InvokeAsync(request, next, token);
            }
            return await invoke(limit.Token).WaitAsync(limit.Token);
        }
        catch (Exception ex)
        {
            trace?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            throw;
        }
        finally
        {
            Telemetry.Latency.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                new KeyValuePair<string, object?>("operation", Operation.Key));
        }
    }
}

internal sealed class Publisher<E>(Composition app) : IPublisher<E> where E : IEvent
{
    public async Task PublishAsync(E message, CancellationToken ct)
    {
        foreach (var unit in app.Subscribers[typeof(E)])
            foreach (var subscriber in unit.Services.GetServices<ISubscriber<E>>())
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                try { await subscriber.OnAsync(message, timeout.Token).WaitAsync(timeout.Token); }
                catch (Exception e) { Console.Error.WriteLine($"Notification {typeof(E).Name} to {unit.Info.Id}: {e.GetType().Name}"); }
            }
    }
}
