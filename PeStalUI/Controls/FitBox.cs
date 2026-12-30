using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PeStalUI.Controls;

/// <summary>
/// Shows all of its child without scrolling: as large as the space allows, up to <see cref="MaxScale"/>. Unlike a
/// Viewbox it lays the child out again at every size it tries, so a row that wraps gets the width to stay on one line
/// before anything shrinks.
/// </summary>
public sealed class FitBox : Decorator
{
    const double Smallest = 0.3, Step = 0.05;

    public static readonly StyledProperty<double> MaxScaleProperty =
        AvaloniaProperty.Register<FitBox, double>(nameof(MaxScale), 1);

    public static readonly StyledProperty<double> PreferredWidthProperty =
        AvaloniaProperty.Register<FitBox, double>(nameof(PreferredWidth), double.NaN);

    public static readonly StyledProperty<double> NarrowestWidthProperty =
        AvaloniaProperty.Register<FitBox, double>(nameof(NarrowestWidth));

    public double MaxScale { get => GetValue(MaxScaleProperty); set => SetValue(MaxScaleProperty, value); }

    /// <summary>The child's best looking width: kept while it fits at full size, then all the width there is.</summary>
    public double PreferredWidth { get => GetValue(PreferredWidthProperty); set => SetValue(PreferredWidthProperty, value); }

    /// <summary>The least width the child is laid out in: with less, it shrinks instead of crowding.</summary>
    public double NarrowestWidth { get => GetValue(NarrowestWidthProperty); set => SetValue(NarrowestWidthProperty, value); }

    /// <summary>How large the child is shown (1 = its own size).</summary>
    public double Scale { get; private set; } = 1;

    double width;

    static FitBox() => AffectsMeasure<FitBox>(MaxScaleProperty, PreferredWidthProperty, NarrowestWidthProperty);

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child == null) return default;

        bool endless = double.IsInfinity(availableSize.Width);

        // In its best shape as long as nothing has to shrink for it
        for (Scale = MaxScale; Scale >= 1 && double.IsFinite(PreferredWidth); Scale = Math.Round(Scale - Step, 2))
            if (PreferredWidth * Scale <= availableSize.Width && Fits(PreferredWidth))
                return new Size(Child.DesiredSize.Width * Scale, Child.DesiredSize.Height * Scale);

        for (Scale = MaxScale; ; Scale = Math.Max(Smallest, Math.Round(Scale - Step, 2)))
        {
            double all = endless ? double.PositiveInfinity : availableSize.Width / Scale;

            if (PreferredWidth < all && Fits(PreferredWidth)) break;
            if (Fits(all) || Scale <= Smallest) break;
        }

        return new Size(Child.DesiredSize.Width * Scale, Child.DesiredSize.Height * Scale);

        bool Fits(double tried)
        {
            width = tried;
            Child.Measure(new Size(tried, double.PositiveInfinity));
            return tried >= NarrowestWidth
                && Child.DesiredSize.Height * Scale <= availableSize.Height + 0.5
                && Child.DesiredSize.Width * Scale <= availableSize.Width + 0.5;
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child == null) return finalSize;

        // A stretched child fills the width it was laid out for, any other one keeps its own and sits in the middle
        double childWidth = Child.HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Stretch && double.IsFinite(width)
            ? Math.Max(Child.DesiredSize.Width, double.IsNaN(PreferredWidth) ? finalSize.Width / Scale : width)
            : Child.DesiredSize.Width;
        Size size = new(childWidth, Child.DesiredSize.Height);

        Child.RenderTransformOrigin = RelativePoint.TopLeft;
        Child.RenderTransform = Scale == 1 ? null : new ScaleTransform(Scale, Scale);
        Child.Arrange(new Rect(new Point((finalSize.Width - size.Width * Scale) / 2, (finalSize.Height - size.Height * Scale) / 2), size));

        return finalSize;
    }
}
