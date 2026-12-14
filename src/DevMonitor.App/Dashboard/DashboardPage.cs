using Avalonia.Controls;
using DevMonitor.App.Claude;
using DevMonitor.App.Codex;
using DevMonitor.App.Controls;
using DevMonitor.App.GitHub;
using DevMonitor.App.Hardware;
using DevMonitor.App.Shell;

namespace DevMonitor.App.Dashboard;

public sealed class DashboardPage : UserControl
{
    public DashboardPage(AppServices services)
    {
        var usage = new StackPanel { Spacing = 36 };
        usage.Children.Add(new ClaudeLimitsView(services, "Claude"));
        usage.Children.Add(new CodexLimitsView(services, "Codex", detailed: false));
        usage.Children.Add(new ActionsBudgetView(services, "GitHub Actions", detailed: false));
        Content = Pages.Layout("Dashboard", null, wide: true, new TwoColumns(usage, new TemperaturesView(services), 1180));
    }
}
