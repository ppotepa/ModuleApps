using Modules;

namespace Runtime;

// IPC and in-process dispatch share the same operation table and execution path.
internal sealed class InProcessTransport : IModuleTransport
{
    public string Scheme => "inproc";
    private readonly Dictionary<(string Module, string Operation), IReceiver> receivers = [];

    internal InProcessTransport(Composition app)
    {
        foreach (var unit in app.Local)
        foreach (var route in unit.Routes.Where(r => r.Kind is "handles" or "subscribes"))
        {
            var key = (unit.Info.Id, Unit.Op(route.Message).Key);
            var receiverType = route.Kind == "handles"
                ? typeof(Handler<,>).MakeGenericType(route.Message, Unit.Reply(route.Message)!)
                : typeof(Subscriber<>).MakeGenericType(route.Message);
            var receiver = route.Kind == "handles"
                ? Activator.CreateInstance(receiverType, app, unit)!
                : Activator.CreateInstance(receiverType, unit)!;
            receivers.TryAdd(key, (IReceiver)receiver);
        }
    }

    internal IReceiver? Resolve(TransportEnvelope message)
        => receivers.GetValueOrDefault((message.TargetModule, message.Operation));

    public async ValueTask<TransportReply> SendAsync(ModuleAddress destination, TransportEnvelope envelope,
        CancellationToken cancellationToken)
    {
        if (destination.ModuleId != envelope.TargetModule) throw new ModuleError("invalid_route");
        var receiver = Resolve(envelope) ?? throw new ModuleError("invalid_route");
        return await receiver.Invoke(envelope.Payload, cancellationToken).ConfigureAwait(false);
    }

    internal interface IReceiver
    {
        string SourceKind { get; }
        Task<TransportReply> Invoke(byte[] payload, CancellationToken ct);
    }

    private sealed class Handler<Q, T>(Composition composition, Unit unit) : IReceiver where Q : IRequest<T>
    {
        public string SourceKind => "requires";

        public async Task<TransportReply> Invoke(byte[] payload, CancellationToken ct)
        {
            var request = MessageCodec.Decode<Q>(payload);
            var response = await Client<Q, T>.HandleAsync(composition, unit, request, ct).ConfigureAwait(false);
            return new(MessageCodec.Encode(response, composition.Limits));
        }
    }

    private sealed class Subscriber<E>(Unit unit) : IReceiver where E : IEvent
    {
        public string SourceKind => "publishes";

        public async Task<TransportReply> Invoke(byte[] payload, CancellationToken ct)
        {
            var message = MessageCodec.Decode<E>(payload);
            await Publisher<E>.DeliverAsync(unit, CallScope.Current!.Source, message, ct).ConfigureAwait(false);
            return new();
        }
    }
}
