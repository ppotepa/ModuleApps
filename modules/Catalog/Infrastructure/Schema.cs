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
        if (version is < 0 or > 1) throw new ModuleError("unsupported_schema");
        if (version == 0)
        {
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS days (
                    day INTEGER PRIMARY KEY, synced INTEGER NOT NULL,
                    payload TEXT NOT NULL, revision INTEGER NOT NULL);
                """;
            cmd.ExecuteNonQuery();
            Verify(cmd);
            cmd.CommandText = "PRAGMA user_version = 1";
            cmd.ExecuteNonQuery();
        }
        else Verify(cmd);
        tx.Commit();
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
        if ((long)cmd.ExecuteScalar()! != 1) throw new ModuleError("unsupported_schema");
        Verify(cmd);
        cmd.CommandText = "INSERT INTO days(day,synced,payload,revision) VALUES(-1,0,'[]',0)";
        cmd.ExecuteNonQuery();
        cmd.CommandText = "SELECT payload FROM days WHERE day=-1";
        if (cmd.ExecuteScalar() as string != "[]") throw new ModuleError("storage_unavailable");
        tx.Rollback();
    }
}
