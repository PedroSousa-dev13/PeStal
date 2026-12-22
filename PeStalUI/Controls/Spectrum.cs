using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using PeStalUI.Services;

namespace PeStalUI.Controls;

/// <summary>
/// A2: a live spectrum / waveform strip fed by the lock-free audio tap. A DispatcherTimer (~30 fps) runs only
/// while the control is visible and switched on; the FFT is a preallocated radix-2 transform (no package).
/// </summary>
public class Spectrum : Control
{
    public static readonly StyledProperty<AudioService?> AudioProperty =
        AvaloniaProperty.Register<Spectrum, AudioService?>(nameof(Audio));

    public static readonly StyledProperty<string> ModeProperty =
        AvaloniaProperty.Register<Spectrum, string>(nameof(Mode), "spectrum");

    public static readonly StyledProperty<bool> IsOnProperty =
        AvaloniaProperty.Register<Spectrum, bool>(nameof(IsOn), true);

    public AudioService? Audio
    {
        get => GetValue(AudioProperty);
        set => SetValue(AudioProperty, value);
    }

    public string Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public bool IsOn
    {
        get => GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    const int FftSize = 2048;
    const int Bands = 48;
    const double MinFreq = 20;
    const double MaxFreq = 20000;
    const double DbFloor = -60;

    readonly float[] samples = new float[FftSize];
    readonly double[] real = new double[FftSize];
    readonly double[] imag = new double[FftSize];
    readonly double[] window = new double[FftSize];
    readonly double[] magnitudes = new double[FftSize / 2];
    readonly double[] bandValues = new double[Bands];
    readonly double[] bandPeaks = new double[Bands];
    readonly int[] bitRev = new int[FftSize];
    readonly double[] cosTable = new double[FftSize / 2];
    readonly double[] sinTable = new double[FftSize / 2];

    readonly DispatcherTimer timer;
    bool running;

    static readonly IBrush BarBrush = MakeBarBrush();
    static readonly IBrush PeakBrush = Palette.Solid(Palette.AccentHi, 200);
    static readonly IBrush WaveBrush = Palette.AccentBrush;
    static readonly IBrush GridBrush = Palette.Solid(Palette.Border, 120);

    static IBrush MakeBarBrush()
    {
        LinearGradientBrush brush = new()
        {
            StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        };
        brush.GradientStops.Add(new GradientStop(Color.Parse("#8F4A12"), 0));
        brush.GradientStops.Add(new GradientStop(Palette.Accent, 0.6));
        brush.GradientStops.Add(new GradientStop(Palette.AccentHi, 1));
        return brush;
    }

    public Spectrum()
    {
        for (int i = 0; i < FftSize; i++)
            window[i] = 0.5 * (1 - Math.Cos(2 * Math.PI * i / (FftSize - 1)));

        for (int i = 0; i < FftSize; i++)
        {
            int rev = 0;
            for (int bit = 0; bit < 11; bit++)
                if ((i & (1 << bit)) != 0) rev |= 1 << (10 - bit);
            bitRev[i] = rev;
        }

        for (int i = 0; i < FftSize / 2; i++)
        {
            cosTable[i] = Math.Cos(2 * Math.PI * i / FftSize);
            sinTable[i] = Math.Sin(2 * Math.PI * i / FftSize);
        }

        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        timer.Tick += (_, _) => Tick();
    }

    static Spectrum()
    {
        AffectsRender<Spectrum>(ModeProperty, IsOnProperty);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsVisibleProperty || change.Property == IsOnProperty || change.Property == AudioProperty)
            UpdateRunning();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateRunning();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Stop();
    }

    void UpdateRunning()
    {
        bool should = IsVisible && IsOn && Audio != null;

        if (should && !running)
        {
            running = true;
            timer.Start();
        }
        else if (!should && running)
        {
            Stop();
        }
    }

    void Stop()
    {
        running = false;
        timer.Stop();
    }

