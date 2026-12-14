using System.CommandLine;
using DevMonitor.Core;
using DevMonitor.Core.Processes;
using DevMonitor.Core.Storage;
using DevMonitor.Windows;

namespace DevMonitor.Cli;

static class ProcessCommands
{
    public static IEnumerable<Command> Create()
    {
        var range = new Option<string?>("--range") { Description = "Show stored history for this time range instead of live usage" };
        range.AcceptOnlyFromAmong("1h", "24h", "7d", "30d");
        var from = new Option<DateTime?>("--from") { Description = "Start of a stored time range in local time, such as '2026-12-13 23:30'" };
        var to = new Option<DateTime?>("--to") { Description = "End of a stored time range in local time, now when omitted" };
        var sort = new Option<string>("--sort") { Description = "Column to sort by", DefaultValueFactory = _ => "cpu" };
        sort.AcceptOnlyFromAmong("cpu", "memory", "committed", "gpu");
        var top = new Option<int>("--top") { Description = "Number of rows", DefaultValueFactory = _ => 20 };
        var processes = new Command("processes", "Processes grouped by name, live or from stored history") { range, from, to, sort, top };
        processes.SetAction(result =>
        {
            var metric = Enum.Parse<ProcessMetric>(result.GetValue(sort)!, ignoreCase: true);
            var rows = Math.Max(1, result.GetValue(top));
            if (result.GetValue(range) is null && result.GetValue(from) is null)
                Live(metric, rows);
            else
                Stored(result.GetValue(range), result.GetValue(from), result.GetValue(to), metric, rows);
        });
        yield return processes;
    }

    static void Live(ProcessMetric metric, int rows)
    {
        using var sampler = new ProcessSampler(new GpuProcessMemory());
        sampler.Sample();
        Thread.Sleep(1000);
        var groups = sampler.Sample();
        Console.WriteLine($"{"Name",-32} {"Count",5} {"CPU",7} {"Memory",11} {"Committed",11} {"GPU memory",11}");
        foreach (var group in groups.OrderByDescending(group => metric switch
        {
            ProcessMetric.Cpu => group.Cpu,
            ProcessMetric.Memory => group.Memory,
            ProcessMetric.Committed => group.Committed,
            _ => group.GpuMemory ?? 0,
        }).Take(rows))
            Console.WriteLine($"{group.Name,-32} {group.Count,5} {group.Cpu,6:0.0}% {Format.Bytes(group.Memory),11} "
                + $"{Format.Bytes(group.Committed),11} {Format.Bytes(group.GpuMemory),11}");
        Console.WriteLine($"{groups.Count} process names, {groups.Sum(group => group.Count)} processes.");
    }

    static void Stored(string? range, DateTime? from, DateTime? to, ProcessMetric metric, int rows)
    {
        var end = to is { } until ? new DateTimeOffset(until) : DateTimeOffset.UtcNow;
        var start = from is { } since ? new DateTimeOffset(since) : end - range switch
        {
            "1h" => TimeSpan.FromHours(1),
            "7d" => TimeSpan.FromDays(7),
            "30d" => TimeSpan.FromDays(30),
            _ => TimeSpan.FromHours(24),
        };
        var summaries = new ProcessStore(new Database(AppPaths.Database)).Summaries(start, end);
        Console.WriteLine($"{Format.Time(start)} to {Format.Time(end)}");
        Console.WriteLine($"{"Name",-32} {"Count",5} {"Avg CPU",8} {"Peak CPU",9} {"Memory",11} {"Committed",11} {"GPU memory",11}  Seen");
        foreach (var summary in summaries.OrderByDescending(summary => summary.RankValue(metric)).Take(rows))
            Console.WriteLine($"{summary.Name,-32} {summary.PeakCount,5} {summary.AverageCpu,7:0.0}% {summary.PeakCpu,8:0.0}% "
                + $"{Format.Bytes(summary.PeakMemory),11} {Format.Bytes(summary.PeakCommitted),11} {Format.Bytes(summary.PeakGpu),11}  "
                + $"{summary.FirstSeen.ToLocalTime():MM-dd HH:mm} to {summary.LastSeen.ToLocalTime():MM-dd HH:mm}");
        Console.WriteLine($"{summaries.Count} process names. Count, memory and peak CPU are the highest values in the range.");
    }
}
