using Avalonia;
using Avalonia.Controls;

namespace PeStalUI.Controls;

/// <summary>
/// The signal chain's row: IN, the strip, OUT (its three children, in that order). The ends sit against the
/// strip and move apart as blocks are added; once the row is full they stay at its edges and the strip scrolls
/// between them.
/// </summary>
public sealed class ChainDock : Panel
{
    public static readonly DirectProperty<ChainDock, double> RoomProperty =
        AvaloniaProperty.RegisterDirect<ChainDock, double>(nameof(Room), o => o.Room);

    double room = double.PositiveInfinity;

    /// <summary>How wide the strip can be before it has to scroll.</summary>
    public double Room
    {
        get => room;
        private set => SetAndRaise(RoomProperty, ref room, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        (Control input, Control strip, Control output) = (Children[0], Children[1], Children[2]);

        input.Measure(availableSize);
        output.Measure(availableSize);

        double ends = input.DesiredSize.Width + output.DesiredSize.Width;
        Room = Math.Max(0, availableSize.Width - ends);
        strip.Measure(new Size(Room, availableSize.Height));

        return new Size(ends + strip.DesiredSize.Width,
            Math.Max(strip.DesiredSize.Height, Math.Max(input.DesiredSize.Height, output.DesiredSize.Height)));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        (Control input, Control strip, Control output) = (Children[0], Children[1], Children[2]);

        double ends = input.DesiredSize.Width + output.DesiredSize.Width;
        double width = Math.Min(strip.DesiredSize.Width, Math.Max(0, finalSize.Width - ends));
        double x = Math.Max(0, (finalSize.Width - ends - width) / 2);

        foreach ((Control child, double w) in new[] { (input, input.DesiredSize.Width), (strip, width), (output, output.DesiredSize.Width) })
        {
            child.Arrange(new Rect(x, 0, w, finalSize.Height));
            x += w;
        }

        return finalSize;
    }
}
