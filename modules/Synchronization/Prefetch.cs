using Modules;
using Neo;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Synchronization;

[AppModule("neo.synchronization", "1.0.0")]
[Requires<EnsureCoverage>]
public sealed class SynchronizationModule(bool enabled = true) : AppModule
{
    public override void Configure(IServiceCollection services)
    {
        if (enabled) services.AddHostedService<Prefetch>();
    }
}

internal sealed class Prefetch(TimeProvider clock, IAvailability health, IClient<EnsureCoverage, long> catalog, ILogger<Prefetch> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            while (!health.Ready) await Task.Delay(TimeSpan.FromMilliseconds(500), clock, ct);
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var delay = TimeSpan.FromMinutes(15);
            try { await catalog.SendAsync(new(today, today.AddDays(6)), ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Catalog sync failed: {Code}", ex is ModuleError ? ex.Message : ex.GetType().Name);
                delay = TimeSpan.FromMinutes(5);
            }
            await Task.Delay(delay, clock, ct);
        }
    }
}
