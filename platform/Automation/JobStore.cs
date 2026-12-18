using Microsoft.Data.Sqlite;

namespace Modules.Automation;

// All transactions use a single connection under a process-local lock. The runner also holds an OS file lease.
internal sealed class JobStore : IDisposable
{
    private readonly SqliteConnection db;
    private readonly object sync = new();
    internal JobStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        db = new(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        Execute("""
            CREATE TABLE IF NOT EXISTS jobs(
              id TEXT PRIMARY KEY, kind TEXT, input TEXT, due INTEGER, priority INTEGER, timer TEXT,
              state TEXT DEFAULT 'queued', attempts INTEGER DEFAULT 0, progress INTEGER DEFAULT 0,
              detail TEXT, result TEXT, error TEXT, checkpoint TEXT);
            CREATE INDEX IF NOT EXISTS ready_jobs ON jobs(state,due);
            CREATE TABLE IF NOT EXISTS schedules(id TEXT PRIMARY KEY, due INTEGER, paused INTEGER DEFAULT 0);
            """);
    }

    private SqliteCommand Command(string sql, params object?[] values)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        for (int i = 0; i < values.Length; i++)
            cmd.Parameters.AddWithValue("$" + (char)('a' + i), values[i] ?? DBNull.Value);
        return cmd;
    }

    internal int Execute(string sql, params object?[] values)
    {
        lock (sync)
        {
            using var cmd = Command(sql, values);
            return cmd.ExecuteNonQuery();
        }
    }

    private object? Scalar(string sql, params object?[] values)
    {
        using var cmd = Command(sql, values);
        return cmd.ExecuteScalar();
    }

    internal void Update(Guid id, string assignment, object? a, object? b = null)
        => Execute("UPDATE jobs SET " + assignment + " WHERE id=$c AND state='running'",a,b,id.ToString());

    internal string? Checkpoint(Guid id)
    {
        lock (sync) return Scalar("SELECT checkpoint FROM jobs WHERE id=$a", id.ToString()) as string;
    }

    internal Guid Insert(string kind, string input, int priority, long due, string? timer = null)
    {
        var id = Guid.NewGuid();
        Execute("INSERT INTO jobs(id,kind,input,priority,due,timer) VALUES($a,$b,$c,$d,$e,$f)",
            id.ToString(),kind,input,priority,due,timer);
        return id;
    }

    internal IReadOnlyList<JobStatus> Recent(int count)
    {
        if (count is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(count));
        lock (sync)
        {
            using var cmd = Command("SELECT id FROM jobs ORDER BY rowid DESC LIMIT $a",count);
            var ids = new List<Guid>();
            using (var row = cmd.ExecuteReader())
                while (row.Read()) ids.Add(Guid.Parse(row.GetString(0)));
            return ids.Select(id => Read(id)!).ToArray();
        }
    }

    internal JobStatus? Read(Guid id)
    {
        lock (sync)
        {
            using var cmd = Command("SELECT kind,state,attempts,progress,detail,result,error FROM jobs WHERE id=$a", id.ToString());
            using var row = cmd.ExecuteReader();
            return !row.Read() ? null : new(id,row.GetString(0),row.GetString(1),row.GetInt32(2),row.GetInt32(3),
                row[4] as string,row[5] as string,row[6] as string);
        }
    }

    internal void Tick(AutomationBuilder.Timer timer, long now)
    {
        var schedule = timer.Schedule;
        lock (sync)
        {
            if (Scalar("""
                SELECT due FROM schedules WHERE id=$a AND paused=0 AND due<=$b AND NOT EXISTS
                  (SELECT 1 FROM jobs WHERE timer=$a AND state IN ('queued','running','uncertain','cancelling'))
                """,schedule.Id,now) is not long due) return;
            var next = long.MaxValue;
            if (schedule.Interval is TimeSpan interval)
            {
                var period = (long)interval.TotalMilliseconds;
                next = checked(due + period * (schedule.CatchUp ? 1 : (now-due)/period+1));
            }
            Execute("BEGIN IMMEDIATE");
            try
            {
                Insert(timer.Kind,timer.Input,0,due,schedule.Id);
                Execute("UPDATE schedules SET due=$a WHERE id=$b",next,schedule.Id);
                Execute("COMMIT");
            }
            catch { Execute("ROLLBACK"); throw; }
        }
    }

    internal (Guid Id,string Kind,string Data,int Attempts)? Claim(long now)
    {
        lock (sync)
        {
            using var cmd = Command("""
                UPDATE jobs SET state='running',attempts=attempts+1,error=NULL
                WHERE id=(SELECT id FROM jobs WHERE state='queued' AND due<=$a ORDER BY priority DESC,due,rowid LIMIT 1)
                RETURNING id,kind,input,attempts
                """,now);
            using var row = cmd.ExecuteReader();
            if (!row.Read()) return null;
            return (Guid.Parse(row.GetString(0)),row.GetString(1),row.GetString(2),row.GetInt32(3));
        }
    }

    public void Dispose() => db.Dispose();
}
