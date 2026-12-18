namespace Modules;

public sealed class InProcessTransport : IModuleTransport
{
    private readonly Dictionary<(string Module, string Operation), Func<byte[], CancellationToken, Task<TransportReply>>> routes = [];
    public string Scheme => "inproc";

    public void Register(string module, string operation, Func<byte[], CancellationToken, Task<TransportReply>> receive)
        => routes.Add((module, operation), receive);

    public async ValueTask<TransportReply> SendAsync(ModuleAddress destination, TransportEnvelope envelope,
        CancellationToken cancellationToken)
    {
        if (destination.ModuleId != envelope.TargetModule) throw new ModuleError("invalid_route");
        var receiver = routes.GetValueOrDefault((destination.ModuleId, envelope.Operation)) ?? throw new ModuleError("invalid_route");
        return await receiver.Invoke(envelope.Payload, cancellationToken).ConfigureAwait(false);
    }

}
