using DevMonitor.Core.Processes;
using Microsoft.Data.Sqlite;

namespace DevMonitor.Core.Storage;

public enum ProcessMetric { Cpu, Memory, Committed, Gpu }

public sealed record ProcessSummary(
    string Name,
    double AverageCpu,
    double PeakCpu,
    long PeakMemory,
    long PeakCommitted,
    long? PeakGpu,
    int PeakCount,
    DateTimeOffset FirstSeen,
    DateTimeOffset LastSeen)
{
    public double RankValue(ProcessMetric metric) => metric switch
    {
        ProcessMetric.Cpu => AverageCpu,
        ProcessMetric.Memory => PeakMemory,
        ProcessMetric.Committed => PeakCommitted,
        _ => PeakGpu ?? 0,
    };
}

// Each sample keeps only the largest consumers by every metric, so a process that is absent from a sample
// was using little at that time.
public sealed class ProcessStore(Database database)
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);
    const int KeptPerMetric = 10;

    readonly Dictionary<string, long> nameIds = [];

    public void Record(DateTimeOffset at, IReadOnlyList<ProcessGroup> groups)
    {
        var kept = groups.OrderByDescending(group => group.Cpu).Take(KeptPerMetric)
            .Concat(groups.OrderByDescending(group => group.Memory).Take(KeptPerMetric))
            .Concat(groups.OrderByDescending(group => group.Committed).Take(KeptPerMetric))
            .Concat(groups.Where(group => group.GpuMemory > 0).OrderByDescending(group => group.GpuMemory).Take(KeptPerMetric))
            .DistinctBy(group => group.Name);

        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        using var insert = Database.Command(connection, """
            INSERT OR REPLACE INTO process_samples (ts, name_id, count, cpu, memory, committed, gpu)
            VALUES ($ts, $name, $count, $cpu, $memory, $committed, $gpu)
            """,
            ("$ts", at.ToUnixTimeSeconds()), ("$name", 0L), ("$count", 0), ("$cpu", 0.0), ("$memory", 0L), ("$committed", 0L), ("$gpu", null));
        foreach (var group in kept)
        {
            insert.Parameters["$name"].Value = NameId(connection, group.Name);
            insert.Parameters["$count"].Value = group.Count;
            insert.Parameters["$cpu"].Value = group.Cpu;
            insert.Parameters["$memory"].Value = group.Memory;
            insert.Parameters["$committed"].Value = group.Committed;
            insert.Parameters["$gpu"].Value = (object?)group.GpuMemory ?? DBNull.Value;
            insert.ExecuteNonQuery();
        }
        Database.Execute(connection, "DELETE FROM process_samples WHERE ts < $before",
            ("$before", (at - Retention).ToUnixTimeSeconds()));
        transaction.Commit();
    }

    long NameId(SqliteConnection connection, string name)
    {
        if (nameIds.TryGetValue(name, out var id))
            return id;
        using var command = Database.Command(connection, """
            INSERT INTO process_names (name) VALUES ($name)
            ON CONFLICT (name) DO UPDATE SET name = excluded.name
            RETURNING id
            """, ("$name", name));
        id = (long)command.ExecuteScalar()!;
        nameIds[name] = id;
        return id;
    }

    public IReadOnlyList<ProcessSummary> Summaries(DateTimeOffset from, DateTimeOffset to)
    {
        using var connection = database.Open();
        using var command = Database.Command(connection, """
            SELECT n.name,
                   SUM(s.cpu) / (SELECT COUNT(DISTINCT ts) FROM process_samples WHERE ts >= $from AND ts < $to),
                   MAX(s.cpu), MAX(s.memory), MAX(s.committed), MAX(s.gpu), MAX(s.count), MIN(s.ts), MAX(s.ts)
            FROM process_samples s JOIN process_names n ON n.id = s.name_id
            WHERE s.ts >= $from AND s.ts < $to
            GROUP BY s.name_id
            """, ("$from", from.ToUnixTimeSeconds()), ("$to", to.ToUnixTimeSeconds()));
        using var reader = command.ExecuteReader();
        var summaries = new List<ProcessSummary>();
        while (reader.Read())
            summaries.Add(new(
                reader.GetString(0), reader.GetDouble(1), reader.GetDouble(2), reader.GetInt64(3), reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetInt64(5), reader.GetInt32(6),
                DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(7)), DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(8))));
        return summaries;
    }

    public IReadOnlyDictionary<string, IReadOnlyList<HistoryPoint>> History(
        IReadOnlyList<string> names, ProcessMetric metric, DateTimeOffset from, DateTimeOffset to, int points = 600)
    {
        var history = names.ToDictionary(name => name, _ => (IReadOnlyList<HistoryPoint>)new List<HistoryPoint>());
        if (names.Count == 0)
            return history;
        var column = metric switch
        {
            ProcessMetric.Cpu => "cpu",
            ProcessMetric.Memory => "memory",
            ProcessMetric.Committed => "committed",
            _ => "gpu",
        };
        var bucket = Math.Max(1, (long)(to - from).TotalSeconds / Math.Max(1, points));
        var parameters = names.Select((name, index) => ($"$n{index}", (object?)name))
            .Append(("$from", from.ToUnixTimeSeconds())).Append(("$to", to.ToUnixTimeSeconds())).ToArray();

        using var connection = database.Open();
        using var command = Database.Command(connection, $"""
            SELECT n.name, s.ts / {bucket} * {bucket} AS bucket, MIN(s.{column}), AVG(s.{column}), MAX(s.{column})
            FROM process_samples s JOIN process_names n ON n.id = s.name_id
            WHERE n.name IN ({string.Join(", ", names.Select((_, index) => $"$n{index}"))})
              AND s.ts >= $from AND s.ts < $to AND s.{column} IS NOT NULL
            GROUP BY s.name_id, bucket ORDER BY bucket
            """, parameters);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            ((List<HistoryPoint>)history[reader.GetString(0)]).Add(new(DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(1)),
                reader.GetDouble(2), reader.GetDouble(3), reader.GetDouble(4)));
        return history;
    }
}
