using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PeStalUI.Controls;

/// <summary>
/// The live tuner readout: a big note between flat and sharp arrows, a −50…+50 cents needle that turns green in
/// tune, and the last five seconds of pitch. Everything scales with the space it gets, and what does not fit goes
/// first: the history, then the scale numbers. Drawn procedurally like the knobs
/// and faceplates, so it belongs to the same hardware-panel look and needs no image assets.
/// </summary>
public class TunerDisplay : Control
{
    public static readonly StyledProperty<string?> NoteNameProperty =
        AvaloniaProperty.Register<TunerDisplay, string?>(nameof(NoteName), "—");

    public static readonly StyledProperty<int> OctaveProperty =
        AvaloniaProperty.Register<TunerDisplay, int>(nameof(Octave));

    public static readonly StyledProperty<string?> FrequencyTextProperty =
        AvaloniaProperty.Register<TunerDisplay, string?>(nameof(FrequencyText));

    public static readonly StyledProperty<string?> CentsTextProperty =
        AvaloniaProperty.Register<TunerDisplay, string?>(nameof(CentsText));

    public static readonly StyledProperty<double> CentsProperty =
        AvaloniaProperty.Register<TunerDisplay, double>(nameof(Cents));

    public static readonly StyledProperty<bool> InTuneProperty =
        AvaloniaProperty.Register<TunerDisplay, bool>(nameof(InTune));

    public static readonly StyledProperty<bool> HasSignalProperty =
        AvaloniaProperty.Register<TunerDisplay, bool>(nameof(HasSignal));

    public static readonly StyledProperty<bool> IsHoldingProperty =
        AvaloniaProperty.Register<TunerDisplay, bool>(nameof(IsHolding));

    public static readonly StyledProperty<IReadOnlyList<double>?> StrobeProperty =
        AvaloniaProperty.Register<TunerDisplay, IReadOnlyList<double>?>(nameof(Strobe));

    static TunerDisplay()
    {
        AffectsRender<TunerDisplay>(NoteNameProperty, OctaveProperty, FrequencyTextProperty,
            CentsTextProperty, CentsProperty, InTuneProperty, HasSignalProperty, IsHoldingProperty, StrobeProperty);
    }

    public string? NoteName { get => GetValue(NoteNameProperty); set => SetValue(NoteNameProperty, value); }
    public int Octave { get => GetValue(OctaveProperty); set => SetValue(OctaveProperty, value); }
    public string? FrequencyText { get => GetValue(FrequencyTextProperty); set => SetValue(FrequencyTextProperty, value); }
    public string? CentsText { get => GetValue(CentsTextProperty); set => SetValue(CentsTextProperty, value); }
    public double Cents { get => GetValue(CentsProperty); set => SetValue(CentsProperty, value); }
    public bool InTune { get => GetValue(InTuneProperty); set => SetValue(InTuneProperty, value); }
    public bool HasSignal { get => GetValue(HasSignalProperty); set => SetValue(HasSignalProperty, value); }
    public bool IsHolding { get => GetValue(IsHoldingProperty); set => SetValue(IsHoldingProperty, value); }
    public IReadOnlyList<double>? Strobe { get => GetValue(StrobeProperty); set => SetValue(StrobeProperty, value); }

    // Palette (a Render cannot reach theme resources cheaply; these match App.axaml)
    static readonly IBrush Face = Brush.Parse("#0D0D10");
    static readonly IPen FaceBorder = new Pen(Brush.Parse("#303033"), 1);
    static readonly IPen FaceInTune = new Pen(Brush.Parse("#5BD98A"), 2);
    static readonly IBrush Text = Brush.Parse("#EFEFF2");
    static readonly IBrush Dim = Brush.Parse("#A1A1A4");
    static readonly IBrush Off = Brush.Parse("#26262A");
    static readonly IBrush Red = Brush.Parse("#FF3942");
    static readonly IBrush Green = Brush.Parse("#5BD98A");
    static readonly IBrush TargetBand = Brush.Parse("#245BD98A");
    static readonly IPen Major = new Pen(Brush.Parse("#6A6A6E"), 2);
    static readonly IPen Minor = new Pen(Brush.Parse("#38383B"), 1);
    static readonly IPen Target = new Pen(Green, 2);
    static readonly IPen TraceOff = new Pen(Red, 2, lineCap: PenLineCap.Round);
    static readonly IPen TraceOn = new Pen(Green, 2, lineCap: PenLineCap.Round);

    static readonly Typeface Regular = new("Segoe UI", FontStyle.Normal, FontWeight.Normal);
    static readonly Typeface Bold = new("Segoe UI", FontStyle.Normal, FontWeight.Bold);

    static FormattedText TextOf(string? value, double size, IBrush brush, bool bold = false) =>
        new(value ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, bold ? Bold : Regular, size, brush);

