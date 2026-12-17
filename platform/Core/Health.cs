using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Modules;

namespace Runtime;

public record Report(string Module, string CheckId, bool Passed, string Code, long DurationMs, DateTimeOffset At);
public sealed class Health(Composition app, Func<bool>? transportReady = null) : BackgroundService
{
    private volatile Report[] results = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Probe, Task<CheckResult>> running = new(ReferenceEqualityComparer.Instance);
    private volatile bool started;
    private volatile bool stopping;
    private long tick = Stopwatch.GetTimestamp();
    public bool Live => Stopwatch.GetElapsedTime(Interlocked.Read(ref tick)).TotalSeconds < 15;
    public bool Started => started;
    public bool Ready => !stopping && started && Live && (transportReady?.Invoke() ?? true) && results.All(x => x.Passed);
    public object Details() => new
    {
        ready = Ready,
        started,
        live = Live,
        modules = app.Units.Select(u =>
        new { u.Info.Id, u.Info.Version, checks = results.Where(r => r.Module == u.Info.Id) })
    };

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

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        ct.Register(() => stopping = true);
        Task<Report[]> Scan(bool startup) => Task.WhenAll(app.Units.SelectMany(u => u.Checks
            .Where(p => p.Startup == startup).Select(p => Run(u, p, ct))));
        var deadline = Stopwatch.StartNew();
        Report[] initial = [];
        while (!ct.IsCancellationRequested)
        {
            if (!started && (initial.Length == 0 || initial.Any(r => !r.Passed)))
                initial = await Scan(true);
            var current = initial.Any(r => !r.Passed) ? initial : [.. initial, .. await Scan(false)];
            results = current;
            Interlocked.Exchange(ref tick, Stopwatch.GetTimestamp());
            if (current.All(r => r.Passed)) started = true;
            if (!started && deadline.Elapsed.TotalSeconds > 60)
                throw new InvalidOperationException("Startup timeout: " + string.Join(",", current.Where(x => !x.Passed).Select(x => x.CheckId)));
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
    }
}
