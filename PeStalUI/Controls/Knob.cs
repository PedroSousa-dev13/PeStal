using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace PeStalUI.Controls;

/// <summary>
/// PeStal's knob: a 270° tick ring with a glowing red value arc, a machined metal cap with its pointer,
/// and a recessed value readout above the label, drawn in one pass. Drag up/down to turn (Shift for fine),
/// wheel to nudge, double-click to go back to the default. The value binds two-way as 0..1 (the parameter's
/// own taper lives in the engine). Rotary controls show a 0 to 10 scale.
/// </summary>
public class Knob : Control
{
    // The palette, as the theme (a Render can't reach resources cheaply; these match App.axaml)
    static readonly IBrush TrackBrush = new SolidColorBrush(Color.Parse("#101011"));
    static readonly IBrush TickBrush = new SolidColorBrush(Color.Parse("#B8B8BD"));
    static readonly IBrush ValueBrush = new SolidColorBrush(Color.Parse("#FF3942"));
    static readonly IBrush ValueGlowBrush = new SolidColorBrush(Color.Parse("#29FF3942"));
    static readonly IBrush ValueDimBrush = new SolidColorBrush(Color.Parse("#85343B"));
    static readonly IBrush PointerHotBrush = new SolidColorBrush(Color.Parse("#FFFFFF"));
    static readonly IBrush RingBrush = new SolidColorBrush(Color.Parse("#0C0C0F"));
    static readonly IBrush RimBrush = new SolidColorBrush(Color.Parse("#111112"));
    static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#F2F2F2"));
    static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#D2D2D5"));
    static readonly IBrush ReadoutFace = new SolidColorBrush(Color.Parse("#0D0D10"));
    static readonly IPen ReadoutBorder = new Pen(new SolidColorBrush(Color.Parse("#303033")), 1);

    static readonly IBrush CapGradient = MakeVerticalGradient(Color.Parse("#464649"), Color.Parse("#242427"), Color.Parse("#101011"));
    static readonly IBrush CapRimGradient = MakeVerticalGradient(Color.Parse("#ECECED"), Color.Parse("#757578"), Color.Parse("#28282B"));

    const double StartAngle = 135; // degrees, screen coordinates (y down): the gap at the bottom
    const double Sweep = 270;
    const int Segments = 48;

    static IBrush MakeVerticalGradient(Color top, Color mid, Color bottom)
    {
        LinearGradientBrush brush = new();
        brush.GradientStops.Add(new GradientStop(top, 0));
        brush.GradientStops.Add(new GradientStop(mid, 0.55));
        brush.GradientStops.Add(new GradientStop(bottom, 1));
        return brush;
    }

    public static readonly StyledProperty<double> NormalizedValueProperty =
        AvaloniaProperty.Register<Knob, double>(nameof(NormalizedValue), 0.5, coerce: ClampValue);

    public static readonly StyledProperty<double> DefaultValueProperty =
        AvaloniaProperty.Register<Knob, double>(nameof(DefaultValue), 0.5, coerce: ClampValue);

    static double ClampValue(AvaloniaObject owner, double value) => Clamp01(value);

    public double DialValue => NormalizedValue * 10;
    public static readonly StyledProperty<string?> ReadingProperty =
        AvaloniaProperty.Register<Knob, string?>(nameof(Reading));
    public string? Reading { get => GetValue(ReadingProperty); set => SetValue(ReadingProperty, value); }
    public string ValueText => Reading ?? DialValue.ToString("0.##", CultureInfo.CurrentCulture);

    // The knob has no intrinsic size: it draws from its final bounds, so it fills the cell it is given
    // (Width/Height, Min/MaxHeight, or the stretch row of the amp head).
    protected override Size MeasureOverride(Size availableSize) => default;

    public static readonly StyledProperty<IBrush?> AccentProperty =
        AvaloniaProperty.Register<Knob, IBrush?>(nameof(Accent));
    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<Knob, string?>(nameof(Label));

    public static readonly StyledProperty<bool> IsReadOnlyProperty =
        AvaloniaProperty.Register<Knob, bool>(nameof(IsReadOnly));

    public static readonly StyledProperty<int> RecallSlotsProperty =
        AvaloniaProperty.Register<Knob, int>(nameof(RecallSlots), 0);

    public static readonly StyledProperty<int> ActiveRecallSlotProperty =
        AvaloniaProperty.Register<Knob, int>(nameof(ActiveRecallSlot), 0);

    static Knob()
    {
        AffectsRender<Knob>(AccentProperty, ReadingProperty, NormalizedValueProperty, IsReadOnlyProperty, LabelProperty,
            RecallSlotsProperty, ActiveRecallSlotProperty);
    }

    public Knob()
    {
        Focusable = true;
    }