    static void Centered(DrawingContext context, string? text, double x, double y, double size, IBrush brush, bool bold = false)
    {
        var label = TextOf(text, size, brush, bold);
        context.DrawText(label, new Point(x - label.Width / 2, y - label.Height / 2));
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        double w = Bounds.Width, h = Bounds.Height;
        if (w < 200 || h < 120) return;

        bool live = HasSignal, shown = live || IsHolding;
        IBrush state = !live ? Dim : InTune ? Green : Red;

        context.DrawRectangle(Face, live && InTune ? FaceInTune : FaceBorder, new RoundedRect(new Rect(1, 1, w - 2, h - 2), 12), default);

        // From top to bottom: note, reading, scale, history. Heights are shares of the space, within readable limits
        double middle = w / 2, pad = Math.Max(24, w * 0.05), span = w - pad * 2;
        double infoSize = Math.Clamp(Math.Min(h * 0.055, w * 0.025), 14, 26);
        double tick = Math.Clamp(h * 0.06, 9, 34);
        bool numbers = h >= 190, history = h >= 260;
        double below = tick * 2 + (numbers ? 26 : 8) + (history ? Math.Clamp(h * 0.24, 56, 220) : 0);
        double noteZone = h - below - infoSize * 1.9 - 16;
        double noteSize = Math.Clamp(Math.Min(noteZone * 0.8, w * 0.2), 32, 260);
        double noteY = 8 + noteZone / 2;
        double infoY = 8 + noteZone + infoSize * 0.6;
        double meterY = 8 + noteZone + infoSize * 1.9 + tick;

        if (shown)
        {
            var note = TextOf(NoteName, noteSize, live && InTune ? Green : live ? Text : Dim, true);
            context.DrawText(note, new Point(middle - note.Width / 2, noteY - note.Height / 2));
            context.DrawText(TextOf(Octave.ToString(CultureInfo.InvariantCulture), noteSize * 0.32, Dim, true),
                new Point(middle + note.Width / 2 + noteSize * 0.04, noteY + noteSize * 0.08));

            // Fixed columns, so the words do not shift as the digits change
            double column = Math.Min(infoSize * 9, span / 3);
            string guidance = !live ? "Last note" : InTune ? "In tune" : Cents < 0 ? "Tune up" : "Tune down";
            Centered(context, FrequencyText, middle - column, infoY, infoSize, Dim);
            Centered(context, guidance, middle, infoY, infoSize, state, true);
            Centered(context, CentsText, middle + column, infoY, infoSize, Dim);
        }
        else
        {
            Centered(context, "Play a string", middle, noteY, Math.Min(noteSize * 0.5, 56), Text, true);
            Centered(context, "Listening…", middle, infoY, infoSize, Dim);
        }

        // Flat on the left, sharp on the right, both pointing at the note: the more lit, the further away
        int lit = !live || InTune ? 0 : Math.Abs(Cents) > 25 ? 3 : Math.Abs(Cents) > 10 ? 2 : 1;
        double size = noteSize * 0.2, gap = noteSize * 0.24, start = noteSize * 1.15;
        for (int i = 0; shown && i < 3; i++)
            foreach (int side in new[] { -1, 1 })
            {
                double x = middle + side * (start + i * gap);
                IBrush brush = live && InTune ? Green : i < lit && Math.Sign(Cents) == side ? Red : Off;
                var pen = new Pen(brush, Math.Max(3, noteSize * 0.045), lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                context.DrawGeometry(null, pen, new PolylineGeometry(new[]
                {
                    new Point(x + side * size * 0.5, noteY - size), new Point(x - side * size * 0.5, noteY),
                    new Point(x + side * size * 0.5, noteY + size)
                }, false));
            }

        // Exactly the ±3 cents that count as in tune
        context.DrawRectangle(TargetBand, null, new Rect(middle - span * 0.03, meterY - tick, span * 0.06, tick * 2), 4, 4);
        for (int c = -50; c <= 50; c += w < 600 ? 5 : 1)
        {
            double x = middle + span * c / 100;
            bool major = c % 10 == 0;
            double reach = tick * (major ? 0.8 : c % 5 == 0 ? 0.55 : 0.3);
            context.DrawLine(c == 0 ? Target : major ? Major : Minor, new Point(x, meterY - reach), new Point(x, meterY + reach));
            if (major && numbers)
                Centered(context, c.ToString("+0;-0;0"), x, meterY + tick + 11, 12, c == 0 ? Green : Dim);
        }

        if (shown)
        {
            double x = middle + Math.Clamp(Cents, -50, 50) * span / 100;
            context.DrawRectangle(state, null, new Rect(x - 2.5, meterY - tick, 5, tick * 2), 2.5, 2.5);
        }

        if (!history) return;

        double top = meterY + tick + 28, bottom = h - 12, mid = (top + bottom) / 2, half = (bottom - top) / 2;
        context.DrawRectangle(TargetBand, null, new Rect(pad, mid - half * 0.06, span, half * 0.12));
        if (Strobe is not { Count: > 1 } points) return;

        // The same ±50 cents as the scale, newest on the right
        double step = span / 100;
        Point? last = null;
        for (int i = 0; i < points.Count; i++)
        {
            Point? next = double.IsNaN(points[i]) ? null
                : new Point(w - pad - (points.Count - 1 - i) * step, mid - Math.Clamp(points[i] * 2, -1, 1) * half);
            if (last is { } from && next is { } to)
                context.DrawLine(Math.Abs(points[i]) <= 0.03 ? TraceOn : TraceOff, from, to);
            last = next;
        }
    }
}
