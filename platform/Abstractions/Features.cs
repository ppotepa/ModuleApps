using Microsoft.Extensions.DependencyInjection;

namespace Modules;

public interface IFeature
{
    void Register(IFeatureBuilder feature);
}

/// <summary>Self-contained registrations that can run without their parent container.</summary>
public interface IIsolatedFeature : IFeature;
public interface IStatelessFeature : IIsolatedFeature;

public interface IFeatureCollection
{
    IFeatureCollection Add<T>() where T : IFeature, new();
}

public interface IFeatureBuilder
{
    IFeatureBuilder WithIdentity(string id, string description);
    IMessageBuilder Messages { get; }
    IServiceCollection Services { get; }
}
