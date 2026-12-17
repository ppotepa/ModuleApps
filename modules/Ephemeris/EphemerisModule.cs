using Microsoft.Extensions.DependencyInjection;
using Modules;
using Neo;

namespace Ephemeris;

[AppModule("neo.ephemeris", "1.0.0")]
[Handles<GetEncounter, Encounter, Horizons>]
[Handles<GetTrajectory, Trajectory, Orbits>]
[Handles<GetTrack, Track, LegacyTrack>]
[Handles<GetOrbit, Orbit, LegacyOrbit>]
[Requires<GetTrajectory>]
[Requires<GetEncounter>]
public sealed class EphemerisModule(bool demo) : AppModule
{
    public override void Configure(IServiceCollection services)
    {
        services.AddSingleton(new EphemerisSettings(demo));
        services.AddSingleton<JplSession>();
        services.AddSingleton<JplClient>();
        services.AddSingleton<IPipelineBehavior<GetEncounter, Encounter>>(sp =>
            new JplCache<GetEncounter, Encounter>(sp.GetRequiredService<JplSession>(), sp.GetRequiredService<TimeProvider>(), 128));
        services.AddSingleton<IPipelineBehavior<GetTrajectory, Trajectory>>(sp =>
            new JplCache<GetTrajectory, Trajectory>(sp.GetRequiredService<JplSession>(), sp.GetRequiredService<TimeProvider>(), 48));
        services.AddSingleton(_ => new HttpClient { Timeout = TimeSpan.FromSeconds(18) });
    }
}
internal sealed record EphemerisSettings(bool Demo);
internal sealed class JplSession
{
    internal readonly SemaphoreSlim Gate = new(1);
}
