using Avalonia;
using Avalonia.Controls;

namespace PeStalUI.Controls;

/// <summary>
/// A pedal's face: its name, its controls and its footswitch (the first child, the ones between, the last). Up to
/// <see cref="TallWidth"/> they stack like on a pedal. Given more width than that it lies down, name and footswitch
/// beside the controls, which takes far less height.
/// </summary>
public sealed class PedalFace : Panel
{
    const double SideGap = 18;

    public static readonly StyledProperty<double> TallWidthProperty =
        AvaloniaProperty.Register<PedalFace, double>(nameof(TallWidth), double.PositiveInfinity);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<PedalFace, double>(nameof(Spacing), 14);

    public double TallWidth { get => GetValue(TallWidthProperty); set => SetValue(TallWidthProperty, value); }
    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    bool lying;

    static PedalFace() => AffectsMeasure<PedalFace>(TallWidthProperty, SpacingProperty);

    IEnumerable<Control> Controls => Children.Skip(1).Take(Children.Count - 2).Where(c => c.IsVisible);

    protected override Size MeasureOverride(Size availableSize)
    {
        (Control name, Control footswitch) = (Children[0], Children[^1]);
        lying = availableSize.Width > TallWidth;

        Size endless = new(double.PositiveInfinity, double.PositiveInfinity);
        name.Measure(endless);
        footswitch.Measure(endless);

        double side = Math.Max(name.DesiredSize.Width, footswitch.DesiredSize.Width);
        double room = lying ? Math.Max(0, availableSize.Width - side - SideGap) : availableSize.Width;
        double width = 0, height = 0;

        foreach (Control child in Controls)
        {
            child.Measure(new Size(room, double.PositiveInfinity));
            width = Math.Max(width, child.DesiredSize.Width);
            height += child.DesiredSize.Height + (height > 0 ? Spacing : 0);
        }

        double ends = name.DesiredSize.Height + Spacing + footswitch.DesiredSize.Height;

        return lying
            ? new Size(side + SideGap + width, Math.Max(ends, height))
            : new Size(Math.Max(side, width), ends + Spacing + height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        (Control name, Control footswitch) = (Children[0], Children[^1]);
        double side = Math.Max(name.DesiredSize.Width, footswitch.DesiredSize.Width);
        double left = lying ? side + SideGap : 0, width = Math.Max(0, finalSize.Width - left);
        double height = Controls.Sum(c => c.DesiredSize.Height) + Spacing * Math.Max(0, Controls.Count() - 1);
        double y = lying ? Math.Max(0, (finalSize.Height - height) / 2) : name.DesiredSize.Height + Spacing;

        name.Arrange(new Rect(0, 0, lying ? side : finalSize.Width, name.DesiredSize.Height));
        footswitch.Arrange(new Rect(0, finalSize.Height - footswitch.DesiredSize.Height, lying ? side : finalSize.Width, footswitch.DesiredSize.Height));

        foreach (Control child in Controls)
        {
            child.Arrange(new Rect(left, y, width, child.DesiredSize.Height));
            y += child.DesiredSize.Height + Spacing;
        }

        return finalSize;
    }
}
