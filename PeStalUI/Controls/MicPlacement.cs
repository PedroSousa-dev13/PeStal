using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace PeStalUI.Controls;

/// <summary>
/// The CAB page's mic placement, DuFFuL-style: a speaker seen from the front with the two mics sitting on the
/// cone, so you can see where they are instead of reading a bar. Drag a mic across the cone — its distance from
/// the centre is the Position parameter (dust cap = bright, edge = dark). The way the mic tilts is its Angle
/// (off-axis), the halo around it is its Distance (proximity). Wheel over a mic nudges Distance, Shift+wheel the
/// Angle, double-click resets it. Where around the cone a mic sits (the azimuth) is free: the speaker is round,
/// so only the radius matters to the sound.
/// </summary>
public class MicPlacement : Control
{
    // ---- palette (matches App.axaml / Faceplate / Knob) ----

    static readonly Color Amber = Color.Parse("#FF3942");
    static readonly Color AmberLight = Color.Parse("#FF777D");
    static readonly Color Steel = Color.Parse("#7FA9D6");
    static readonly Color SteelLight = Color.Parse("#C4DAF0");

    static Color Alpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);
    static IBrush Solid(Color color) => new SolidColorBrush(color);
    static IBrush Solid(Color color, byte alpha) => new SolidColorBrush(Alpha(color, alpha));

    static IBrush VerticalGradient(Color top, Color bottom)
    {
        LinearGradientBrush brush = new();
        brush.GradientStops.Add(new GradientStop(top, 0));
        brush.GradientStops.Add(new GradientStop(bottom, 1));
        return brush;
    }

    static readonly IBrush FlangeBrush = VerticalGradient(Color.Parse("#343437"), Color.Parse("#1B1B1E"));
    static readonly IBrush DustCapBrush = VerticalGradient(Color.Parse("#555558"), Color.Parse("#1D1D20"));
    static readonly IBrush GrilleBrush = VerticalGradient(Color.Parse("#525255"), Color.Parse("#242427"));
    static readonly IBrush BodyBrush = Solid(Color.Parse("#1F1F22"));
    static readonly IBrush ChipBrush = Solid(Color.Parse("#0D0D10"), 235);
    static readonly IBrush CaptionBrush = Solid(Colors.White, 66);

    static readonly IBrush ConeBrush = new RadialGradientBrush
    {
        GradientStops =
        {
            new GradientStop(Color.Parse("#545457"), 0),
            new GradientStop(Color.Parse("#2A2A2D"), 0.55),
            new GradientStop(Color.Parse("#151518"), 1),
        },
        Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(0.44, 0.40, RelativeUnit.Relative),
        RadiusX = new RelativeScalar(0.5, RelativeUnit.Relative),
        RadiusY = new RelativeScalar(0.5, RelativeUnit.Relative),
    };

    // ---- the six placement values, 0..1, two-way to the engine's parameters ----

    static double Clamp01(AvaloniaObject owner, double value) => Math.Clamp(value, 0, 1);

    public static readonly StyledProperty<bool> ShowMicsProperty =
        AvaloniaProperty.Register<MicPlacement, bool>(nameof(ShowMics), true);
    public bool ShowMics { get => GetValue(ShowMicsProperty); set => SetValue(ShowMicsProperty, value); }

    public static readonly StyledProperty<double> PositionAProperty =
        AvaloniaProperty.Register<MicPlacement, double>(nameof(PositionA), 0.5, coerce: Clamp01);
    public static readonly StyledProperty<double> AngleAProperty =
        AvaloniaProperty.Register<MicPlacement, double>(nameof(AngleA), 0, coerce: Clamp01);
    public static readonly StyledProperty<double> DistanceAProperty =
        AvaloniaProperty.Register<MicPlacement, double>(nameof(DistanceA), 0, coerce: Clamp01);
    public static readonly StyledProperty<double> PositionBProperty =
        AvaloniaProperty.Register<MicPlacement, double>(nameof(PositionB), 0.5, coerce: Clamp01);
    public static readonly StyledProperty<double> AngleBProperty =
        AvaloniaProperty.Register<MicPlacement, double>(nameof(AngleB), 0, coerce: Clamp01);
    public static readonly StyledProperty<double> DistanceBProperty =
        AvaloniaProperty.Register<MicPlacement, double>(nameof(DistanceB), 0, coerce: Clamp01);

    static MicPlacement()
    {
        AffectsRender<MicPlacement>(ShowMicsProperty, PositionAProperty, AngleAProperty, DistanceAProperty,
            PositionBProperty, AngleBProperty, DistanceBProperty);
    }

    public double PositionA { get => GetValue(PositionAProperty); set => SetValue(PositionAProperty, value); }
    public double AngleA { get => GetValue(AngleAProperty); set => SetValue(AngleAProperty, value); }
    public double DistanceA { get => GetValue(DistanceAProperty); set => SetValue(DistanceAProperty, value); }
    public double PositionB { get => GetValue(PositionBProperty); set => SetValue(PositionBProperty, value); }
    public double AngleB { get => GetValue(AngleBProperty); set => SetValue(AngleBProperty, value); }
    public double DistanceB { get => GetValue(DistanceBProperty); set => SetValue(DistanceBProperty, value); }

    // ---- state ----

    // Where around the cone each mic sits — free (visual only), kept across value changes
    double azimuthA = -Math.PI / 4;      // upper right
    double azimuthB = Math.PI * 0.75;    // lower left

    int dragIndex = -1;   // 0 = A, 1 = B, -1 = none
    int hoverIndex = -1;

    double PositionOf(int index) => index == 0 ? PositionA : PositionB;
    double AngleOf(int index) => index == 0 ? AngleA : AngleB;
    double DistanceOf(int index) => index == 0 ? DistanceA : DistanceB;
    double AzimuthOf(int index) => index == 0 ? azimuthA : azimuthB;

    void SetPosition(int index, double value)
    {
        if (index == 0) PositionA = value; else PositionB = value;
    }

    void SetAngle(int index, double value)
    {
        if (index == 0) AngleA = value; else AngleB = value;
    }

    void SetDistance(int index, double value)
    {
        if (index == 0) DistanceA = value; else DistanceB = value;
    }

    void SetAzimuth(int index, double value)
    {
        if (index == 0) azimuthA = value; else azimuthB = value;
    }

    // ---- geometry (shared by the drawing and the pointer handling) ----

    (Point center, double radius, double coneRadius) Geometry()
    {
        double radius = Math.Min(Bounds.Width, Bounds.Height) / 2 - 26;
        return (new Point(Bounds.Width / 2, Bounds.Height / 2), radius, radius * 0.86);
    }

    Point MicPoint(int index)
    {
        (Point center, _, double coneRadius) = Geometry();
        double r = PositionOf(index) * coneRadius;
        double azimuth = AzimuthOf(index);
        return new Point(center.X + r * Math.Cos(azimuth), center.Y + r * Math.Sin(azimuth));
    }

    /// <summary>The mic under the pointer (a generous 24px grab), or -1.</summary>
    int HitTest(Point point)
    {
        int best = -1;
        double bestDistance = 24;

        for (int i = 0; i < 2; i++)
        {
            Point mic = MicPoint(i);
            double distance = Math.Sqrt((point.X - mic.X) * (point.X - mic.X) + (point.Y - mic.Y) * (point.Y - mic.Y));

            if (distance <= bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }

        return best;
    }

    // ---- interaction ----

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        Point point = e.GetPosition(this);
        (Point center, double radius, _) = Geometry();

        double fromCenter = Math.Sqrt((point.X - center.X) * (point.X - center.X) + (point.Y - center.Y) * (point.Y - center.Y));
        if (fromCenter > radius + 12) return; // outside the speaker: leave the click alone

        int index = HitTest(point);

        if (index < 0)
        {
            // Pressed on the cone away from a mic: the nearest mic jumps to the pointer (pad behaviour)
            index = NearestMic(point);
        }

        if (e.ClickCount == 2)
        {
            SetPosition(index, 0.5);
            SetAngle(index, 0);
            SetDistance(index, 0);
            e.Handled = true;
            return;
        }

        dragIndex = index;
        e.Pointer.Capture(this);
        MoveMic(index, point);
        e.Handled = true;
    }

    int NearestMic(Point point)
    {
        Point a = MicPoint(0);
        Point b = MicPoint(1);
        double da = (point.X - a.X) * (point.X - a.X) + (point.Y - a.Y) * (point.Y - a.Y);
        double db = (point.X - b.X) * (point.X - b.X) + (point.Y - b.Y) * (point.Y - b.Y);
        return da <= db ? 0 : 1;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        Point point = e.GetPosition(this);

        if (dragIndex >= 0)
        {
            MoveMic(dragIndex, point);
            e.Handled = true;
            return;
        }

        int hover = HitTest(point);

        if (hover != hoverIndex)
        {
            hoverIndex = hover;
            Cursor = hover >= 0 ? new Cursor(StandardCursorType.Hand) : null;
            InvalidateVisual();
        }
    }

    void MoveMic(int index, Point point)
    {
        (Point center, _, double coneRadius) = Geometry();
        double dx = point.X - center.X;
        double dy = point.Y - center.Y;

        SetAzimuth(index, Math.Atan2(dy, dx));
        SetPosition(index, Math.Clamp(Math.Sqrt(dx * dx + dy * dy) / coneRadius, 0, 1));
        InvalidateVisual(); // the azimuth changed (the position re-renders through its property)
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (dragIndex < 0) return;

        dragIndex = -1;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        dragIndex = -1;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        // Only over a mic — anywhere else the wheel keeps scrolling the page
        int index = HitTest(e.GetPosition(this));
        if (index < 0) return;

        double step = Math.Sign(e.Delta.Y) * 0.02;

        if ((e.KeyModifiers & KeyModifiers.Shift) != 0)
            SetAngle(index, Math.Clamp(AngleOf(index) + step, 0, 1));
        else
            SetDistance(index, Math.Clamp(DistanceOf(index) + step, 0, 1));

        e.Handled = true;
    }

    // ---- drawing ----

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        double w = Bounds.Width;
        double h = Bounds.Height;

        if (w < 150 || h < 150) return;

        (Point center, double radius, double coneRadius) = Geometry();
        double dustRadius = radius * 0.24;

        // A warm halo behind the speaker
        context.DrawEllipse(Solid(Amber, 10), null, center, radius * 1.32, radius * 1.32);
        context.DrawEllipse(Solid(Amber, 12), null, center, radius * 1.12, radius * 1.12);

        // The mounting flange and its screws
        context.DrawEllipse(FlangeBrush, new Pen(Solid(Color.Parse("#414144")), 1.5), center, radius, radius);

        foreach (double degrees in new[] { 45.0, 135, 225, 315 })
        {
            double angle = degrees * Math.PI / 180;
            Point screw = new(center.X + radius * 0.93 * Math.Cos(angle), center.Y + radius * 0.93 * Math.Sin(angle));
            context.DrawEllipse(Solid(Color.Parse("#646467")), new Pen(Solid(Color.Parse("#0F0F12")), 1), screw, 3.4, 3.4);
            context.DrawLine(new Pen(Solid(Color.Parse("#0F0F12")), 1.1),
                new Point(screw.X - 2.1, screw.Y - 2.1), new Point(screw.X + 2.1, screw.Y + 2.1));
        }

        // The rubber surround, then the cone
        context.DrawEllipse(Solid(Color.Parse("#0D0D10")), new Pen(Solid(Color.Parse("#101011")), 1.2), center, radius * 0.97, radius * 0.97);
        context.DrawEllipse(ConeBrush, new Pen(Solid(Color.Parse("#212124")), 1.2), center, coneRadius, coneRadius);

        // A glint on the surround's top edge
        DrawArcDegrees(context, center, radius * 0.915, 200, 340, Solid(Amber, 46), 2);

        // Concentric ridges in the paper cone
        foreach (double fraction in new[] { 0.55, 0.72, 0.88 })
            context.DrawEllipse(null, new Pen(Solid(Colors.White, 9), 1), center, coneRadius * fraction, coneRadius * fraction);

        // The dust cap with its highlight
        context.DrawEllipse(DustCapBrush, new Pen(Solid(Color.Parse("#212124")), 1.2), center, dustRadius, dustRadius);
        context.DrawEllipse(Solid(Colors.White, 22), null,
            new Point(center.X - dustRadius * 0.22, center.Y - dustRadius * 0.32), dustRadius * 0.5, dustRadius * 0.3);

        // The position scale: ticks along the right radius, cap and edge captions
        IPen tickPen = new Pen(Solid(Colors.White, 42), 1);
        foreach (double fraction in new[] { 0.25, 0.5, 0.75, 1.0 })
        {
            double x = center.X + coneRadius * fraction;
            context.DrawLine(tickPen, new Point(x, center.Y - 3), new Point(x, center.Y + 3));
        }

        DrawText(context, "CAP", center.X, center.Y + dustRadius + 9, 8, CaptionBrush);
        DrawText(context, "EDGE", center.X + coneRadius * 0.90, center.Y - 12, 8, CaptionBrush);

        if (!ShowMics) return;

        // The mics: guides first, then A, then B on top
        for (int i = 0; i < 2; i++)
            DrawGuide(context, i, center);

        DrawMic(context, 0, "A", Amber, AmberLight);
        DrawMic(context, 1, "B", Steel, SteelLight);
    }

    void DrawGuide(DrawingContext context, int index, Point center)
    {
        Color color = index == 0 ? Amber : Steel;
        Point mic = MicPoint(index);

        Pen pen = new(Solid(color, 70), 1) { DashStyle = new DashStyle(new[] { 3.0, 3.0 }, 0) };
        context.DrawLine(pen, center, mic);
    }

    void DrawMic(DrawingContext context, int index, string letter, Color color, Color light)
    {
        Point mic = MicPoint(index);
        double azimuth = AzimuthOf(index);
        double angle = AngleOf(index);
        double distance = DistanceOf(index);
        bool active = dragIndex == index || hoverIndex == index;

        double ux = Math.Cos(azimuth);
        double uy = Math.Sin(azimuth);

        // The distance halo: bigger when the mic is closer to the cone (more proximity)
        double halo = 10 + distance * 9;
        context.DrawEllipse(Solid(color, (byte)(active ? 46 : 30)), new Pen(Solid(color, 90), 1), mic, halo, halo);

        // The handle, pointing away from the centre and tilted by the off-axis angle
        double tilt = angle * 60 * Math.PI / 180;
        double bx = Math.Cos(azimuth + tilt);
        double by = Math.Sin(azimuth + tilt);
        double px = -by;
        double py = bx;

        Point start = new(mic.X + bx * 5, mic.Y + by * 5);
        Point end = new(mic.X + bx * 21, mic.Y + by * 21);

        StreamGeometry body = new();
        using (var g = body.Open())
        {
            g.BeginFigure(new Point(start.X + px * 3.6, start.Y + py * 3.6), true);
            g.LineTo(new Point(end.X + px * 2.6, end.Y + py * 2.6), true);
            g.LineTo(new Point(end.X - px * 2.6, end.Y - py * 2.6), true);
            g.LineTo(new Point(start.X - px * 3.6, start.Y - py * 3.6), true);
            g.EndFigure(true);
        }
        context.DrawGeometry(BodyBrush, new Pen(Solid(color, 170), 1.2), body);

        // The grille capsule
        context.DrawEllipse(GrilleBrush, new Pen(Solid(color), active ? 2 : 1.3), mic, 7.5, 7.5);
        context.DrawLine(new Pen(Solid(Colors.Black, 90), 1), new Point(mic.X - 4, mic.Y), new Point(mic.X + 4, mic.Y));
        context.DrawLine(new Pen(Solid(Colors.Black, 90), 1), new Point(mic.X, mic.Y - 4), new Point(mic.X, mic.Y + 4));
        context.DrawEllipse(Solid(light), null, mic, 1.6, 1.6);

        // The readout chip: letter + position, just outside the mic
        FormattedText text = MakeText($"{letter}  {PositionOf(index) * 100:0}%", 9, Solid(light));
        double chipWidth = text.Width + 12;
        double chipHeight = 16;
        double chipX = Math.Clamp(mic.X + ux * 27 - chipWidth / 2, 2, Bounds.Width - chipWidth - 2);
        double chipY = Math.Clamp(mic.Y + uy * 27 - chipHeight / 2, 2, Bounds.Height - chipHeight - 2);
        Rect chip = new(chipX, chipY, chipWidth, chipHeight);

        context.DrawRectangle(ChipBrush, new Pen(Solid(color, 140), 1), new RoundedRect(chip, 4), default);
        context.DrawText(text, new Point(chipX + (chipWidth - text.Width) / 2, chipY + (chipHeight - text.Height) / 2));
    }

    static void DrawArcDegrees(DrawingContext context, Point center, double radius, double fromDegrees, double toDegrees, IBrush brush, double thickness)
    {
        const int steps = 40;
        StreamGeometry figure = new();

        using (var g = figure.Open())
        {
            for (int i = 0; i <= steps; i++)
            {
                double angle = (fromDegrees + (toDegrees - fromDegrees) * i / steps) * Math.PI / 180;
                Point point = new(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));

                if (i == 0) g.BeginFigure(point, false);
                else g.LineTo(point, true);
            }

            g.EndFigure(false);
        }

        context.DrawGeometry(null, new Pen(brush, thickness) { LineCap = PenLineCap.Round }, figure);
    }

    static FormattedText MakeText(string text, double size, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);

    static void DrawText(DrawingContext context, string text, double cx, double cy, double size, IBrush brush)
    {
        FormattedText formatted = MakeText(text, size, brush);
        context.DrawText(formatted, new Point(cx - formatted.Width / 2, cy - formatted.Height / 2));
    }
}
