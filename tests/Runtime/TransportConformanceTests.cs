using System.Text;
using System.Text.Json;
using Modules;
using Runtime;

internal static class TransportConformanceTests
{
    internal static async Task Run()
    {
        await InProcessMessagesAreCopiedAndSizeBounded();
        await CustomTransportCanReplaceAnInProcessRoute();
        await ExcessQueueIsRejected();
        Console.WriteLine("PASS local/custom transport conformance and bounded queue");
    }

    private static async Task InProcessMessagesAreCopiedAndSizeBounded()
    {
        using var app = Build(new CopyModule());
        var client = app.Extensions<IClient<CopyRequest, string>>().Single();
        var request = new CopyRequest(new string('x', 8 * 1024 * 1024 + 1));
        try
        {
            await client.SendAsync(request, CancellationToken.None);
            throw new InvalidOperationException("Oversized local request was accepted");
        }
        catch (ModuleError error) when (error.Message == "message_too_large") { }

        var valid = new CopyRequest("original");
        var result = await client.SendAsync(valid, CancellationToken.None);
        if (valid.Value != "original" || result != "original:handled")
            throw new InvalidOperationException("Local dispatch did not preserve serialization copy semantics");
    }

    private static async Task CustomTransportCanReplaceAnInProcessRoute()
    {
        using var app = Build(new CopyModule());
        var transport = new ReplyTransport();
        app.Transports.Add(transport);
        app.SetEndpoint(new ModuleAddress("transport.copy", transport.Scheme, "same-process"));

        var request = new CopyRequest("wire-copy");
        var result = await app.Extensions<IClient<CopyRequest, string>>().Single()
            .SendAsync(request, CancellationToken.None);
        if (result != "custom-reply" || transport.Calls != 1 ||
            transport.LastEnvelope?.TargetModule != "transport.copy" ||
            Encoding.UTF8.GetString(transport.LastEnvelope.Payload) != "{\"Value\":\"wire-copy\"}")
            throw new InvalidOperationException("A custom transport did not receive and answer the serialized envelope");
    }

    private static async Task ExcessQueueIsRejected()
    {
        using var app = Build(new GateModule());
        var client = app.Extensions<IClient<GateRequest, int>>().Single();
        var accepted = Enumerable.Range(0, 32 + 256)
            .Select(_ => client.SendAsync(new(), CancellationToken.None)).ToArray();
        await GateHandler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        try
        {
            await client.SendAsync(new(), CancellationToken.None);
            throw new InvalidOperationException("Dispatch gate accepted work beyond its configured bound");
        }
        catch (ModuleError error) when (error.Message == "busy") { }
        finally { GateHandler.Release.TrySetResult(); }

        await Task.WhenAll(accepted).WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static Composition Build(IAppModule module)
    {
        var app = new Composition(module);
        app.Build(new() { [module is CopyModule ? "transport.copy" : "transport.gate"] = "1" });
        app.Ready = () => true;
        return app;
    }

    [Operation("test.transport.copy", 1, "Copy and payload limit")]
    private sealed class CopyRequest : IQuery<string>
    {
        public CopyRequest() { }
        public CopyRequest(string value) => Value = value;
        public string Value { get; set; } = "";
    }

    private sealed class CopyModule : IAppModule
    {
        public void Register(IModuleBuilder builder)
        {
            builder.WithIdentity("transport.copy", "1");
            builder.Messages.Handle<CopyRequest, string, CopyHandler>().Require<CopyRequest>();
        }
    }

    private sealed class CopyHandler : IHandler<CopyRequest, string>
    {
        public Task<string> HandleAsync(CopyRequest request, CancellationToken ct)
        {
            request.Value += ":handled";
            return Task.FromResult(request.Value);
        }
    }

    [Operation("test.transport.gate", 1, "Bound active and queued calls", TimeoutMs = 10000)]
    private sealed record GateRequest : IQuery<int>;

    private sealed class GateModule : IAppModule
    {
        public void Register(IModuleBuilder builder)
        {
            builder.WithIdentity("transport.gate", "1");
            builder.Messages.Handle<GateRequest, int, GateHandler>().Require<GateRequest>();
        }
    }

    private sealed class GateHandler : IHandler<GateRequest, int>
    {
        internal static readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private static int active;

        public async Task<int> HandleAsync(GateRequest request, CancellationToken ct)
        {
            if (Interlocked.Increment(ref active) >= 32) Started.TrySetResult();
            try { await Release.Task.WaitAsync(ct); return 1; }
            finally { Interlocked.Decrement(ref active); }
        }
    }

    private sealed class ReplyTransport : IModuleTransport
    {
        public string Scheme => "conformance";
        internal int Calls { get; private set; }
        internal TransportEnvelope? LastEnvelope { get; private set; }

        public ValueTask<TransportReply> SendAsync(ModuleAddress destination,
            TransportEnvelope envelope, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            LastEnvelope = envelope;
            return ValueTask.FromResult(new TransportReply(JsonSerializer.SerializeToUtf8Bytes("custom-reply")));
        }
    }
}
