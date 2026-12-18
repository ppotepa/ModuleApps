using System.Diagnostics;
using Microsoft.Extensions.Hosting;

namespace Runtime;

internal sealed record PeerStatus(int ProcessId, bool Ready, Report[] Checks, Dictionary<string, Dictionary<string, long>> Incoming,
    Dictionary<string, Dictionary<string, string>> Traces, int Active = 0, int Waiting = 0, int Peak = 0,
    double Oldest = 0, long Completed = 0, long MemoryBytes = 0, double CpuMilliseconds = 0);
public record Report(string Module, string CheckId, bool Passed, string Code, long DurationMs, DateTimeOffset At);
public sealed class Health(Composition app, Func<bool>? transportReady = null) : BackgroundService
{
    private volatile Report[] results = [];
    private readonly HealthProbeRunner probes = new();
    private volatile bool localStarted;
    private volatile bool started;
    private volatile bool stopping;
    private long tick = Stopwatch.GetTimestamp();
    public bool Live => Stopwatch.GetElapsedTime(Interlocked.Read(ref tick)).TotalSeconds < 15;
    public bool Started => started;
    internal bool LocalReady => !stopping && localStarted && Live && app.Local.All(u => !u.Required || u.Available);
    private bool AllReady => LocalReady && (transportReady?.Invoke() ?? true);
    public bool Ready => started && AllReady;
    internal Report[] Results => results;
    internal Func<Unit, PeerStatus?> RemoteStatus { get; set; } = _ => null;
    public object Details() => new HealthSnapshot(app, this, results).Render();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        ct.Register(() => stopping = true);
        var deadline = Stopwatch.StartNew();
        while (!ct.IsCancellationRequested)
        {
            var reports = await Task.WhenAll(app.Local.Select(unit => probes.Scan(unit, ct)));
            results = reports.SelectMany(batch => batch).ToArray();
            Interlocked.Exchange(ref tick, Stopwatch.GetTimestamp());
            localStarted = true;
            if (AllReady) started = true;
            if (!Started && deadline.Elapsed.TotalSeconds > 60)
                throw new InvalidOperationException("Startup timeout: " + string.Join(",", results.Where(x => !x.Passed).Select(x => x.CheckId)));
            // Wait for the first transport grant without repeating database probes.
            var nextScan = Stopwatch.StartNew();
            while (!started && LocalReady && nextScan.Elapsed.TotalSeconds < 5)
            {
                await Task.Delay(100, ct);
                if (AllReady) started = true;
            }
            var delay = TimeSpan.FromSeconds(5) - nextScan.Elapsed;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
        }
    }
}
