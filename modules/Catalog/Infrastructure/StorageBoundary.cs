using Microsoft.Data.Sqlite;
using Modules;

namespace Catalog;

internal sealed class StorageBoundary<Q, T> : IPipelineBehavior<Q, T> where Q : IRequest<T>
{
    public async Task<T> InvokeAsync(Q request, Next<T> next, CancellationToken ct)
    {
        try { return await next(ct); }
        catch (SqliteException) { throw new ModuleError("storage_unavailable"); }
    }
}
