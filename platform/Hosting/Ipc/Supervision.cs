using System.Diagnostics;
using System.Net.Http.Json;
using Microsoft.Extensions.Hosting;
using Runtime;

namespace Modules.Hosting.Ipc;

internal sealed class Supervisor : BackgroundService
{
    private readonly PeerNetwork network;
    private readonly Health health;
    private readonly WorkerLauncher launcher;
    private readonly RestartPolicy policy;
    private readonly State[] slots;
    private readonly Dictionary<string, Pool> pools;
    private sealed class State
    {
        internal volatile PeerStatus? Status;
        internal volatile bool Enabled;
        internal volatile bool Draining;
        internal volatile bool Restart;
        internal int Restarts;
    }
    private sealed class Pool(WorkerGroup[] workers)
    {
        internal readonly WorkerGroup[] Workers = workers;
        internal readonly Placement Policy = workers[0].Policy;
        internal volatile int Desired = workers[0].Policy.Replicas;
        internal long? High, Low;
        internal bool Manual;
    }

    internal Supervisor(PeerNetwork network, Health health, WorkerLauncher launcher, RestartPolicy policy)
    {
        this.network = network;
        this.health = health;
        this.launcher = launcher;
        this.policy = policy;
        slots = Enumerable.Range(0, network.Workers.Length + 1).Select(_ => new State()).ToArray();
        pools = network.Workers.GroupBy(w => w.Name).ToDictionary(g => g.Key, g => new Pool(g.ToArray()));
    }

