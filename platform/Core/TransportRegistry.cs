using System.Collections.Concurrent;
using Modules;

namespace Runtime;

/// <summary>Resolves replaceable transports by the scheme of a module endpoint.</summary>
public sealed class ModuleTransportRegistry
{
    private readonly ConcurrentDictionary<string, IModuleTransport> transports =
        new(StringComparer.OrdinalIgnoreCase);

    public ModuleTransportRegistry Add(IModuleTransport transport)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentException.ThrowIfNullOrWhiteSpace(transport.Scheme);
        if (!transports.TryAdd(transport.Scheme, transport))
            throw new InvalidOperationException($"A transport for '{transport.Scheme}' is already registered");
        return this;
    }

    public IModuleTransport Resolve(ModuleAddress address)
        => transports.TryGetValue(address.Scheme, out var transport)
            ? transport
            : throw new ModuleError("transport_unavailable");
}

public sealed record MessageLimits(int MaximumBytes = 8 * 1024 * 1024,
    int MaximumConcurrency = 32, int MaximumQueued = 256)
{
    public void Validate()
    {
        if (MaximumBytes < 1024 || MaximumConcurrency < 1 || MaximumQueued < 0)
            throw new ArgumentOutOfRangeException(nameof(MessageLimits), "Invalid message limits");
    }
}
