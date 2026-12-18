namespace Modules;

/// <summary>Stable logical address supplied to a transport by the composition host.</summary>
public sealed record ModuleAddress(string ModuleId, string Scheme, string Endpoint);

/// <summary>Immutable, serialized message data shared by every transport.</summary>
public sealed record TransportEnvelope(
    Guid MessageId,
    string SourceModule,
    string TargetModule,
    string Operation,
    string CorrelationId,
    long DeadlineUnixMilliseconds,
    int Depth,
    string[] CallPath,
    byte[] Payload,
    Guid DispatchId = default, string? PartitionKey = null);

/// <summary>A successful payload or a stable application error code.</summary>
public sealed record TransportReply(byte[]? Payload = null, string? ErrorCode = null);

/// <summary>A pluggable transport for delivering a serialized module message.</summary>
public interface IModuleTransport
{
    string Scheme { get; }
    ValueTask<TransportReply> SendAsync(
        ModuleAddress destination,
        TransportEnvelope envelope,
        CancellationToken cancellationToken);
}