    private bool Wanted(WorkerGroup w) => w.Replica <= pools[w.Name].Desired;
    private bool Up(WorkerGroup w) => Wanted(w) && !slots[w.Node].Draining && slots[w.Node].Status?.Ready == true;
    private bool Serving(WorkerGroup w) => Up(w) && slots[w.Node].Enabled;
    private bool Meets(Func<WorkerGroup,bool> check) => pools.Values.All(p =>
        !p.Workers[0].Required || p.Workers.Count(check) >= p.Policy.MinimumReady);
    internal bool Ready => Meets(Serving);
    internal PeerStatus? Status(Unit unit)
    {
        var available = unit.Nodes.Select(i => slots[i].Status).OfType<PeerStatus>().ToArray();
        if (available.Length == 0) return null;
        var first = available.FirstOrDefault(x => x.Ready) ?? available[0];
        var totals = available.SelectMany(x => x.Incoming.GetValueOrDefault(unit.Info.Id) ?? [])
            .GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value));
        return first with { Ready = unit.Nodes.Count(n => Serving(network.Workers[n-1])) >= network.Workers[unit.Node-1].Policy.MinimumReady,
            Incoming = new() { [unit.Info.Id] = totals } };
    }

    internal object Snapshot() => pools.Select(pair =>
    {
        var p = pair.Value;
        var count = p.Workers.Count(Serving);
        return new
        {
            name = pair.Key, desired = p.Desired, minimumReady = p.Policy.MinimumReady, capacity = p.Workers.Length,
            ready = count, state = count < p.Policy.MinimumReady ? "unavailable" : count < p.Desired ? "degraded" : "healthy",
            instances = p.Workers.Select(w =>
            {
                var slot = slots[w.Node];
                var s = slot.Status;
                return new { w.InstanceId, w.Node, processId = s?.ProcessId, ready = Serving(w), slot.Draining,
                    slot.Restarts, circuitOpen = network.DirectoryView[w.Node].Open, active = s?.Active, waiting = s?.Waiting,
                    completed = s?.Completed, memoryBytes = s?.MemoryBytes, cpuMilliseconds = s?.CpuMilliseconds,
                    oldestSeconds = s?.Oldest, incoming = s?.Incoming };
            })
        };
    });

    internal bool Scale(string name, int count)
    {
        if (!pools.TryGetValue(name, out var pool) || count < pool.Policy.MinimumReady || count > pool.Workers.Length) return false;
        lock (pool) { pool.Manual = true; pool.Desired = count; }
        return true;
    }

    internal bool Restart(int node)
    {
        if (node < 1 || node >= slots.Length || slots[node].Status == null) return false;
        slots[node].Restart = true;
        return true;
    }

    protected override Task ExecuteAsync(CancellationToken ct)
        => Task.WhenAll(network.Workers.Select(unit => Supervise(unit, ct)).Append(Control(ct)));

    private async Task Control(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            network.DirectoryView.Update(network.Workers.Where(Serving).Select(w => w.Node).ToArray());
            foreach (var p in pools.Values.Where(p => p.Policy.TargetConcurrency > 0))
            lock (p)
            {
                if (p.Manual || p.Workers.Count(Serving) < p.Desired) continue;
                var load = p.Workers.Where(Serving).Sum(w => (long)(slots[w.Node].Status?.Peak ?? 0) +
                    (slots[w.Node].Status?.Waiting ?? 0));
                var now = Stopwatch.GetTimestamp();
                var target = (long)p.Policy.TargetConcurrency * p.Desired;
                p.High = load >= target ? p.High ?? now : null;
                p.Low = load * 3 < target ? p.Low ?? now : null;
                int change = p.High is long high && Stopwatch.GetElapsedTime(high).TotalSeconds >= p.Policy.ScaleUpSeconds
                    && p.Desired < p.Workers.Length ? 1 :
                    p.Low is long low && Stopwatch.GetElapsedTime(low).TotalSeconds >= p.Policy.ScaleDownSeconds
                    && p.Desired > p.Policy.Replicas ? -1 : 0;
                if (change == 0) continue;
                p.Desired += change;
                p.High = p.Low = null;
            }
            await Task.Delay(100, ct);
        }
    }

    private async Task Supervise(WorkerGroup unit, CancellationToken ct)
    {
        var attempts = new RestartWindow(policy);
        var slot = slots[unit.Node];
        while (!ct.IsCancellationRequested)
        {
            if (!Wanted(unit)) { await Task.Delay(100, ct); continue; }
            slot.Restart = false;
            try
            {
                using var child = await launcher.StartAsync(unit, ct);
                try { await Monitor(unit, child, ct); }
                finally
                {
                    slot.Enabled = false;
                    slot.Status = null;
                    slot.Draining = false;
                    try { if (!child.HasExited) child.Kill(); }
                    catch (InvalidOperationException) when (child.HasExited) { }
                    await child.WaitForExitAsync();
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { Console.Error.WriteLine($"Worker {unit.InstanceId} failed: {ex.Message}"); }
            if (ct.IsCancellationRequested || !Wanted(unit)) continue;
            slot.Restarts++;
            Telemetry.Restarts.Add(1);
            var delay = attempts.NextDelay();
            Console.Error.WriteLine($"Worker {unit.InstanceId} offline. Next launch in {delay.TotalSeconds:F1}s.");
            await Task.Delay(delay, ct);
        }
    }

    private async Task Monitor(WorkerGroup unit, Process child, CancellationToken ct)
    {
        var node = unit.Node;
        var slot = slots[node];
        var lastContact = Stopwatch.GetTimestamp();
        long? draining = null;
        while (!child.HasExited)
        {
            if (!Wanted(unit) || ct.IsCancellationRequested || slot.Restart ||
                (unit.Policy.StuckSeconds > 0 && slot.Status?.Oldest >= unit.Policy.StuckSeconds))
            {
                slot.Draining = true;
                draining ??= Stopwatch.GetTimestamp();
            }
            if (draining.HasValue && Stopwatch.GetElapsedTime(draining.Value).TotalSeconds >= unit.Policy.DrainSeconds) break;
            bool grant = !slot.Draining && health.LocalReady && Meets(Up);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                var online = string.Join(',', network.Workers.Where(Up).Select(w => w.Node));
                var url = "/_modules/status?grant=" + (grant ? "1" : "0") + "&online=" + online;
                var state = await network[node].GetFromJsonAsync<PeerStatus>(url, timeout.Token);
                if (state?.ProcessId != child.Id) throw new InvalidDataException("Worker identity mismatch");
                slot.Status = state;
                slot.Enabled = grant;
                network.DirectoryView.Update(network.Workers.Where(Serving).Select(w => w.Node).ToArray());
                lastContact = Stopwatch.GetTimestamp();
                if (draining.HasValue && state.Active == 0 && state.Waiting == 0)
                {
                    await network[node].PostAsync("/_modules/stop", null, timeout.Token);
                    using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(unit.Policy.DrainSeconds));
                    try { await child.WaitForExitAsync(grace.Token); } catch (OperationCanceledException) { }
                    break;
                }
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
            {
                slot.Status = null;
                slot.Enabled = false;
                if (Stopwatch.GetElapsedTime(lastContact).TotalSeconds > 10) break;
            }
            await Task.Delay(200);
        }
    }
}
