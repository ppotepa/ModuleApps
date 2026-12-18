using System.Diagnostics;
using System.Net.Http.Json;
using Microsoft.Extensions.Hosting;
using Runtime;

namespace Modules.Hosting.Ipc;

internal sealed class Supervisor(PeerNetwork network, Health health, WorkerLauncher launcher, RestartPolicy policy) : BackgroundService
{
    private readonly PeerStatus?[] states = new PeerStatus?[network.Workers.Length + 1];
    private readonly bool[] enabled = new bool[network.Workers.Length + 1];
    private bool Healthy => network.Workers.All(u => !u.Required || Volatile.Read(ref states[u.Node])?.Ready == true);
    internal bool Ready => Healthy && network.Workers.All(u => !u.Required || Volatile.Read(ref enabled[u.Node]));
    internal PeerStatus? Status(Unit unit) => Volatile.Read(ref states[unit.Node]);

    protected override Task ExecuteAsync(CancellationToken ct)
        => Task.WhenAll(network.Workers.Select(unit => Supervise(unit, ct)));

    private async Task Supervise(WorkerGroup unit, CancellationToken ct)
    {
        var attempts = new RestartWindow(policy);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var child = await launcher.StartAsync(unit, ct);
                try { await Monitor(unit, child, ct); }
                finally
                {
                    Volatile.Write(ref states[unit.Node], null);
                    Volatile.Write(ref enabled[unit.Node], false);
                    try { if (!child.HasExited) child.Kill(); }
                    catch (InvalidOperationException) when (child.HasExited) { }
                    await child.WaitForExitAsync();
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { Console.Error.WriteLine($"Worker {unit.Name} failed: {ex.Message}"); }
            if (ct.IsCancellationRequested) break;
            var delay = attempts.NextDelay();
            Console.Error.WriteLine($"Worker {unit.Name} offline. Next launch in {delay.TotalSeconds:F1}s.");
            await Task.Delay(delay, ct);
        }
    }

    private async Task Monitor(WorkerGroup unit, Process child, CancellationToken ct)
    {
        var node = unit.Node;
        var lastContact = Stopwatch.GetTimestamp();
        while (!ct.IsCancellationRequested && !child.HasExited)
        {
            bool grant = health.LocalReady && Healthy;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                var url = "/_modules/status?grant=" + (grant ? "1" : "0");
                var state = await network[node].GetFromJsonAsync<PeerStatus>(url, timeout.Token);
                if (state?.ProcessId != child.Id) throw new InvalidDataException("Worker identity mismatch");
                Volatile.Write(ref states[node], state);
                Volatile.Write(ref enabled[node], grant);
                lastContact = Stopwatch.GetTimestamp();
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
            {
                Volatile.Write(ref states[node], null);
                Volatile.Write(ref enabled[node], false);
                if (Stopwatch.GetElapsedTime(lastContact).TotalSeconds > 10)
                {
                    Console.Error.WriteLine($"IPC timeout for {unit.Name}: {e.Message}");
                    break;
                }
            }
            await Task.Delay(200, ct);
        }
    }
}
