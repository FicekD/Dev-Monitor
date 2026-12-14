using Avalonia.Controls;
using DevMonitor.App.Claude;
using DevMonitor.App.Codex;
using DevMonitor.App.Controls;
using DevMonitor.App.Shell;

namespace DevMonitor.App.Usage;

public sealed class LlmPage : UserControl
{
    public LlmPage(AppServices services)
    {
        var claude = new StackPanel { Spacing = 36 };
        claude.Children.Add(new ClaudeLimitsView(services, "Claude"));
        claude.Children.Add(new UsageHistoryView(services, "Claude history", "claude", ("five_hour", "5-hour"), ("seven_day", "Weekly"),
            services.Snapshots.ClaudeHistory, () =>
            {
                var usage = services.Collector.Claude.Value;
                return (usage?.FiveHour?.Utilization, usage?.SevenDay?.Utilization);
            }));
        var codex = new StackPanel { Spacing = 36 };
        codex.Children.Add(new CodexLimitsView(services, "Codex", detailed: true));
        codex.Children.Add(new UsageHistoryView(services, "Codex history", "codex", ("primary", "Primary"), ("secondary", "Secondary"),
            services.Snapshots.CodexHistory, () =>
            {
                var main = services.Collector.Codex.Value?.Main;
                return (main?.Primary?.UsedPercent, main?.Secondary?.UsedPercent);
            }));
        Content = Pages.Layout("LLM", null, wide: true, new TwoColumns(claude, codex, 1100));
    }
}
