using Microsoft.Extensions.DependencyInjection;
using Modules;

namespace Runtime;

public sealed class Composition : IDisposable, IAvailability
{
    public Composition(params IAppModule[] modules) : this(modules.Select(m => new Unit(m))) { }
    internal Composition(IEnumerable<Unit> units) => Units = units.ToArray();

    public Composition(MessageLimits limits, params IAppModule[] modules) : this(modules)
        => ConfigureMessaging(limits);

    internal Unit[] Units { get; }
    internal int Node { get; set; }
    internal IEnumerable<Unit> Local => Units.Where(u => u.Node == Node);
    internal int MaxDepth { get; set; } = 16;
    internal MessageLimits Limits { get; set; } = new();
    internal DispatchGate Gate { get; private set; } = new(new MessageLimits());
    public ModuleTransportRegistry Transports { get; } = new();
    internal ReceiverTable Receiver { get; private set; } = null!;

    internal void BindLocalTransport()
    {
        Receiver = new ReceiverTable(this);
        Transports.Add(Receiver.Local);
    }

    public void SetEndpoint(ModuleAddress endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        var target = Units.SingleOrDefault(u => u.Info.Id == endpoint.ModuleId)
            ?? throw new InvalidOperationException($"Unknown module endpoint '{endpoint.ModuleId}'");
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint.Scheme);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint.Endpoint);
        target.Address = endpoint;
    }
    internal void ConfigureMessaging(MessageLimits limits)
    {
        limits.Validate();
        Limits = limits;
        Gate = new DispatchGate(limits);
    }
    public Func<bool> Ready { get; set; } = () => false;

    bool IAvailability.Ready => Ready();
    internal Dictionary<Type, Unit> Handlers { get; } = new();
    internal Dictionary<Type, Unit[]> Subscribers { get; } = new();
    public IEnumerable<T> Extensions<T>() where T : class =>
        Local.SelectMany(u => u.Services.GetServices<T>());

    public void Build(Dictionary<string, string> expected)
    {
        var installed = Units.ToDictionary(u => u.Info.Id, u => u.Info.Version);
        foreach (var id in installed.Keys.Union(expected.Keys))
            if (!installed.ContainsKey(id) || !expected.ContainsKey(id) || expected[id] != installed[id])
                throw new InvalidOperationException($"Missing or incompatible module: {id}");
        var routes = Units.SelectMany(u => u.Routes).ToArray();
        foreach (var group in routes.GroupBy(r => Unit.Op(r.Message).Key))
        {
            var provider = typeof(IEvent).IsAssignableFrom(group.First().Message) ? "publishes" : "handles";
            if (group.Select(r => r.Message).Distinct().Count() != 1 || group.Count(r => r.Kind == provider) != 1)
                throw new InvalidOperationException($"Invalid provider: {group.Key}");
        }
        foreach (var unit in Units)
            foreach (var r in unit.Routes.Where(r => r.Kind == "handles")) Handlers.Add(r.Message, unit);
        RequestGraph.Validate(this);
        BindLocalTransport();
        foreach (var unit in Local) unit.Build(this);
        foreach (var message in routes.Where(r => r.Kind == "publishes").Select(r => r.Message))
            Subscribers[message] = Units.Where(u => u.Routes.Any(r => r.Message == message && r.Kind == "subscribes")).ToArray();
    }

    public void Export(string root) => ManifestWriter.Export(root, Units);
    public void Dispose()
    {
        foreach (var unit in Units.Reverse()) unit.Services?.Dispose();
    }
}
