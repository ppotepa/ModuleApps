using Microsoft.Extensions.DependencyInjection;
using Modules;
using Neo;

namespace Dashboard;

public sealed class DashboardModule : IAppModule
{
    public void Register(IModuleBuilder builder)
    {
        builder.WithIdentity("neo.dashboard", "2.0.0");

        builder.Messages
            .Require<GetApproaches>()
            .Require<EnsureCoverage>()
            .Require<GetEncounter>()
            .Require<GetTrack>()
            .Require<GetTrajectory>()
            .Require<GetOrbit>()
            .Require<RefreshApproaches>()
            .Subscribe<ApproachesChanged, Changes>();

        builder.Services.AddSingleton<Signal>();
        builder.Services.AddSingleton<IModuleEndpoints, Endpoints>();
    }
}
