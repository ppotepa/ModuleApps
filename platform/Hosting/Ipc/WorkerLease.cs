using System.Diagnostics;
using Microsoft.Extensions.Hosting;

namespace Modules.Hosting.Ipc;

internal sealed class WorkerLease(IHostApplicationLifetime lifetime, int pid) : BackgroundService
{
    private long contact = Stopwatch.GetTimestamp();
    private volatile bool granted;
    internal bool Valid => granted && Stopwatch.GetElapsedTime(Interlocked.Read(ref contact)).TotalSeconds < 3;

    internal void Update(bool grant)
    {
        Interlocked.Exchange(ref contact, Stopwatch.GetTimestamp());
        granted = grant;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            using var parent = Process.GetProcessById(pid);
            while (!ct.IsCancellationRequested && !parent.HasExited &&
                Stopwatch.GetElapsedTime(Interlocked.Read(ref contact)).TotalSeconds < 10)
                await Task.Delay(250, ct);
        }
        catch (ArgumentException) { }
        finally { granted = false; lifetime.StopApplication(); }
    }
}
