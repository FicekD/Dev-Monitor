using System.Text.Json;

namespace DevMonitor.Core.Codex;

public sealed record CodexWindow(double UsedPercent, int? DurationMinutes, DateTimeOffset? ResetsAt)
{
    public string Label(string fallback) => DurationMinutes switch
    {
        10_080 => "Weekly",
        > 0 and var minutes when minutes % 1_440 == 0 => $"{minutes / 1_440}-day",
        > 0 and var minutes when minutes % 60 == 0 => $"{minutes / 60}-hour",
        > 0 and var minutes => $"{minutes}-minute",
        _ => fallback,
    };
}

public sealed record CodexLimit(string? Name, CodexWindow? Primary, CodexWindow? Secondary);

public sealed record CodexUsage(DateTimeOffset FetchedAt, IReadOnlyDictionary<string, CodexLimit> Limits)
{
    public CodexLimit? Main => Limits.GetValueOrDefault("codex");

    public static CodexUsage Parse(JsonElement result, DateTimeOffset fetchedAt)
    {
        var limits = new Dictionary<string, CodexLimit>(StringComparer.Ordinal);
        if (Property(result, "rateLimitsByLimitId") is { ValueKind: JsonValueKind.Object } byId)
            foreach (var item in byId.EnumerateObject())
                if (ReadLimit(item.Value) is { } limit)
                    limits[item.Name] = limit;

        var legacy = Property(result, "rateLimits");
        if (ReadLimit(legacy) is { } fallback)
            limits.TryAdd(ReadString(legacy, "limitId") ?? "codex", fallback);

        if (limits.Count == 0)
            throw new InvalidOperationException("Codex did not report usage limits for this account.");
        return new(fetchedAt, limits);
    }

    static CodexLimit? ReadLimit(JsonElement element)
    {
        var primary = ReadWindow(Property(element, "primary"));
        var secondary = ReadWindow(Property(element, "secondary"));
        return primary is null && secondary is null ? null : new(ReadString(element, "limitName"), primary, secondary);
    }

    static CodexWindow? ReadWindow(JsonElement element)
    {
        var percent = Property(element, "usedPercent");
        if (percent.ValueKind != JsonValueKind.Number || !percent.TryGetDouble(out var used) || !double.IsFinite(used) || used < 0)
            return null;

        var duration = Property(element, "windowDurationMins");
        var reset = Property(element, "resetsAt");
        return new(used,
            duration.ValueKind == JsonValueKind.Number && duration.TryGetInt32(out var minutes) && minutes > 0 ? minutes : null,
            reset.ValueKind == JsonValueKind.Number && reset.TryGetInt64(out var unix) && unix is >= 0 and <= 253402300799
                ? DateTimeOffset.FromUnixTimeSeconds(unix) : null);
    }

    static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    static string? ReadString(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
}
