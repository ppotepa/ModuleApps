using Catalog;
using ModuleTesting;
using Modules;
using Neo;

internal static class OutboxTests
{
    internal static async Task Run()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var clock = new TestClock();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        using var app = new ModuleTest(new CatalogModule(path, "outbox"))
            .WithClock(clock)
            .Mock<FetchEarthApproaches, Approach[]>(_ => [])
            .Observe<ApproachesChanged>()
            .MockRecipients<ApproachesChanged>(["dashboard", "metrics"], (recipient, message, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                counts[recipient] = counts.GetValueOrDefault(recipient) + 1;
                if (recipient == "metrics" && message.Revision == 1) throw new ModuleError("subscriber_offline");
                return Task.CompletedTask;
            });
        try
        {
            await app.StartAsync();
            await app.SendAsync<EnsureCoverage, long>(new(clock.Today, clock.Today));
            Assert(counts.Count == 0 && app.Resolve<Store>().Status().Pending == 2,
                "import returns before delivery and persists both recipients");
            await app.Resolve<Outbox>().FlushAsync(CancellationToken.None);
            Assert(counts.GetValueOrDefault("dashboard") == 1 && counts.GetValueOrDefault("metrics") == 1,
                "deliver and fail recipients independently");

            await app.SendAsync<EnsureCoverage, long>(new(clock.Today.AddDays(1), clock.Today.AddDays(1)));
            await app.Resolve<Outbox>().FlushAsync(CancellationToken.None);
            Assert(counts.GetValueOrDefault("dashboard") == 2 && counts.GetValueOrDefault("metrics") == 2,
                "failed recipient does not block later revisions");

            clock.Advance(TimeSpan.FromSeconds(3));
            await app.Resolve<Outbox>().FlushAsync(CancellationToken.None);
            Assert(counts.GetValueOrDefault("dashboard") == 2 && counts.GetValueOrDefault("metrics") == 3,
                "retry only the undelivered recipient");

            for (int attempt = 1; attempt < Outbox.MaxAttempts; attempt++)
            {
                var delay = Math.Min(Outbox.MaxDelaySeconds,
                    Outbox.InitialDelaySeconds * (1 << Math.Min(attempt - 1, 16)));
                clock.Advance(TimeSpan.FromSeconds(delay));
                await app.Resolve<Outbox>().FlushAsync(CancellationToken.None);
            }

            var status = app.Resolve<Store>().Status();
            Assert(status.Pending == 0 && status.DeadLettered == 1,
                "move exhausted recipients to dead letter");
            Console.WriteLine("PASS per-recipient outbox, backoff and dead letter");
        }
        finally { File.Delete(path); }
    }

    private static void Assert(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException(description);
        Console.WriteLine("PASS " + description);
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 17, 0, 0, 0, TimeSpan.Zero);
        internal DateOnly Today => DateOnly.FromDateTime(now.UtcDateTime);
        internal void Advance(TimeSpan by) => now += by;
        public override DateTimeOffset GetUtcNow() => now;
    }
}
