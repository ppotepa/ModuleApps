using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Modules;
using Neo;

namespace Catalog;

internal sealed partial class Store
{
    public void Initialize()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var db = Open(true);
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "PRAGMA user_version";
        var version = (long)cmd.ExecuteScalar()!;
        if (version is < 0 or > 3) throw new ModuleError("unsupported_schema");
        if (version == 0)
        {
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS days (
                    day INTEGER PRIMARY KEY, synced INTEGER NOT NULL,
                    payload TEXT NOT NULL, revision INTEGER NOT NULL);
                """;
            cmd.ExecuteNonQuery();
        }
        Verify(cmd);
        if (version < 2)
        {
            cmd.CommandText = """
                CREATE TABLE catalog_outbox (
                    revision INTEGER PRIMARY KEY, first_day INTEGER NOT NULL, last_day INTEGER NOT NULL);
                PRAGMA user_version = 2;
                """;
            cmd.ExecuteNonQuery();
        }
        if (version < 3)
        {
            cmd.CommandText = """
                ALTER TABLE catalog_outbox ADD COLUMN payload TEXT;
                ALTER TABLE catalog_outbox ADD COLUMN created_utc INTEGER NOT NULL DEFAULT 0;
                CREATE TABLE catalog_outbox_delivery (
                    revision INTEGER NOT NULL,
                    recipient TEXT NOT NULL,
                    attempts INTEGER NOT NULL DEFAULT 0,
                    next_attempt INTEGER NOT NULL,
                    delivered_utc INTEGER,
                    dead_lettered_utc INTEGER,
                    last_error TEXT,
                    PRIMARY KEY(revision, recipient),
                    FOREIGN KEY(revision) REFERENCES catalog_outbox(revision) ON DELETE CASCADE);
                """;
            cmd.ExecuteNonQuery();
            MigrateOutbox(cmd);
            cmd.CommandText = "PRAGMA user_version = 3";
            cmd.ExecuteNonQuery();
        }
        VerifyOutbox(cmd);
        tx.Commit();
    }

    private static void VerifyOutbox(SqliteCommand cmd)
    {
        cmd.CommandText = "SELECT revision, first_day, last_day, payload, created_utc FROM catalog_outbox LIMIT 0";
        cmd.ExecuteNonQuery();
        cmd.CommandText = "SELECT revision, recipient, attempts, next_attempt, delivered_utc, dead_lettered_utc, last_error FROM catalog_outbox_delivery LIMIT 0";
        cmd.ExecuteNonQuery();
    }

    private void MigrateOutbox(SqliteCommand cmd)
    {
        cmd.CommandText = "SELECT revision, first_day, last_day FROM catalog_outbox ORDER BY revision";
        var old = new List<(long Revision, int First, int Last)>();
        using (var rows = cmd.ExecuteReader())
            while (rows.Read()) old.Add((rows.GetInt64(0), rows.GetInt32(1), rows.GetInt32(2)));

        var recipients = events.Recipients.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        foreach (var row in old)
        {
            var message = new ApproachesChanged(DateOnly.FromDayNumber(row.First),
                DateOnly.FromDayNumber(row.Last), row.Revision);
            cmd.Parameters.Clear();
            cmd.CommandText = "UPDATE catalog_outbox SET payload=$payload,created_utc=$created WHERE revision=$revision";
            cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(message));
            cmd.Parameters.AddWithValue("$created", clock.GetUtcNow().ToUnixTimeSeconds());
            cmd.Parameters.AddWithValue("$revision", row.Revision);
            cmd.ExecuteNonQuery();
            foreach (var recipient in recipients)
            {
                cmd.Parameters.Clear();
                cmd.CommandText = """
                    INSERT INTO catalog_outbox_delivery(revision,recipient,next_attempt)
                    VALUES ($revision,$recipient,$now)
                    """;
                cmd.Parameters.AddWithValue("$revision", row.Revision);
                cmd.Parameters.AddWithValue("$recipient", recipient);
                cmd.Parameters.AddWithValue("$now", clock.GetUtcNow().ToUnixTimeSeconds());
                cmd.ExecuteNonQuery();
            }
            if (recipients.Length == 0)
            {
                cmd.Parameters.Clear();
                cmd.CommandText = "DELETE FROM catalog_outbox WHERE revision=$revision";
                cmd.Parameters.AddWithValue("$revision", row.Revision);
                cmd.ExecuteNonQuery();
            }
        }
    }

    private static void Verify(SqliteCommand cmd)
    {
        cmd.CommandText = "PRAGMA table_xinfo(days)";
        using var reader = cmd.ExecuteReader();
        var actual = new List<string>();
        while (reader.Read())
            actual.Add($"{reader.GetString(1)}:{reader.GetString(2).ToUpperInvariant()}:{reader.GetInt32(3)}:{reader.GetInt32(5)}:{reader.GetInt32(6)}");
        if (!actual.SequenceEqual(["day:INTEGER:0:1:0", "synced:INTEGER:1:0:0", "payload:TEXT:1:0:0", "revision:INTEGER:1:0:0"]))
            throw new ModuleError("schema_mismatch");
    }

    public void CheckWrite()
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "PRAGMA user_version";
        if ((long)cmd.ExecuteScalar()! != 3) throw new ModuleError("unsupported_schema");
        Verify(cmd);
        VerifyOutbox(cmd);
        cmd.CommandText = "INSERT INTO days(day,synced,payload,revision) VALUES(-1,0,'[]',0)";
        cmd.ExecuteNonQuery();
        cmd.CommandText = "SELECT payload FROM days WHERE day=-1";
        if (cmd.ExecuteScalar() as string != "[]") throw new ModuleError("storage_unavailable");
        tx.Rollback();
    }
}
