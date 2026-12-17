using Microsoft.Extensions.DependencyInjection;
using Modules;
using Neo;

namespace Ephemeris;

public sealed class EphemerisModule(bool demo) : IAppModule
{
    public void Register(IModuleBuilder builder)
    {
        builder.WithIdentity("neo.ephemeris", "1.0.0");

        builder.Messages
            .Handle<GetEncounter, Encounter, Horizons>()
            .Handle<GetTrajectory, Trajectory, Orbits>()
            .Handle<GetTrack, Track, LegacyTrack>()
            .Handle<GetOrbit, Orbit, LegacyOrbit>()
            .Require<GetTrajectory>()
            .Require<GetEncounter>();

        builder.Services.AddSingleton(new EphemerisSettings(demo));
        builder.Services.AddSingleton<JplSession>();
        builder.Services.AddSingleton<JplClient>();
        builder.Services.AddSingleton<IPipelineBehavior<GetEncounter, Encounter>>(sp =>
            new JplCache<GetEncounter, Encounter>(sp.GetRequiredService<JplSession>(), sp.GetRequiredService<TimeProvider>(), 128));
        builder.Services.AddSingleton<IPipelineBehavior<GetTrajectory, Trajectory>>(sp =>
            new JplCache<GetTrajectory, Trajectory>(sp.GetRequiredService<JplSession>(), sp.GetRequiredService<TimeProvider>(), 48));
        builder.Services.AddSingleton(_ => new HttpClient { Timeout = TimeSpan.FromSeconds(18) });
    }
}
