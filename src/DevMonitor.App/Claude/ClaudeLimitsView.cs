using DevMonitor.App.Controls;
using DevMonitor.App.Shell;
using DevMonitor.Core.Claude;

namespace DevMonitor.App.Claude;

public sealed class ClaudeLimitsView : LiveView
{
    readonly Section section;
    readonly UsageRows rows = new();

    public ClaudeLimitsView(AppServices services, string title) : base(services)
    {
        section = new Section { Title = title, Content = rows.Panel };
        Content = section;
    }

    protected override void Refresh(DateTimeOffset now)
    {
        var state = Services.Collector.Claude;
        section.ShowState(state, now);
        var usage = state.Value;

        var shown = new List<UsageRow>
        {
            new("five_hour", "5-hour", usage?.FiveHour?.Utilization, usage?.FiveHour?.ResetsAt, ClaudeUsage.FiveHourLength),
            new("seven_day", "Weekly", usage?.SevenDay?.Utilization, usage?.SevenDay?.ResetsAt, ClaudeUsage.WeekLength),
        };
        foreach (var (name, window) in usage?.ModelWindows ?? new Dictionary<string, UsageWindow>())
            shown.Add(new("seven_day_" + name, ModelWindowLabel(name), window.Utilization, window.ResetsAt, ClaudeUsage.WeekLength));

        rows.Show(shown, now);
    }

    static string ModelWindowLabel(string name) => name switch
    {
        "opus" => "Weekly Opus",
        "sonnet" => "Weekly Sonnet",
        _ => "Weekly " + name.Replace('_', ' '),
    };
}
