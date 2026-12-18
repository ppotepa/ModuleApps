using System.Diagnostics;
using Microsoft.Extensions.Configuration;

namespace Modules.Hosting.Ipc;

internal sealed record RestartPolicy(int Attempts, TimeSpan Window, TimeSpan InitialDelay)
{
    internal static RestartPolicy From(IConfiguration config)
    {
        var count = config.GetValue("Restart:MaxAttempts", 5);
        var seconds = config.GetValue("Restart:WindowSeconds", 120);
        var delay = config.GetValue("Restart:InitialDelayMs", 1500);
        if (count is < 1 or > 100 || seconds is < 1 or > 86400 || delay is < 50 or > 60000)
            throw new InvalidOperationException("Invalid restart policy");
        return new(count, TimeSpan.FromSeconds(seconds), TimeSpan.FromMilliseconds(delay));
    }
}

// One monotonic sliding window per process group, including failed launches.
internal sealed class RestartWindow(RestartPolicy policy)
{
    private readonly Queue<long> scheduled = new();
    internal TimeSpan NextDelay()
    {
        var now = Stopwatch.GetTimestamp();
        while (scheduled.TryPeek(out var first) && Stopwatch.GetElapsedTime(first, now) >= policy.Window)
            scheduled.Dequeue();
        var backoff = policy.InitialDelay * Math.Pow(2, Math.Min(scheduled.Count, 8));
        if (backoff > policy.Window) backoff = policy.Window;
        if (scheduled.Count >= policy.Attempts)
        {
            var wait = policy.Window - Stopwatch.GetElapsedTime(scheduled.Dequeue(), now);
            if (wait > backoff) backoff = wait;
        }
        scheduled.Enqueue(now + (long)(backoff.TotalSeconds * Stopwatch.Frequency));
        return backoff;
    }
}