    void Tick()
    {
        AudioService? audio = Audio;

        if (audio == null || !IsVisible || !IsOn)
        {
            UpdateRunning();
            return;
        }

        int n = audio.ReadAudioSamples(samples);
        if (n < FftSize) Array.Clear(samples, n, FftSize - n);

        if (Mode == "waveform")
        {
            InvalidateVisual();
            return;
        }

        double sampleRate = audio.SampleRate;
        if (sampleRate <= 0) sampleRate = 48000;

        for (int i = 0; i < FftSize; i++)
        {
            real[bitRev[i]] = samples[i] * window[i];
            imag[bitRev[i]] = 0;
        }

        Fft();

        for (int i = 0; i < FftSize / 2; i++)
            magnitudes[i] = Math.Sqrt(real[i] * real[i] + imag[i] * imag[i]) / (FftSize / 2.0);

        double binWidth = sampleRate / FftSize;

        for (int b = 0; b < Bands; b++)
        {
            double f0 = MinFreq * Math.Pow(MaxFreq / MinFreq, b / (double)Bands);
            double f1 = MinFreq * Math.Pow(MaxFreq / MinFreq, (b + 1) / (double)Bands);
            int i0 = Math.Max(1, (int)(f0 / binWidth));
            int i1 = Math.Min(FftSize / 2 - 1, Math.Max(i0 + 1, (int)(f1 / binWidth)));

            double sum = 0;
            for (int i = i0; i <= i1; i++) sum += magnitudes[i];
            double avg = sum / (i1 - i0 + 1);

            double db = 20 * Math.Log10(avg + 1e-9);
            double value = Math.Clamp((db - DbFloor) / -DbFloor, 0, 1);

            bandValues[b] = value;
            bandPeaks[b] = Math.Max(value, bandPeaks[b] - 0.015);
        }

        InvalidateVisual();
    }

    void Fft()
    {
        for (int size = 2; size <= FftSize; size *= 2)
        {
            int half = size / 2;
            int step = FftSize / size;

            for (int i = 0; i < FftSize; i += size)
            {
                for (int j = 0; j < half; j++)
                {
                    int k = j * step;
                    double wr = cosTable[k];
                    double wi = -sinTable[k];

                    int a = i + j;
                    int b = a + half;

                    double tr = wr * real[b] - wi * imag[b];
                    double ti = wr * imag[b] + wi * real[b];

                    real[b] = real[a] - tr;
                    imag[b] = imag[a] - ti;
                    real[a] += tr;
                    imag[a] += ti;
                }
            }
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        double w = Bounds.Width;
        double h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        context.DrawRectangle(Palette.DeckBrush, null, new Rect(0, 0, w, h));

        if (!IsOn)
        {
            DrawCenteredText(context, "SPECTRUM OFF", w, h);
            return;
        }

        if (Mode == "waveform")
        {
            DrawWaveform(context, w, h);
            return;
        }

        double barWidth = w / Bands;

        for (int b = 0; b < Bands; b++)
        {
            double value = bandValues[b];
            double barHeight = value * (h - 6);
            double x = b * barWidth + 1;
            double y = h - barHeight;

            context.DrawRectangle(BarBrush, null, new Rect(x, y, Math.Max(1, barWidth - 2), barHeight));

            double peakY = h - bandPeaks[b] * (h - 6);
            context.DrawRectangle(PeakBrush, null, new Rect(x, peakY - 1, Math.Max(1, barWidth - 2), 2));
        }
    }

    void DrawWaveform(DrawingContext context, double w, double h)
    {
        double mid = h / 2;
        context.DrawLine(new Pen(GridBrush, 1), new Point(0, mid), new Point(w, mid));

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(0, mid - samples[0] * mid * 0.9), false);
            for (int i = 1; i < FftSize; i++)
            {
                double x = i / (double)(FftSize - 1) * w;
                double y = mid - samples[i] * mid * 0.9;
                ctx.LineTo(new Point(x, y), true);
            }
            ctx.EndFigure(false);
        }

        context.DrawGeometry(null, new Pen(WaveBrush, 1.4), geometry);
    }

    static void DrawCenteredText(DrawingContext context, string text, double w, double h)
    {
        FormattedText formatted = new(text, System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, Typeface.Default, 10, Palette.TextDimBrush);
        context.DrawText(formatted, new Point((w - formatted.Width) / 2, (h - formatted.Height) / 2));
    }
}