    bool isHovered;
    bool isPressed;

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        isHovered = true;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        isHovered = false;
        isPressed = false;
        InvalidateVisual();
    }

    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (IsReadOnly) return;

        bool fine = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        double step = fine ? 0.005 : 0.02;

        switch (e.Key)
        {
            case Key.Up:
                NormalizedValue = Clamp01(NormalizedValue + step);
                e.Handled = true;
                break;
            case Key.Down:
                NormalizedValue = Clamp01(NormalizedValue - step);
                e.Handled = true;
                break;
            case Key.PageUp:
                NormalizedValue = Clamp01(NormalizedValue + 0.1);
                e.Handled = true;
                break;
            case Key.PageDown:
                NormalizedValue = Clamp01(NormalizedValue - 0.1);
                e.Handled = true;
                break;
            case Key.Home:
                NormalizedValue = DefaultValue;
                e.Handled = true;
                break;
        }
    }

    /// <summary>0..1; two-way — dragging sets it, the view model sets it from the engine.</summary>
    public double NormalizedValue
    {
        get => GetValue(NormalizedValueProperty);
        set => SetCurrentValue(NormalizedValueProperty, Clamp01(value));
    }

    /// <summary>Where double-clicking goes back to.</summary>
    public double DefaultValue
    {
        get => GetValue(DefaultValueProperty);
        set => SetValue(DefaultValueProperty, value);
    }

    /// <summary>The parameter's name under the knob.</summary>
    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public bool IsReadOnly
    {
        get => GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    /// <summary>How many snapshot dots to draw beneath the cap (0 hides them).</summary>
    public int RecallSlots
    {
        get => GetValue(RecallSlotsProperty);
        set => SetValue(RecallSlotsProperty, value);
    }

    /// <summary>One-based snapshot slot currently previewed.</summary>
    public int ActiveRecallSlot
    {
        get => GetValue(ActiveRecallSlotProperty);
        set => SetValue(ActiveRecallSlotProperty, value);
    }

    // ---- interaction ----

    bool dragging;
    bool dragFine; // Shift held when the drag started: a quarter of the range
    double dragStartValue;
    double dragStartY;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (IsReadOnly || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        Focus();
        if (e.ClickCount == 2)
        {
            NormalizedValue = DefaultValue;
            e.Handled = true;
            return;
        }

        dragging = true;
        isPressed = true;
        dragFine = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        dragStartValue = NormalizedValue;
        dragStartY = e.GetPosition(this).Y;

        e.Pointer.Capture(this);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        if (!dragging) return;

        // 220 px for the whole range; Shift quarters it (fine)
        double dy = dragStartY - e.GetPosition(this).Y;
        double span = dragFine ? 220.0 * 4 : 220.0;

        NormalizedValue = Clamp01(dragStartValue + dy / span);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (!dragging) return;

        dragging = false;
        isPressed = false;
        e.Pointer.Capture(null);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        dragging = isPressed = false;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        if (IsReadOnly) return;

        NormalizedValue = Clamp01(NormalizedValue + Math.Sign(e.Delta.Y) * (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0.005 : 0.02));
        e.Handled = true;
    }

    static double Clamp01(double value) => value > 0 ? Math.Min(value, 1d) : 0d;

    // ---- drawing ----

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        double width = Bounds.Width;
        double height = Bounds.Height;

        if (width <= 0 || height <= 0) return;

        bool hasLabel = !string.IsNullOrEmpty(Label);
        // A large knob is read from further away
        double text = Math.Clamp(height / 150, 1, 1.5);
        double textRows = (22 + (hasLabel ? 16 : 0)) * text;
        double knobArea = Math.Min(width, Math.Max(0, height - textRows));
        double knobSize = knobArea - 4;

        if (knobSize <= 12) return;

        double centerY = (height - textRows) / 2;
        var centerPoint = new Point(width / 2, centerY);
        double outerRadius = knobSize / 2;        // to the tip of the ticks
        double arcRadius = outerRadius - 5;       // the track and value arcs
        double bodyRadius = arcRadius - 5;        // the metal cap

        double value = NormalizedValue;
        bool hot = isHovered || isPressed || IsFocused;

        int divisions = outerRadius >= 34 ? 40 : 10;
        var tick = new Pen(TickBrush, 1.2);
        var minor = new Pen(TickBrush, .6);
        for (int i = 0; i <= divisions; i++)
        {
            double t = (double)i / divisions;
            bool major = i % (divisions / 10) == 0;
            double inner = outerRadius - (major ? 3.5 : 1.7);
            double angle = (StartAngle + Sweep * t) * Math.PI / 180;
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);
            Point from = new(centerPoint.X + inner * cos, centerPoint.Y + inner * sin);
            Point to = new(centerPoint.X + outerRadius * cos, centerPoint.Y + outerRadius * sin);
            context.DrawLine(major ? tick : minor, from, to);
        }

        DrawArc(context, centerPoint, arcRadius, 0, 1, TrackBrush, 4.0);
        if (Accent == null) DrawArc(context, centerPoint, arcRadius, 0, value, ValueGlowBrush, hot ? 11.0 : 9.0);
        DrawArc(context, centerPoint, arcRadius, 0, value,
            IsReadOnly ? ValueDimBrush : (hot ? PointerHotBrush : Accent ?? ValueBrush), 3.0);

        // A visible focus ring for keyboard users
        if (IsFocused)
            context.DrawEllipse(null, new Pen(ValueBrush, 1.4), centerPoint, outerRadius + 2.5, outerRadius + 2.5);

        // The cap: a dark outer ring, the machined cap, and its lower rim shadow
        var ringRect = new Rect(centerPoint.X - bodyRadius - 2.5, centerPoint.Y - bodyRadius - 2.5, (bodyRadius + 2.5) * 2, (bodyRadius + 2.5) * 2);
        context.DrawEllipse(RingBrush, new Pen(RimBrush, 1), ringRect);

        var rimRect = new Rect(centerPoint.X - bodyRadius, centerPoint.Y - bodyRadius, bodyRadius * 2, bodyRadius * 2);
        context.DrawEllipse(CapRimGradient, null, rimRect);

        double capRadius = bodyRadius * 0.83;
        var capRect = new Rect(centerPoint.X - capRadius, centerPoint.Y - capRadius, capRadius * 2, capRadius * 2);
        context.DrawEllipse(CapGradient, new Pen(new SolidColorBrush(Color.Parse("#0B0B0C")), 1), capRect);

        // Concentric machining lines on the face, inside the steel bevel.
        var groove = new Pen(RingBrush, 0.65);
        for (double r = capRadius - 1; r > 2; r -= 2)
            context.DrawEllipse(null, groove, centerPoint, r, r);

        // The pointer, from near the hub out to the cap's edge
        Point pointerOuter = PointOnArc(centerPoint, bodyRadius * 0.96, value);
        Point pointerInner = PointOnArc(centerPoint, capRadius * 0.38, value);
        context.DrawLine(new Pen(PointerHotBrush, 3.0), pointerInner, pointerOuter);



        // Snapshot recall dots, directly under the cap and above the readout
        int slots = Math.Clamp(RecallSlots, 0, 5);

        if (slots > 0)
        {
            double dotY = centerY + bodyRadius + 7;
            double gap = 11;
            double startX = centerPoint.X - (slots - 1) * gap / 2.0;

            for (int i = 0; i < slots; i++)
            {
                bool active = ActiveRecallSlot == i + 1;
                context.DrawEllipse(active ? ValueBrush : TickBrush, null,
                    new Point(startX + i * gap, dotY), active ? 3.0 : 2.0, active ? 3.0 : 2.0);
            }
        }

        // The readouts: a recessed value box first, then the uppercase label
        double y = height - textRows;

        {
            FormattedText valueText = MakeText(ValueText, 11.5 * text, TextBrush);
            double boxWidth = Math.Max(46 * text, Math.Min(width, valueText.Width + 16));
            double boxHeight = 19 * text;
            var box = new Rect(centerPoint.X - boxWidth / 2, y + 1, boxWidth, boxHeight);
            context.DrawRectangle(ReadoutFace, ReadoutBorder, new RoundedRect(box, 2), default);
            context.DrawText(valueText, new Point(centerPoint.X - valueText.Width / 2, y + 1 + (boxHeight - valueText.Height) / 2));
            y += 22 * text;
        }

        if (hasLabel)
        {
            FormattedText label = MakeText(Label!.ToUpperInvariant(), 11.5 * text, LabelBrush);
            if (label.Width > width - 2)
            {
                label.MaxTextWidth = width - 2;
                label.MaxLineCount = 1;
                label.Trimming = TextTrimming.CharacterEllipsis;
            }
            context.DrawText(label, new Point(centerPoint.X - label.Width / 2, y + (16 * text - label.Height) / 2));
        }
    }

    static FormattedText MakeText(string text, double size, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), size, brush)
        {
            TextAlignment = TextAlignment.Center,
        };

    void DrawArc(DrawingContext context, Point center, double radius, double from, double to, IBrush brush, double thickness)
    {
        if (to <= from + 0.0001) return;

        // Sampled as a polyline: the same look as an arc, without the geometry's edge cases
        int steps = Math.Max(2, (int)(Segments * (to - from)));
        Point first = PointOnArc(center, radius, from);

        var figure = new StreamGeometry();

        using (var geometryContext = figure.Open())
        {
            geometryContext.BeginFigure(first, false);

            for (int i = 1; i <= steps; i++)
            {
                double t = from + (to - from) * i / steps;
                geometryContext.LineTo(PointOnArc(center, radius, t), true);
            }

            geometryContext.EndFigure(false);
        }

        context.DrawGeometry(null, new Pen(brush, thickness) { LineCap = PenLineCap.Round }, figure);
    }

    static Point PointOnArc(Point center, double radius, double t)
    {
        double angle = (StartAngle + Sweep * Math.Clamp(t, 0, 1)) * Math.PI / 180;
        return new Point(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));
    }
}
