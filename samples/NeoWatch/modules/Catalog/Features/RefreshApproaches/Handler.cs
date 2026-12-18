using Microsoft.Data.Sqlite;
using Modules;
using Neo;

namespace Catalog;

internal sealed class Refresh(Importer importer) : IHandler<RefreshApproaches, long>
{
    public Task<long> HandleAsync(RefreshApproaches q, CancellationToken ct) => importer.Run(q, true, ct);
}
