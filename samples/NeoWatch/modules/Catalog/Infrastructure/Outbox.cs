using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Modules;
using Neo;

namespace Catalog;

internal sealed record OutboxDelivery(long Revision, string Recipient, int Attempts, ApproachesChanged Message);
internal sealed record OutboxStatus(long Pending, long DeadLettered, long OldestPendingSeconds);

internal sealed partial class Store
{
    internal IReadOnlyList<OutboxDelivery> DueDeliveries(int limit = 32)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT d.revision,d.recipient,d.attempts,o.payload
            FROM catalog_outbox_delivery d
            JOIN catalog_outbox o ON o.revision=d.revision
            WHERE d.delivered_utc IS NULL AND d.dead_lettered_utc IS NULL AND d.next_attempt <= $now
            ORDER BY d.revision,d.recipient LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$now", clock.GetUtcNow().ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$limit", limit);
        using var rows = cmd.ExecuteReader();
        var result = new List<OutboxDelivery>();
        while (rows.Read())
            result.Add(new(rows.GetInt64(0), rows.GetString(1), rows.GetInt32(2),
                JsonSerializer.Deserialize<ApproachesChanged>(rows.GetString(3))
                ?? throw new InvalidDataException("Invalid Catalog outbox event")));
        return result;
    }

    internal void Acknowledge(OutboxDelivery delivery)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            UPDATE catalog_outbox_delivery SET delivered_utc=$now,last_error=NULL
            WHERE revision=$revision AND recipient=$recipient AND delivered_utc IS NULL AND dead_lettered_utc IS NULL
            """;
        cmd.Parameters.AddWithValue("$now", clock.GetUtcNow().ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$revision", delivery.Revision);
        cmd.Parameters.AddWithValue("$recipient", delivery.Recipient);
        cmd.ExecuteNonQuery();
        cmd.Parameters.Clear();
        cmd.CommandText = """
            DELETE FROM catalog_outbox
            WHERE revision=$revision
              AND NOT EXISTS(SELECT 1 FROM catalog_outbox_delivery
                WHERE revision=$revision AND delivered_utc IS NULL AND dead_lettered_utc IS NULL)
              AND NOT EXISTS(SELECT 1 FROM catalog_outbox_delivery
                WHERE revision=$revision AND dead_lettered_utc IS NOT NULL)
            """;
        cmd.Parameters.AddWithValue("$revision", delivery.Revision);
        cmd.ExecuteNonQuery();
        transaction.Commit();
    }

    internal bool FailDelivery(OutboxDelivery delivery, string error)
    {
        int attempts = delivery.Attempts + 1;
        bool deadLettered = attempts >= Outbox.MaxAttempts;
        int delaySeconds = Math.Min(Outbox.MaxDelaySeconds,
            Outbox.InitialDelaySeconds * (1 << Math.Min(attempts - 1, 16)));
        long now = clock.GetUtcNow().ToUnixTimeSeconds();
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            UPDATE catalog_outbox_delivery
            SET attempts=$attempts,next_attempt=$next,
                dead_lettered_utc=$dead,last_error=$error
            WHERE revision=$revision AND recipient=$recipient
              AND delivered_utc IS NULL AND dead_lettered_utc IS NULL
            """;
        cmd.Parameters.AddWithValue("$attempts", attempts);
        cmd.Parameters.AddWithValue("$next", now + delaySeconds);
        cmd.Parameters.AddWithValue("$dead", deadLettered ? now : DBNull.Value);
        cmd.Parameters.AddWithValue("$error", error.Length <= 120 ? error : error[..120]);
        cmd.Parameters.AddWithValue("$revision", delivery.Revision);
        cmd.Parameters.AddWithValue("$recipient", delivery.Recipient);
        cmd.ExecuteNonQuery();
        return deadLettered;
    }

    internal OutboxStatus Status()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT
              sum(CASE WHEN delivered_utc IS NULL AND dead_lettered_utc IS NULL THEN 1 ELSE 0 END),
              sum(CASE WHEN dead_lettered_utc IS NOT NULL THEN 1 ELSE 0 END),
              min(CASE WHEN delivered_utc IS NULL AND dead_lettered_utc IS NULL THEN o.created_utc END)
            FROM catalog_outbox_delivery d
            JOIN catalog_outbox o ON o.revision=d.revision
            """;
        using var rows = cmd.ExecuteReader();
        rows.Read();
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        long pending = rows.IsDBNull(0) ? 0 : rows.GetInt64(0);
        long dead = rows.IsDBNull(1) ? 0 : rows.GetInt64(1);
        long oldest = rows.IsDBNull(2) ? 0 : Math.Max(0, now - rows.GetInt64(2));
        return new(pending, dead, oldest);
    }
}

internal sealed class Outbox(Store store, IRecipientPublisher<ApproachesChanged> events, ILogger<Outbox> logger)
{
    private readonly SemaphoreSlim gate = new(1);
    // Coalesce wake-ups. SQLite owns the backlog and recovers missed signals.
    private readonly System.Threading.Channels.Channel<bool> wake =
        System.Threading.Channels.Channel.CreateBounded<bool>(1);
    internal void Signal() => wake.Writer.TryWrite(true);

    internal async Task WaitAsync(CancellationToken ct)
    {
        using var interval = CancellationTokenSource.CreateLinkedTokenSource(ct);
        interval.CancelAfter(TimeSpan.FromSeconds(1));
        try { await wake.Reader.ReadAsync(interval.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }

    internal const int MaxAttempts = 8;
    internal const int InitialDelaySeconds = 3;
    internal const int MaxDelaySeconds = 300;

    internal async Task FlushAsync(CancellationToken ct)
    {
        if (!gate.Wait(0)) return;
        try
        {
            foreach (var delivery in store.DueDeliveries())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await events.PublishToAsync(delivery.Recipient, delivery.Message, ct);
                    store.Acknowledge(delivery);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    var error = ex is ModuleError module ? module.Message : ex.GetType().Name;
                    if (store.FailDelivery(delivery, error))
                        logger.LogError("Catalog outbox moved revision {Revision} for {Recipient} to dead letter after {Attempts} attempts ({Reason})",
                            delivery.Revision, delivery.Recipient, delivery.Attempts + 1, error);
                    else
                        logger.LogWarning("Catalog outbox scheduled retry {Attempt} for revision {Revision} to {Recipient} ({Reason})",
                            delivery.Attempts + 1, delivery.Revision, delivery.Recipient, error);
                }
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Catalog notification retained for retry ({Reason})", ex.GetType().Name);
        }
        finally { gate.Release(); }
    }
}

internal sealed class OutboxWorker(Outbox outbox, IAvailability application) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (application.Ready) await outbox.FlushAsync(ct);
            await outbox.WaitAsync(ct);
        }
    }
}

internal sealed class OutboxHealth(Store store) : IReadinessCheck
{
    public Task<CheckResult> CheckAsync(CancellationToken ct)
    {
        var state = store.Status();
        return Task.FromResult(new CheckResult(true,
            $"pending={state.Pending};dead_lettered={state.DeadLettered};oldest_pending_seconds={state.OldestPendingSeconds}"));
    }
}
