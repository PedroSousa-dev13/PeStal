using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using PeStalUI.ViewModels;

namespace PeStalUI.Controls;

/// <summary>
/// A vertical peak meter, -48 dB to full scale, for a level the engine publishes (a Gain stage's "Level", linear).
/// The lamp on top lights at full scale and stays lit for a moment, so a short clip is not missed.
/// </summary>
public sealed class LevelMeter : Control
{
    const double FloorDb = -48, HotDb = -6;
    static readonly TimeSpan ClipHold = TimeSpan.FromSeconds(1.2);

    static readonly IBrush Off = Palette.Solid(Color.Parse("#26262A"));
    static readonly IBrush Safe = Palette.Solid(Color.Parse("#5BD98A"));
    static readonly IBrush Hot = Palette.Solid(Color.Parse("#F2B33D"));

    public static readonly StyledProperty<ParameterViewModel?> SourceProperty =
        AvaloniaProperty.Register<LevelMeter, ParameterViewModel?>(nameof(Source));

    public ParameterViewModel? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
    double shown = FloorDb;
    DateTime clippedUntil;

    public LevelMeter() => timer.Tick += (_, _) => Poll();

    /// <summary>True while the clip lamp is lit.</summary>
    public bool IsClipping => DateTime.UtcNow < clippedUntil;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        timer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    void Poll()
    {
        double level = Source?.Parameter.Value ?? 0;
        double db = level > 0 ? Math.Clamp(20 * Math.Log10(level), FloorDb, 0) : FloorDb;
        bool wasClipping = IsClipping;

        if (level >= 1) clippedUntil = DateTime.UtcNow + ClipHold;
        if (Math.Abs(db - shown) < 0.2 && wasClipping == IsClipping && !wasClipping) return;

        shown = db;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        double width = Bounds.Width, height = Bounds.Height;
        if (width <= 0 || height <= 12) return;

        context.DrawRectangle(IsClipping ? Palette.AccentBrush : Off, null, new Rect(0, 0, width, 5), 1, 1);

        const double top = 7;
        double Y(double db) => top + (height - top) * (db / FloorDb);

        context.DrawRectangle(Off, null, new Rect(0, top, width, height - top), 1, 1);
        if (shown <= FloorDb) return;

        double hot = Y(HotDb), y = Y(shown);
        context.DrawRectangle(Safe, null, new Rect(0, Math.Max(y, hot), width, height - Math.Max(y, hot)), 1, 1);
        if (y < hot) context.DrawRectangle(Hot, null, new Rect(0, y, width, hot - y));
    }
}
