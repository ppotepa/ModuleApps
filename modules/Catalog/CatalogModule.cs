using Microsoft.Extensions.DependencyInjection;
using Modules;
using Neo;

namespace Catalog;

public sealed class CatalogModule(string path, string source) : IAppModule
{
    public void Register(IModuleBuilder builder)
    {
        builder.WithIdentity("neo.catalog", "1.1.0");

        builder.Messages
            .Handle<GetApproaches, ApproachesResult, Read>()
            .Handle<RefreshApproaches, long, Refresh>()
            .Handle<EnsureCoverage, long, Ensure>()
            .Require<FetchEarthApproaches>()
            .Publish<ApproachesChanged>();

        builder.Health
            .AddStartupCheck<Schema>("catalog.schema")
            .AddReadinessCheck<Storage>("catalog.storage");

        builder.Services.AddSingleton(sp => new Store(path, source, sp.GetRequiredService<TimeProvider>()));
        builder.Services.AddSingleton<Importer>();
        builder.Services.AddSingleton(typeof(IPipelineBehavior<,>), typeof(StorageBoundary<,>));
    }
}
