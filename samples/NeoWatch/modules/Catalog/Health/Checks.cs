using Microsoft.Data.Sqlite;
using Modules;

namespace Catalog;

internal sealed class Schema(Store store) : IStartupCheck
{
    public Task<CheckResult> CheckAsync(CancellationToken ct)
    {
        store.Initialize();
        return Task.FromResult(new CheckResult(true, "ok"));
    }
}
internal sealed class Storage(Store store) : IReadinessCheck
{
    public Task<CheckResult> CheckAsync(CancellationToken ct)
    {
        store.CheckWrite();
        return Task.FromResult(new CheckResult(true, "ok"));
    }
}
