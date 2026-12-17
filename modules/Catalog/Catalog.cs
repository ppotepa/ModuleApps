using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Modules;
using Neo;

namespace Catalog;

[AppModule("neo.catalog", "1.1.0")]
[Handles<GetApproaches, ApproachesResult, Read>]
[Handles<RefreshApproaches, long, Refresh>]
[Handles<EnsureCoverage, long, Ensure>]
[Requires<FetchEarthApproaches>]
[Publishes<ApproachesChanged>]
[StartupCheck<Schema>("catalog.schema")]
[ReadinessCheck<Storage>("catalog.storage")]
public sealed class CatalogModule(string path, string source) : AppModule
{
    public override void Configure(IServiceCollection services)
    {
        services.AddSingleton(sp => new Store(path, source, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<Importer>();
        services.AddSingleton(typeof(IPipelineBehavior<,>), typeof(StorageBoundary<,>));
    }
}
