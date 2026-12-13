using DevMonitor.App.Shell;
using DevMonitor.Core.Storage;

namespace DevMonitor.App.Controls;

public sealed class UsageHistoryView : LiveView
{
    readonly (string Key, string Label) primary;
    readonly (string Key, string Label) secondary;
    readonly Func<DateTimeOffset, DateTimeOffset, int, IReadOnlyList<UsagePoint>> readHistory;
    readonly Func<(double? Primary, double? Secondary)> readCurrent;
    readonly RangePicker picker;
    readonly HistoryChart chart;
    (DateTimeOffset From, DateTimeOffset To)? zoom;

    public UsageHistoryView(AppServices services, string title, string source, (string Key, string Label) primary,
        (string Key, string Label) secondary, Func<DateTimeOffset, DateTimeOffset, int, IReadOnlyList<UsagePoint>> readHistory,
        Func<(double? Primary, double? Secondary)> readCurrent) : base(services)
    {
        this.primary = ($"{source}/{primary.Key}", primary.Label);
        this.secondary = ($"{source}/{secondary.Key}", secondary.Label);
        this.readHistory = readHistory;
        this.readCurrent = readCurrent;
        services.Ui.Ranges.TryGetValue(source, out var selected);
        picker = new RangePicker([TimeRange.Day, TimeRange.Week, TimeRange.Month], selected ?? TimeRange.Week.Key);
        picker.SelectionChanged += (_, _) =>
        {
            services.Ui.Ranges[source] = picker.Range.Key;
            zoom = null;
            Reload();
        };
        chart = new HistoryChart(services.Ui.HiddenSeries);
        chart.ZoomRequested += (from, to) =>
        {
            zoom = (from, to);
            Reload();
        };
        chart.ZoomReset += () =>
        {
            zoom = null;
            Reload();
        };
        Content = new Section { Title = title, Actions = picker, Content = chart };
    }

    protected override TimeSpan ReloadInterval => TimeSpan.FromMinutes(5);

    protected override void Refresh(DateTimeOffset now)
    {
        var current = readCurrent();
        chart.SetValue(primary.Key, Display.Percent(current.Primary));
        chart.SetValue(secondary.Key, Display.Percent(current.Secondary));
    }

    protected override async Task ReloadAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var (from, to) = zoom ?? (now - picker.Range.Span!.Value, now);
        var history = await Task.Run(() => readHistory(from, to, 600));
        var primaryPoints = new List<HistoryPoint>();
        var secondaryPoints = new List<HistoryPoint>();
        foreach (var point in history)
        {
            if (point.Primary is { } first)
                primaryPoints.Add(new(point.Time, first, first, first));
            if (point.Secondary is { } second)
                secondaryPoints.Add(new(point.Time, second, second, second));
        }
        chart.Show(
            [
                new(primary.Key, primary.Label, null, primaryPoints),
                new(secondary.Key, secondary.Label, null, secondaryPoints),
            ],
            value => $"{value:0}%", from, to, 0, 100);
        Refresh(now);
    }
}
