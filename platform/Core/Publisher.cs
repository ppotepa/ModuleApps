using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Modules;

namespace Runtime;

internal sealed class Publisher<E>(Composition app, string source) :
    IPublisher<E>, IRecipientPublisher<E> where E : IEvent
{
    public IReadOnlyList<string> Recipients => app.Subscribers.TryGetValue(typeof(E), out var units)
        ? units.Select(unit => unit.Info.Id).ToArray()
        : [];

    public async Task PublishAsync(E message, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!app.Ready()) throw new ModuleError("unavailable");
        var recipients = Recipients;
        var operation = Unit.Op(typeof(E));
        using var scope = new CallScope(source, operation, app.MaxDepth, 2000);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(scope.Remaining);
        IDisposable? dispatch = null;

        var payload = MessageCodec.Encode(message, app.Limits);
        var failed = false;
        try
        {
            if (scope.IsRoot) dispatch = await app.Gate.EnterAsync(timeout.Token).ConfigureAwait(false);
            foreach (var recipient in recipients)
            {
                timeout.Token.ThrowIfCancellationRequested();
                try
                {
                    await DeliverToAsync(recipient, payload, operation, timeout.Token, (message as IPartitionedMessage)?.PartitionKey).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new ModuleError("timeout");
                }
                catch (OperationCanceledException) { throw; }
                catch { failed = true; }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ModuleError("timeout"); }
        finally { dispatch?.Dispose(); }
        if (failed) throw new ModuleError("delivery_failed");
    }

    public async Task PublishToAsync(string recipient, E message, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!app.Ready()) throw new ModuleError("unavailable");
        if (!app.Subscribers.TryGetValue(typeof(E), out var subscribers))
            throw new ModuleError("invalid_route");
        var target = subscribers.SingleOrDefault(unit => unit.Info.Id == recipient)
            ?? throw new ModuleError("invalid_route");
        var operation = Unit.Op(typeof(E));
        using var trace = Telemetry.Traces.StartActivity(operation.Key) ?? new Activity(operation.Key).Start();
        using var scope = new CallScope(source, operation, app.MaxDepth, 2000);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(scope.Remaining);
        var payload = MessageCodec.Encode(message, app.Limits);
        IDisposable? dispatch = null;
        try
        {
            if (scope.IsRoot) dispatch = await app.Gate.EnterAsync(timeout.Token).ConfigureAwait(false);
            await DeliverToAsync(target, payload, operation, timeout.Token, (message as IPartitionedMessage)?.PartitionKey).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            trace?.SetStatus(ActivityStatusCode.Error, "timeout");
            throw new ModuleError("timeout");
        }
        catch (Exception error)
        {
            trace?.SetStatus(ActivityStatusCode.Error, error.GetType().Name);
            throw;
        }
        finally { dispatch?.Dispose(); }
    }

    private async Task DeliverToAsync(string recipient, byte[] payload,
        OperationAttribute operation, CancellationToken ct, string? partition)
    {
        if (!app.Subscribers.TryGetValue(typeof(E), out var subscribers)) throw new ModuleError("invalid_route");
        var target = subscribers.SingleOrDefault(unit => unit.Info.Id == recipient)
            ?? throw new ModuleError("invalid_route");
        await DeliverToAsync(target, payload, operation, ct, partition).ConfigureAwait(false);
    }

    private async Task DeliverToAsync(Unit target, byte[] payload,
        OperationAttribute operation, CancellationToken ct, string? partition)
    {
        var envelope = EnvelopeFactory.Create(source, target.Info.Id, payload, operation) with { PartitionKey = partition };
        var reply = await app.Transports.Resolve(target.Address).SendAsync(target.Address, envelope, ct)
            .ConfigureAwait(false);
        if (reply.ErrorCode is { } error) throw new ModuleError(error);
        if (reply.Payload is not null) throw new ModuleError("invalid_payload");
    }

    internal static async Task DeliverAsync(Unit unit, string source, E message, CancellationToken ct)
    {
        if (!unit.Available) throw new ModuleError("unavailable");
        unit.Record(source, Unit.Op(typeof(E)).Key);
        try
        {
            foreach (var subscriber in unit.Services.GetServices<ISubscriber<E>>())
                await subscriber.OnAsync(message, ct).ConfigureAwait(false);
        }
        catch (ModuleError) { throw; }
        catch (OperationCanceledException) { throw; }
        catch { throw new ModuleError("internal_error"); }
    }
}
