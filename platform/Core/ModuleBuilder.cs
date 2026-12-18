using Microsoft.Extensions.DependencyInjection;
using Modules;

namespace Runtime;

internal sealed record ModuleIdentity(string Id, string Version);
internal sealed record Binding(string Kind, Type Message, Type? Implementation = null);
internal sealed record Probe(string Id, Type Type, bool Startup);

internal delegate bool FeatureFilter(ModuleIdentity owner, FeatureDefinition definition, Type featureType);

internal sealed class ModuleBuilder : IModuleBuilder, IMessageBuilder, IHealthBuilder, IFeatureCollection
{
    internal FeatureFilter? Filter { get; init; }
    private readonly HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
    internal List<FeatureDefinition> Definitions { get; } = [];
    public IFeatureCollection Features => this;

    public IFeatureCollection Add<T>() where T : IFeature, new()
    {
        var services = new ServiceCollection();
        var feature = new FeatureBuilder(services);
        new T().Register(feature);
        var definition = feature.Build<T>();
        if (!ids.Add(definition.Id))
            throw new InvalidOperationException($"Duplicate feature {definition.Id}");
        var owner = Identity ?? throw new InvalidOperationException("Set module identity before registering features");
        if (Filter != null && !Filter(owner, definition, typeof(T))) return this;
        foreach (var descriptor in services) Services.Add(descriptor);
        Definitions.Add(definition);
        Routes.AddRange(definition.Routes);
        return this;
    }

    internal ModuleIdentity? Identity { get; private set; }
    internal List<Binding> Routes { get; } = [];
    internal List<Probe> Checks { get; } = [];
    public IServiceCollection Services { get; } = new ServiceCollection();
    public IMessageBuilder Messages => this;
    public IHealthBuilder Health => this;

    public IModuleBuilder WithIdentity(string id, string version)
    {
        if (Identity != null) throw new InvalidOperationException("Module identity already set");
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        if (id is "." or ".." || id.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not ('.' or '-' or '_')))
            throw new ArgumentException("Invalid module ID", nameof(id));
        Identity = new(id, version);
        return this;
    }

    public IMessageBuilder Handle<Q, T, H>() where Q : IRequest<T> where H : class, IHandler<Q, T>
        => Bind(new("handles", typeof(Q), typeof(H)));
    public IMessageBuilder Require<Q>() where Q : IRequest
        => Bind(new("requires", typeof(Q)));
    public IMessageBuilder Publish<E>() where E : IEvent
        => Bind(new("publishes", typeof(E)));
    public IMessageBuilder Subscribe<E, H>() where E : IEvent where H : class, ISubscriber<E>
        => Bind(new("subscribes", typeof(E), typeof(H)));

    private IMessageBuilder Bind(Binding route)
    {
        if (route.Kind is "handles" or "requires" && Unit.Reply(route.Message) == null)
            throw new InvalidOperationException($"Missing reply type for {route.Message.Name}");
        Routes.Add(route);
        return this;
    }

    public IHealthBuilder AddStartupCheck<H>(string id) where H : class, IStartupCheck
        => Check(new(id, typeof(H), true));
    public IHealthBuilder AddReadinessCheck<H>(string id) where H : class, IReadinessCheck
        => Check(new(id, typeof(H), false));

    private IHealthBuilder Check(Probe probe)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(probe.Id);
        Checks.Add(probe);
        return this;
    }
}
