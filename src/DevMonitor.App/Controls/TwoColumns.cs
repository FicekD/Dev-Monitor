using Avalonia;
using Avalonia.Controls;

namespace DevMonitor.App.Controls;

// Places the two children side by side when there is room and stacks them otherwise.
public sealed class TwoColumns : Grid
{
    const double ColumnGap = 48;
    const double SectionGap = 36;

    readonly Control second;
    readonly double minimumWidth;

    public TwoColumns(Control first, Control second, double minimumWidth)
    {
        this.second = second;
        this.minimumWidth = minimumWidth;
        ColumnDefinitions = new ColumnDefinitions("*,0");
        RowDefinitions = new RowDefinitions("Auto,Auto");
        Children.AddRange([first, second]);
        Arrange(false);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty)
            Arrange(Bounds.Width >= minimumWidth);
    }

    void Arrange(bool wide)
    {
        ColumnDefinitions[1].Width = wide ? GridLength.Star : new GridLength(0);
        SetColumn(second, wide ? 1 : 0);
        SetRow(second, wide ? 0 : 1);
        second.Margin = wide ? new Thickness(ColumnGap, 0, 0, 0) : new Thickness(0, SectionGap, 0, 0);
    }
}
