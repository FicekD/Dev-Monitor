using Avalonia.Controls;
using DevMonitor.Core;

namespace DevMonitor.App.Controls;

public sealed record UsageRow(string Key, string Label, double? UsedPercent, DateTimeOffset? ResetsAt, TimeSpan? Duration);

public sealed class UsageRows
{
    readonly Dictionary<string, (InstrumentRow Row, Meter Meter)> windows = [];

    public StackPanel Panel { get; } = new() { Classes = { "rows" } };

    public void Show(IReadOnlyList<UsageRow> shown, DateTimeOffset now)
    {
        foreach (var key in windows.Keys.Except(shown.Select(window => window.Key)).ToList())
        {
            Panel.Children.Remove(windows[key].Row);
            windows.Remove(key);
        }
        foreach (var window in shown)
        {
            if (!windows.TryGetValue(window.Key, out var view))
            {
                var meter = new Meter();
                view = (new InstrumentRow { Content = meter }, meter);
                windows[window.Key] = view;
                Panel.Children.Add(view.Row);
            }
            var used = window.UsedPercent / 100;
            view.Row.Label = window.Label;
            view.Row.ValueText = Display.Percent(window.UsedPercent);
            view.Row.Detail = Display.ResetsIn(window.ResetsAt, now);
            view.Row.Severity = used is { } fraction ? Severities.ForUsage(fraction) : Severity.Normal;
            view.Meter.Value = used ?? 0;
            view.Meter.Pace = window.ResetsAt is { } end && window.Duration is { } length
                ? Math.Clamp(1 - (end - now) / length, 0, 1)
                : double.NaN;
        }
    }
}
