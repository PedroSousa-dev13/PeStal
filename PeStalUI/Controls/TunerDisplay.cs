using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PeStalUI.Controls;

/// <summary>
/// The live tuner readout: a big note name and frequency, a −50…+50 cents needle that turns green in tune,
/// and a scrolling pitch-history strip (the old TunerInterface's strobe). Drawn procedurally like the knobs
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

    public static readonly StyledProperty<IReadOnlyList<double>?> StrobeProperty =
        AvaloniaProperty.Register<TunerDisplay, IReadOnlyList<double>?>(nameof(Strobe));

    static TunerDisplay()
    {
        AffectsRender<TunerDisplay>(NoteNameProperty, OctaveProperty, FrequencyTextProperty,
            CentsTextProperty, CentsProperty, InTuneProperty, HasSignalProperty, StrobeProperty);
    }

    public string? NoteName { get => GetValue(NoteNameProperty); set => SetValue(NoteNameProperty, value); }
    public int Octave { get => GetValue(OctaveProperty); set => SetValue(OctaveProperty, value); }
    public string? FrequencyText { get => GetValue(FrequencyTextProperty); set => SetValue(FrequencyTextProperty, value); }
    public string? CentsText { get => GetValue(CentsTextProperty); set => SetValue(CentsTextProperty, value); }
    public double Cents { get => GetValue(CentsProperty); set => SetValue(CentsProperty, value); }
    public bool InTune { get => GetValue(InTuneProperty); set => SetValue(InTuneProperty, value); }
    public bool HasSignal { get => GetValue(HasSignalProperty); set => SetValue(HasSignalProperty, value); }
    public IReadOnlyList<double>? Strobe { get => GetValue(StrobeProperty); set => SetValue(StrobeProperty, value); }

    // Palette (a Render cannot reach theme resources cheaply; these match App.axaml)
    static readonly IBrush Face = new SolidColorBrush(Color.Parse("#0D0D10"));
    static readonly IPen FaceBorder = new Pen(new SolidColorBrush(Color.Parse("#303033")), 1);
    static readonly IBrush Track = new SolidColorBrush(Color.Parse("#101011"));
    static readonly IBrush Tick = new SolidColorBrush(Color.Parse("#525255"));
    static readonly IBrush Text = new SolidColorBrush(Color.Parse("#EFEFF2"));
    static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#A1A1A4"));
    static readonly IBrush NoteOn = new SolidColorBrush(Color.Parse("#F2F2F2"));
    static readonly IBrush TargetBand = Brush.Parse("#155BD98A");
    static readonly IBrush Amber = new SolidColorBrush(Color.Parse("#FF3942"));
    static readonly IBrush Green = new SolidColorBrush(Color.Parse("#5BD98A"));

    static readonly Typeface Regular = new("Segoe UI", FontStyle.Normal, FontWeight.Normal);
    static readonly Typeface Bold = new("Segoe UI", FontStyle.Normal, FontWeight.Bold);

    static FormattedText TextOf(string? value, double size, IBrush brush, bool bold = false) =>
        new(value ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            bold ? Bold : Regular, size, brush);

    static void Draw(DrawingContext context, string? value, double x, double y, double size, IBrush brush, bool bold = false) =>
        context.DrawText(TextOf(value, size, brush, bold), new Point(x, y));

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        double w = Bounds.Width;
        double h = Bounds.Height;

        if (w < 280 || h < 160) return;

        context.DrawRectangle(Face, FaceBorder, new RoundedRect(new Rect(0, 0, w, h), 12), default);

        double pad = w * 0.065;
        double middle = w / 2;
        double span = w - pad * 2;
        double noteSize = Math.Clamp(h * 0.25, 44, 104);
        double meterY = h * 0.57;

        void Centered(string text, double x, double y, double size, IBrush brush, bool bold = false)
        {
            var label = TextOf(text, size, brush, bold);
            context.DrawText(label, new Point(x - label.Width / 2, y - label.Height / 2));
        }

        // Keep the pitch, green target and tuning guidance on the same center line.
        if (HasSignal)
        {
            string note = NoteName ?? "—";
            Centered(note, middle, h * 0.19, noteSize, InTune ? Green : NoteOn, true);
            double right = middle + TextOf(note, noteSize, NoteOn, true).Width / 2;
            Draw(context, Octave.ToString(CultureInfo.InvariantCulture), right + 4, h * 0.18, noteSize * 0.34, Dim, true);
            string guidance = InTune ? "In tune" : Cents < 0 ? "Tune up" : "Tune down";
            Centered($"{FrequencyText}    ·    {guidance}    ·    {CentsText}", middle, h * 0.38, h < 280 ? 14 : 18, InTune ? Green : Amber, true);
        }
        else
        {
            Centered("Play a string", middle, h * 0.20, Math.Min(noteSize * 0.62, 42), Text, true);
            Centered("Listening for a note…", middle, h * 0.37, 15, Dim);
        }

        double tickHeight = Math.Clamp(h * 0.065, 12, 32);
        var major = new Pen(Tick, 2);
        var minor = new Pen(Track, 1);
        var target = new Pen(Green, 2);
        context.DrawRectangle(TargetBand, null,
            new Rect(middle - span * 0.03, meterY - tickHeight, span * 0.06, tickHeight * 2), 4, 4);
        for (int c = -50; c <= 50; c++)
        {
            double x = middle + span * c / 100;
            bool labeled = c % 10 == 0;
            double radius = tickHeight * (labeled ? 1 : c % 5 == 0 ? 0.72 : 0.36);
            context.DrawLine(c == 0 ? target : labeled ? major : minor,
                new Point(x, meterY - radius), new Point(x, meterY + radius));
            if (labeled)
                Centered(c.ToString("+0;-0;0"), x, meterY + tickHeight + 13, 12, c == 0 ? Green : Dim);
        }
        if (HasSignal)
        {
            double x = middle + Math.Clamp(Cents, -50, 50) * span / 100;
            var color = InTune ? Green : Amber;
            context.DrawLine(new Pen(color, 3), new Point(x, meterY - tickHeight - 4), new Point(x, meterY + tickHeight));
            context.DrawEllipse(color, null, new Point(x, meterY - tickHeight - 5), 4, 4);
        }

        double stripTop = meterY + tickHeight + 32;
        double stripBottom = h - 12;

        if (stripBottom > stripTop + 24)
        {
            double mid = (stripTop + stripBottom) * 0.5;
            IReadOnlyList<double>? history = Strobe;

            context.DrawLine(new Pen(Track, 1), new Point(pad, mid), new Point(w - pad, mid));

            if (history is { Count: > 1 })
            {
                double step = (w - pad * 2) / 35.0; // a fixed slot width: the trace scrolls in from the right
                Pen pen = new(Amber, 1.5);
                double? lastX = null;
                double? lastY = null;

                for (int i = 0; i < history.Count; i++)
                {
                    double value = history[i];
                    double x = w - pad - (history.Count - 1 - i) * step;
                    double? y = double.IsNaN(value)
                        ? null
                        : mid - Math.Clamp(value, -1, 1) * (stripBottom - stripTop) * 0.5;

                    if (y != null && lastY != null && lastX != null)
                        context.DrawLine(pen, new Point(lastX.Value, lastY.Value), new Point(x, y.Value));

                    lastX = x;
                    lastY = y;
                }
            }
        }
    }
}