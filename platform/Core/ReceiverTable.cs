using Modules;

namespace Runtime;

// IPC and in-process dispatch share the same operation table and execution path.
internal sealed class ReceiverTable
{
    internal InProcessTransport Local { get; } = new();
    private readonly Dictionary<(string Module, string Operation), IReceiver> receivers = [];

    internal ReceiverTable(Composition app)
    {
        foreach (var unit in app.Local)
        foreach (var route in unit.Routes.Where(r => r.Kind is "handles" or "subscribes"))
        {
            var key = (unit.Info.Id, Unit.Op(route.Message).Key);
            var receiverType = route.Kind == "handles"
                ? typeof(Handler<,>).MakeGenericType(route.Message, Unit.Reply(route.Message)!)
                : typeof(Subscriber<>).MakeGenericType(route.Message);
            var receiver = (IReceiver)Activator.CreateInstance(receiverType, app, unit)!;
            if (receivers.TryAdd(key, receiver)) Local.Register(key.Id, key.Key, receiver.Invoke);
        }
    }

    internal IReceiver? Resolve(TransportEnvelope message)
        => receivers.GetValueOrDefault((message.TargetModule, message.Operation));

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

    private sealed class Subscriber<E>(Composition composition, Unit unit) : IReceiver where E : IEvent
    {
        public string SourceKind => "publishes";

        public async Task<TransportReply> Invoke(byte[] payload, CancellationToken ct)
        {
            var message = MessageCodec.Decode<E>(payload);
            return await composition.Gate.RunAsync(() => unit.Work.Run(Unit.Op(typeof(E)).Key, async () =>
            {
                await Publisher<E>.DeliverAsync(unit, CallScope.Current!.Source, message, ct).ConfigureAwait(false);
                return new TransportReply();
            }, ct), ct).ConfigureAwait(false);
        }
    }
}
