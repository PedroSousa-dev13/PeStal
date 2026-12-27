using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PeStalUI.Controls;

public sealed class AmpGrille : Control
{
    public static readonly StyledProperty<IImage?> SourceProperty =
        AvaloniaProperty.Register<AmpGrille, IImage?>(nameof(Source));

    public IImage? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    static AmpGrille() => AffectsRender<AmpGrille>(SourceProperty);

    public override void Render(DrawingContext context)
    {
        if (Source is not { } image || Bounds.Width <= 0 || Bounds.Height <= 0) return;

        // Slice just the mesh of the 2680 × 1008 head. Only stretch the plain side panels,
        // never the central emblem. The printed controls must stay outside the crop.
        double w = Bounds.Width, h = Bounds.Height;
        double center = Math.Min(w, h * 1300 / 408);
        double side = (w - center) / 2;
        void Slice(double left, double width, double x, double span)
        {
            if (span <= 0) return;
            var src = new Rect(left * image.Size.Width / 2680, 62 * image.Size.Height / 1008,
                               width * image.Size.Width / 2680, 408 * image.Size.Height / 1008);
            context.DrawImage(image, src, new Rect(x, 0, span, h));
        }
        Slice(64, 626, 0, side);
        Slice(690, 1300, side, center);
        Slice(1990, 626, side + center, side);
    }
}
