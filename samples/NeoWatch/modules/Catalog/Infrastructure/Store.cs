using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Modules;
using Neo;

namespace Catalog;

internal sealed partial class Store(string path, string source, TimeProvider clock,
    IRecipientPublisher<ApproachesChanged> events)
{
    private readonly string[] recipients = events.Recipients
        .Where(recipient => !string.IsNullOrWhiteSpace(recipient))
        .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    public SqliteConnection Open(bool create = false)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
            ForeignKeys = true,
            DefaultTimeout = 1,
            Mode = create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite
        }.ToString());
        db.Open();
        return db;
    }

    public (long Revision, Dictionary<int, DateTimeOffset> Times) Coverage(RefreshApproaches range)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT coalesce(max(revision),0) FROM days;
            SELECT day,synced FROM days WHERE day BETWEEN $first AND $last;
            """;
        cmd.Parameters.AddWithValue("$first", range.From.DayNumber);
        cmd.Parameters.AddWithValue("$last", range.To.DayNumber);
        using var rows = cmd.ExecuteReader();
        rows.Read();
        var revision = rows.GetInt64(0);
        rows.NextResult();
        var times = new Dictionary<int, DateTimeOffset>();
        while (rows.Read()) times[rows.GetInt32(0)] = DateTimeOffset.FromUnixTimeSeconds(rows.GetInt64(1));
        return (revision, times);
    }

    public ApproachesResult Load(GetApproaches query)
    {
        Dates.Validate(query.From, query.To);
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT coalesce(max(revision),0) FROM days";
        long rev = (long)cmd.ExecuteScalar()!;
        cmd.CommandText = "SELECT synced, payload FROM days WHERE day BETWEEN $start AND $end ORDER BY day";
        cmd.Parameters.AddWithValue("$start", query.From.DayNumber);
        cmd.Parameters.AddWithValue("$end", query.To.DayNumber);
        using var rows = cmd.ExecuteReader();
        var items = new List<Approach>();
        int count = 0;
        long oldest = long.MaxValue;
        while (rows.Read())
        {
            oldest = Math.Min(oldest, rows.GetInt64(0));
            items.AddRange(JsonSerializer.Deserialize<Approach[]>(rows.GetString(1))!);
            count++;
        }
        return new(items.OrderBy(a => a.AtUtc).ToArray(), count == query.To.DayNumber - query.From.DayNumber + 1,
            count == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(oldest), rev, source);
    }

    public long Save(RefreshApproaches range, Approach[] items, CancellationToken ct)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT coalesce(max(revision),0)+1 FROM days";
        long rev = (long)cmd.ExecuteScalar()!;
        long now = clock.GetUtcNow().ToUnixTimeSeconds();
        var groups = items.DistinctBy(a => (a.ObjectId, a.AtUtc)).ToLookup(a => DateOnly.FromDateTime(a.AtUtc.UtcDateTime).DayNumber);
        for (int day = range.From.DayNumber; day <= range.To.DayNumber; day++)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = "INSERT OR REPLACE INTO days(day,synced,payload,revision) VALUES ($day,$now,$data,$rev)";
            cmd.Parameters.AddWithValue("$day", day);
            cmd.Parameters.AddWithValue("$now", now);
            cmd.Parameters.AddWithValue("$data", JsonSerializer.Serialize(groups[day].ToArray()));
            cmd.Parameters.AddWithValue("$rev", rev);
            cmd.ExecuteNonQuery();
        }
        cmd.Parameters.Clear();
        if (recipients.Length > 0)
        {
            var message = new ApproachesChanged(range.From, range.To, rev);
            cmd.CommandText = """
                INSERT INTO catalog_outbox(revision,first_day,last_day,payload,created_utc)
                VALUES ($rev,$first,$last,$payload,$now)
                """;
            cmd.Parameters.AddWithValue("$rev", rev);
            cmd.Parameters.AddWithValue("$first", range.From.DayNumber);
            cmd.Parameters.AddWithValue("$last", range.To.DayNumber);
            cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(message));
            cmd.Parameters.AddWithValue("$now", clock.GetUtcNow().ToUnixTimeSeconds());
            cmd.ExecuteNonQuery();
            foreach (var recipient in recipients)
            {
                cmd.Parameters.Clear();
                cmd.CommandText = """
                    INSERT INTO catalog_outbox_delivery(revision,recipient,next_attempt)
                    VALUES ($rev,$recipient,$now)
                    """;
                cmd.Parameters.AddWithValue("$rev", rev);
                cmd.Parameters.AddWithValue("$recipient", recipient);
                cmd.Parameters.AddWithValue("$now", clock.GetUtcNow().ToUnixTimeSeconds());
                cmd.ExecuteNonQuery();
            }
        }
        ct.ThrowIfCancellationRequested();
        tx.Commit();
        return rev;
    }
}
