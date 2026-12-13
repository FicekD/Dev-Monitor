using System.Text.Json;
using DevMonitor.Core.Claude;
using DevMonitor.Core.Codex;
using DevMonitor.Core.GitHub;
using Microsoft.Data.Sqlite;

namespace DevMonitor.Core.Storage;

public readonly record struct UsagePoint(DateTimeOffset Time, double? Primary, double? Secondary);

public readonly record struct GitHubPoint(DateTimeOffset Time, double Amount);

public sealed class SnapshotStore(Database database)
{
    public IReadOnlyList<UsagePoint> ClaudeHistory(DateTimeOffset from, DateTimeOffset to, int points = 1000) =>
        UsageHistory("claude_snapshots", "five_hour", "seven_day", Collector.ClaudeInterval, from, to, points);

    public IReadOnlyList<UsagePoint> CodexHistory(DateTimeOffset from, DateTimeOffset to, int points = 1000) =>
        UsageHistory("codex_snapshots", "primary_used", "secondary_used", Collector.CodexInterval, from, to, points);

    IReadOnlyList<UsagePoint> UsageHistory(string table, string primary, string secondary, TimeSpan interval,
        DateTimeOffset from, DateTimeOffset to, int points)
    {
        var bucket = Math.Max((long)interval.TotalSeconds, (long)(to - from).TotalSeconds / Math.Max(1, points));
        using var connection = database.Open();
        using var command = Database.Command(connection, $"""
            SELECT ts / {bucket} * {bucket} AS bucket, MAX({primary}), MAX({secondary}) FROM {table}
            WHERE ts >= $from AND ts < $to GROUP BY bucket ORDER BY bucket
            """, ("$from", from.ToUnixTimeSeconds()), ("$to", to.ToUnixTimeSeconds()));
        using var reader = command.ExecuteReader();
        var history = new List<UsagePoint>();
        while (reader.Read())
            history.Add(new(DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(0)),
                reader.IsDBNull(1) ? null : reader.GetDouble(1),
                reader.IsDBNull(2) ? null : reader.GetDouble(2)));
        return history;
    }

    public IReadOnlyList<GitHubPoint> GitHubHistory(DateTimeOffset from, DateTimeOffset to)
    {
        using var connection = database.Open();
        using var command = Database.Command(connection,
            "SELECT ts, skus FROM github_snapshots WHERE ts >= $from AND ts < $to ORDER BY ts",
            ("$from", from.ToUnixTimeSeconds()), ("$to", to.ToUnixTimeSeconds()));
        using var reader = command.ExecuteReader();
        var history = new List<GitHubPoint>();
        while (reader.Read())
        {
            var skus = JsonSerializer.Deserialize<Dictionary<string, SkuUsage>>(reader.GetString(1)) ?? [];
            history.Add(new(DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(0)), skus.Values.Sum(sku => sku.Amount)));
        }
        return history;
    }

    public void Save(ClaudeUsage usage)
    {
        using var connection = database.Open();
        Database.Execute(connection, """
            INSERT OR REPLACE INTO claude_snapshots (ts, five_hour, five_hour_resets, seven_day, seven_day_resets, model_windows)
            VALUES ($ts, $fiveHour, $fiveHourResets, $sevenDay, $sevenDayResets, $modelWindows)
            """,
            ("$ts", usage.FetchedAt.ToUnixTimeSeconds()),
            ("$fiveHour", usage.FiveHour?.Utilization),
            ("$fiveHourResets", usage.FiveHour?.ResetsAt?.ToUnixTimeSeconds()),
            ("$sevenDay", usage.SevenDay?.Utilization),
            ("$sevenDayResets", usage.SevenDay?.ResetsAt?.ToUnixTimeSeconds()),
            ("$modelWindows", JsonSerializer.Serialize(usage.ModelWindows)));
    }

    public ClaudeUsage? LatestClaude()
    {
        using var connection = database.Open();
        using var command = Database.Command(connection, """
            SELECT ts, five_hour, five_hour_resets, seven_day, seven_day_resets, model_windows
            FROM claude_snapshots ORDER BY ts DESC LIMIT 1
            """);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return null;
        return new(
            DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(0)),
            ReadWindow(reader, 1),
            ReadWindow(reader, 3),
            JsonSerializer.Deserialize<Dictionary<string, UsageWindow>>(reader.GetString(5)) ?? []);
    }

    static UsageWindow? ReadWindow(SqliteDataReader reader, int column)
    {
        double? utilization = reader.IsDBNull(column) ? null : reader.GetDouble(column);
        DateTimeOffset? resetsAt = reader.IsDBNull(column + 1) ? null : DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(column + 1));
        return utilization is null && resetsAt is null ? null : new(utilization, resetsAt);
    }

    public void Save(CodexUsage usage)
    {
        using var connection = database.Open();
        Database.Execute(connection, """
            INSERT OR REPLACE INTO codex_snapshots (ts, primary_used, secondary_used, limits)
            VALUES ($ts, $primary, $secondary, $limits)
            """,
            ("$ts", usage.FetchedAt.ToUnixTimeSeconds()),
            ("$primary", usage.Main?.Primary?.UsedPercent),
            ("$secondary", usage.Main?.Secondary?.UsedPercent),
            ("$limits", JsonSerializer.Serialize(usage.Limits)));
    }

    public CodexUsage? LatestCodex()
    {
        using var connection = database.Open();
        using var command = Database.Command(connection, "SELECT ts, limits FROM codex_snapshots ORDER BY ts DESC LIMIT 1");
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? new(DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(0)),
                JsonSerializer.Deserialize<Dictionary<string, CodexLimit>>(reader.GetString(1)) ?? [])
            : null;
    }

    public void Save(ActionsUsage usage)
    {
        using var connection = database.Open();
        Database.Execute(connection, """
            INSERT OR REPLACE INTO github_snapshots (ts, plan, included_amount, skus, resets_on)
            VALUES ($ts, $plan, $included, $skus, $resetsOn)
            """,
            ("$ts", usage.FetchedAt.ToUnixTimeSeconds()),
            ("$plan", usage.Plan),
            ("$included", usage.IncludedAmount),
            ("$skus", JsonSerializer.Serialize(usage.Skus)),
            ("$resetsOn", usage.ResetsOn.ToString("O")));
    }

    public ActionsUsage? LatestGitHub()
    {
        using var connection = database.Open();
        using var command = Database.Command(connection,
            "SELECT ts, plan, included_amount, skus, resets_on FROM github_snapshots ORDER BY ts DESC LIMIT 1");
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return null;
        return new(
            DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(0)),
            reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetDouble(2),
            JsonSerializer.Deserialize<Dictionary<string, SkuUsage>>(reader.GetString(3)) ?? [],
            DateOnly.ParseExact(reader.GetString(4), "O"));
    }
}
