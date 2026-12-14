using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DevMonitor.App.Controls;
using DevMonitor.App.Shell;
using DevMonitor.Core.Processes;
using DevMonitor.Core.Storage;

namespace DevMonitor.App.Processes;

// Samples on its own while it is on screen, independently of the recording interval.
public sealed class LiveProcessesView : LiveView
{
    const int RowCount = 12;
    const string Columns = "*,56,72,96,96,104";
    static readonly (string Title, ProcessMetric? Metric)[] Headers =
    [
        ("Name", null), ("Count", null), ("CPU", ProcessMetric.Cpu), ("Memory", ProcessMetric.Memory),
        ("Committed", ProcessMetric.Committed), ("GPU memory", ProcessMetric.Gpu),
    ];

    readonly Section section = new() { Title = "Running now" };
    readonly Dictionary<ProcessMetric, TextBlock> headers = [];
    readonly List<TextBlock[]> rows = [];
    readonly TextBlock total = new() { Classes = { "caption" }, Margin = new Thickness(0, 8, 0, 0) };
    ProcessSampler? sampler;
    Task<IReadOnlyList<ProcessGroup>> sampling = Task.FromResult<IReadOnlyList<ProcessGroup>>([]);
    bool primed;

    public LiveProcessesView(AppServices services) : base(services)
    {
        var table = new StackPanel { Spacing = 2, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Margin = new Thickness(0, 0, 0, 6) };
        for (var column = 0; column < Headers.Length; column++)
        {
            var (title, metric) = Headers[column];
            var text = new TextBlock { Text = title, Classes = { "caption" }, HorizontalAlignment = column == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right };
            if (metric is { } sortBy)
            {
                text.Cursor = new Cursor(StandardCursorType.Hand);
                text.PointerPressed += (_, _) =>
                {
                    Services.Ui.ProcessSort = sortBy;
                    ShowSort();
                    Reload();
                };
                headers[sortBy] = text;
            }
            Grid.SetColumn(text, column);
            header.Children.Add(text);
        }
        table.Children.Add(header);
        for (var index = 0; index < RowCount; index++)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), MinHeight = 26 };
            var cells = new TextBlock[Headers.Length];
            for (var column = 0; column < cells.Length; column++)
            {
                cells[column] = column == 0
                    ? new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }
                    : new TextBlock { Classes = { "figure" }, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(cells[column], column);
                row.Children.Add(cells[column]);
            }
            rows.Add(cells);
            table.Children.Add(row);
        }
        table.Children.Add(total);
        section.Content = table;
        Content = section;
        ShowSort();
    }

    protected override TimeSpan ReloadInterval => TimeSpan.FromSeconds(2);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        sampler = Services.CreateProcessSampler();
        primed = false;
        base.OnAttachedToVisualTree(e);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        var retired = sampler;
        sampler = null;
        sampling.ContinueWith(_ => retired?.Dispose());
    }

    protected override void Refresh(DateTimeOffset now)
    {
    }

    protected override async Task ReloadAsync()
    {
        if (sampler is not { } current)
            return;
        var first = !primed;
        primed = true;
        sampling = Task.Run(() =>
        {
            if (first)
            {
                current.Sample();
                Thread.Sleep(500);
            }
            return current.Sample();
        });
        IReadOnlyList<ProcessGroup> groups;
        try
        {
            groups = await sampling;
            section.Error = null;
        }
        catch (Exception exception)
        {
            section.Error = $"Processes could not be read. {exception.Message}";
            return;
        }

        var sort = Services.Ui.ProcessSort;
        var shown = groups.OrderByDescending(group => sort switch
        {
            ProcessMetric.Cpu => group.Cpu,
            ProcessMetric.Memory => group.Memory,
            ProcessMetric.Committed => group.Committed,
            _ => group.GpuMemory ?? 0,
        }).ThenBy(group => group.Name).Take(RowCount).ToList();
        for (var index = 0; index < rows.Count; index++)
        {
            var cells = rows[index];
            var group = index < shown.Count ? shown[index] : null;
            cells[0].Text = group?.Name;
            cells[1].Text = group?.Count.ToString();
            cells[2].Text = group is null ? null : $"{group.Cpu:0.0}%";
            cells[3].Text = group is null ? null : Display.Bytes(group.Memory);
            cells[4].Text = group is null ? null : Display.Bytes(group.Committed);
            cells[5].Text = group is null ? null : Display.Bytes(group.GpuMemory);
        }
        total.Text = $"{groups.Sum(group => group.Count)} processes under {groups.Count} names";
    }

    void ShowSort()
    {
        foreach (var (metric, header) in headers)
        {
            header.Classes.Set("selected", metric == Services.Ui.ProcessSort);
        }
    }
}
