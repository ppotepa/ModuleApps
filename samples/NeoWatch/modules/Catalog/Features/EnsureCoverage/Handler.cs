using Microsoft.Data.Sqlite;
using Modules;
using Neo;

namespace Catalog;

internal sealed class Ensure(Importer importer) : IHandler<EnsureCoverage, long>
{
    public Task<long> HandleAsync(EnsureCoverage q, CancellationToken ct) => importer.Run(new(q.From, q.To), false, ct);
}

