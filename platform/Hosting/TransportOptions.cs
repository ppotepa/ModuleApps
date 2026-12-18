using Runtime;

namespace Modules.Hosting;

/// <summary>Custom routes originating in the product host. Transport lifetime belongs to the caller.</summary>
public sealed class TransportOptions
{
    private readonly List<IModuleTransport> transports = [];
    private readonly Dictionary<string, ModuleAddress> endpoints = new(StringComparer.Ordinal);

    public TransportOptions Add(IModuleTransport transport)
    {
        ArgumentNullException.ThrowIfNull(transport);
        transports.Add(transport);
        return this;
    }

    public TransportOptions Route(ModuleAddress destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination.Endpoint);
        endpoints.Add(destination.ModuleId, destination);
        return this;
    }

    internal void Apply(Composition composition)
    {
        foreach (var transport in transports) composition.Transports.Add(transport);
        foreach (var address in endpoints.Values)
        {
            composition.Transports.Resolve(address);
            composition.SetEndpoint(address);
        }
    }
}
