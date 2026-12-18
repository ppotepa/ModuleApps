using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Modules;

namespace Runtime;

internal sealed class HealthProbeRunner
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Probe, Task<CheckResult>> running = new(ReferenceEqualityComparer.Instance);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Unit, Report[]> initialized = new();

    private async Task<Report> Run(Unit u, Probe p, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(2));
        CheckResult result;
        try
        {
            if (running.TryGetValue(p, out var prior) && !prior.IsCompleted)
                return new(u.Info.Id, p.Id, false, "still_running", 0, DateTimeOffset.UtcNow);
            var check = (ICheck)u.Services.GetRequiredService(p.Type);
            var token = limit.Token;
            var task = Task.Run(() => check.CheckAsync(token), token);
            running[p] = task;
            _ = task.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            result = await task.WaitAsync(token);
        }
        catch (OperationCanceledException) { result = new(false, "timeout"); }
        catch (ModuleError error) { result = new(false, error.Message); }
        catch (Exception ex) { result = new(false, ex.GetType().Name); }
        return new(u.Info.Id, p.Id, result.Passed, result.Code, clock.ElapsedMilliseconds, DateTimeOffset.UtcNow);
    }

    internal async Task<Report[]> Scan(Unit unit, CancellationToken ct)
    {
        async Task<Report[]> Phase(bool startup) => await Task.WhenAll(unit.Checks
            .Where(p => p.Startup == startup).Select(p => Run(unit, p, ct)));
        if (!initialized.TryGetValue(unit, out var initial))
        {
            initial = await Phase(true);
            if (initial.Any(r => !r.Passed)) { unit.Available = false; return initial; }
            initialized[unit] = initial;
        }
        var current = await Phase(false);
        unit.Available = current.All(r => r.Passed);
        return [.. initial, .. current];
    }

}
