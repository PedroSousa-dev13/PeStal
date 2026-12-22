using Avalonia.Media;

namespace PeStalUI.Controls;

/// <summary>
/// One source of truth for the custom-drawn controls' colours (matches App.axaml's resources). A Render
/// can't reach XAML resources cheaply, so the controls read these cached brushes instead of allocating.
/// </summary>
public static class Palette
{
    public static readonly Color Bg = Color.Parse("#0B0B0D");
    public static readonly Color Surface = Color.Parse("#141416");
    public static readonly Color Raised = Color.Parse("#232326");
    public static readonly Color Border = Color.Parse("#303033");
    public static readonly Color Text = Color.Parse("#EFEFF2");
    public static readonly Color TextDim = Color.Parse("#9D9DA0");
    public static readonly Color Accent = Color.Parse("#FF3942");
    public static readonly Color AccentHi = Color.Parse("#FF777D");
    public static readonly Color Deck = Color.Parse("#101012");

    public static readonly IBrush AccentBrush = new SolidColorBrush(Accent);
    public static readonly IBrush AccentHiBrush = new SolidColorBrush(AccentHi);
    public static readonly IBrush TextDimBrush = new SolidColorBrush(TextDim);
    public static readonly IBrush BorderBrush = new SolidColorBrush(Border);
    public static readonly IBrush DeckBrush = new SolidColorBrush(Deck);

    public static Color Alpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);
    public static IBrush Solid(Color color) => new SolidColorBrush(color);
    public static IBrush Solid(Color color, byte alpha) => new SolidColorBrush(Alpha(color, alpha));
}