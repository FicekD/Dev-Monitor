using Avalonia.Controls;
using DevMonitor.App.Claude;
using DevMonitor.App.Codex;
using DevMonitor.App.Controls;
using DevMonitor.App.Shell;

namespace DevMonitor.App.Usage;

public sealed class LlmPage : UserControl
{
    public LlmPage(AppServices services) =>
        Content = Pages.Layout("LLM", null,
            new ClaudeLimitsView(services, "Claude"),
            new CodexLimitsView(services, "Codex", detailed: true),
            new UsageHistoryView(services, "Claude history", "claude", ("five_hour", "5-hour"), ("seven_day", "Weekly"),
                services.Snapshots.ClaudeHistory, () =>
                {
                    var usage = services.Collector.Claude.Value;
                    return (usage?.FiveHour?.Utilization, usage?.SevenDay?.Utilization);
                }),
            new UsageHistoryView(services, "Codex history", "codex", ("primary", "Primary"), ("secondary", "Secondary"),
                services.Snapshots.CodexHistory, () =>
                {
                    var main = services.Collector.Codex.Value?.Main;
                    return (main?.Primary?.UsedPercent, main?.Secondary?.UsedPercent);
                }));
}
