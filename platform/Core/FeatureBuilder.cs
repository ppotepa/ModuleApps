using Microsoft.Extensions.DependencyInjection;
using Modules;

namespace Runtime;

internal sealed record FeatureDefinition(string Id, string Description, Binding[] Routes, bool Isolatable, bool Stateless);

internal sealed class FeatureBuilder(IServiceCollection services) : IFeatureBuilder
{
    private (string Id, string Description)? identity;
    private readonly ModuleBuilder bindings = new();
    public IServiceCollection Services => services;
    public IMessageBuilder Messages => bindings;

    public IFeatureBuilder WithIdentity(string id, string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        if (string.IsNullOrEmpty(id) || !char.IsAsciiLetterOrDigit(id[0]) ||
            id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new ArgumentException("Invalid feature ID", nameof(id));
        if (identity != null) throw new InvalidOperationException("Feature identity already set");
        identity = (id, description);
        return this;
    }

    internal FeatureDefinition Build<T>()
    {
        var info = identity ?? throw new InvalidOperationException("Missing feature identity");
        if (bindings.Routes.Distinct().Count() != bindings.Routes.Count)
            throw new InvalidOperationException($"Duplicate registration in feature {info.Id}");
        return new(info.Id, info.Description, bindings.Routes.ToArray(),
            typeof(IIsolatedFeature).IsAssignableFrom(typeof(T)), typeof(IStatelessFeature).IsAssignableFrom(typeof(T)));
    }
}
