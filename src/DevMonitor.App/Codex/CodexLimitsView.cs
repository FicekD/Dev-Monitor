using DevMonitor.App.Controls;
using DevMonitor.App.Shell;
using DevMonitor.Core.Codex;

namespace DevMonitor.App.Codex;

public sealed class CodexLimitsView : LiveView
{
    readonly Section section;
    readonly UsageRows rows = new();
    readonly bool detailed;

    public CodexLimitsView(AppServices services, string title, bool detailed) : base(services)
    {
        this.detailed = detailed;
        section = new Section { Title = title, Content = rows.Panel };
        Content = section;
    }

    protected override void Refresh(DateTimeOffset now)
    {
        var state = Services.Collector.Codex;
        section.ShowState(state, now);
        var shown = new List<UsageRow>();
        var main = state.Value?.Main;
        if (main is not null || state.Value is null)
        {
            if (main?.Primary is not null || state.Value is null)
                Add("codex/primary", main?.Primary, "Primary");
            if (main?.Secondary is not null || state.Value is null)
                Add("codex/secondary", main?.Secondary, "Secondary");
        }
        if ((detailed || main is null) && state.Value is { } usage)
        {
            foreach (var (id, limit) in usage.Limits)
            {
                if (id == "codex")
                    continue;
                var name = string.IsNullOrWhiteSpace(limit.Name) ? id : limit.Name;
                if (limit.Primary is { } primary)
                    Add($"{id}/primary", primary, "Primary", name);
                if (limit.Secondary is { } secondary)
                    Add($"{id}/secondary", secondary, "Secondary", name);
            }
        }
        rows.Show(shown, now);

        void Add(string key, CodexWindow? window, string fallback, string? name = null)
        {
            var label = window?.Label(fallback) ?? fallback;
            shown.Add(new(key, name is null ? label : $"{name} ({label})", window?.UsedPercent, window?.ResetsAt,
                window?.DurationMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null));
        }
    }
}
