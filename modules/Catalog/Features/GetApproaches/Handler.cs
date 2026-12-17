using Microsoft.Data.Sqlite;
using Modules;
using Neo;

namespace Catalog;

internal sealed class Read(Store store) : QueryHandler<GetApproaches, ApproachesResult>
{
    protected override Task<ApproachesResult> ExecuteAsync(GetApproaches q, CancellationToken ct) => Task.FromResult(store.Load(q));
}
