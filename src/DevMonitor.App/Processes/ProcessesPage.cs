using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using DevMonitor.App.Controls;
using DevMonitor.App.Shell;
using DevMonitor.Core;
using DevMonitor.Core.Storage;

namespace DevMonitor.App.Processes;

public sealed class ProcessesPage : UserControl
{
    const string StateKey = "processes";

    public ProcessesPage(AppServices services)
    {
        services.Ui.Ranges.TryGetValue(StateKey, out var selected);
        var picker = new RangePicker([TimeRange.Day, TimeRange.Week, TimeRange.Month], selected);
        picker.SelectionChanged += (_, _) => services.Ui.Ranges[StateKey] = picker.Range.Key;
        Content = Pages.Layout("Processes", picker, wide: true, new LiveProcessesView(services), new ProcessHistoryView(services, picker));
    }
}

public sealed class ProcessHistoryView : LiveView
{
    const int LinesPerChart = 8;
    const double MinimumChartWidth = 640;
    static readonly (ProcessMetric Metric, string Title, Func<double, string> Format)[] Metrics =
    [
        (ProcessMetric.Cpu, "CPU", value => $"{value:0.#}%"),
        (ProcessMetric.Memory, "Memory", value => Display.Bytes((long)value)),
        (ProcessMetric.Committed, "Committed memory", value => Display.Bytes((long)value)),
        (ProcessMetric.Gpu, "GPU memory", value => Display.Bytes((long)value)),
    ];

    readonly RangePicker picker;
    readonly UniformGrid charts = new() { Columns = 1, Margin = new Thickness(0, 0, -32, 0) };
    readonly Dictionary<ProcessMetric, (Section Section, HistoryChart Chart)> sections = [];
    (DateTimeOffset From, DateTimeOffset To)? zoom;

    public ProcessHistoryView(AppServices services, RangePicker picker) : base(services)
    {
        this.picker = picker;
        picker.SelectionChanged += (_, _) =>
        {
            zoom = null;
            Reload();
        };
        Content = charts;
        charts.PropertyChanged += (_, change) =>
        {
            if (change.Property == BoundsProperty)
                charts.Columns = Math.Max(1, (int)(charts.Bounds.Width / (MinimumChartWidth + 32)));
        };
    }

    // The recording state goes on the first chart instead of a section of its own, to keep the charts close to the table.
    protected override void Refresh(DateTimeOffset now)
    {
        if (!sections.TryGetValue(ProcessMetric.Cpu, out var first))
            return;
        if (Services.Settings.ProcessRecordingSeconds > 0)
            first.Section.ShowState(Services.Collector.Processes, now);
        else
        {
            first.Section.IsStale = false;
            first.Section.Error = null;
            first.Section.Status = "Recording is off";
        }
    }

    protected override async Task ReloadAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var (from, to) = zoom ?? (now - picker.Range.Span!.Value, now);
        var store = Services.Processes;
        var results = await Task.Run(() =>
        {
            var summaries = store.Summaries(from, to);
            return Metrics.Select(entry =>
            {
                var top = summaries
                    .Where(summary => summary.RankValue(entry.Metric) > 0)
                    .OrderByDescending(summary => summary.RankValue(entry.Metric))
                    .Take(LinesPerChart)
                    .ToList();
                return (entry, top, history: store.History(top.Select(summary => summary.Name).ToList(), entry.Metric, from, to));
            }).ToList();
        });

        foreach (var ((metric, title, format), top, history) in results)
        {
            if (!sections.TryGetValue(metric, out var view))
            {
                var chart = new HistoryChart(Services.Ui.HiddenSeries);
                chart.ZoomRequested += (start, end) =>
                {
                    zoom = (start, end);
                    Reload();
                };
                chart.ZoomReset += () =>
                {
                    zoom = null;
                    Reload();
                };
                view = (new Section { Title = title, Content = chart, Margin = new Thickness(0, 0, 32, 36) }, chart);
                sections[metric] = view;
                charts.Children.Add(view.Section);
            }
            var lines = top
                .Select(summary => new ChartLine(Key(metric, summary.Name), summary.Name, Subtitle(summary), history[summary.Name]))
                .ToList();
            view.Chart.Show(lines, format, from, to, 0);
            foreach (var summary in top)
                view.Chart.SetValue(Key(metric, summary.Name), metric == ProcessMetric.Cpu
                    ? $"{summary.AverageCpu:0.#}% avg"
                    : format(summary.RankValue(metric)));
        }
        Refresh(now);
    }

    static string Key(ProcessMetric metric, string name) => $"process/{metric}/{name}";

    static string? Subtitle(ProcessSummary summary) =>
        summary.PeakCount > 1 ? $"up to {summary.PeakCount} processes" : null;
}
