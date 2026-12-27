using System.Globalization;
using System.IO;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace PeStalUI.Services;

// Shared by the library and the signal strip. Only decode thumbnails, never the full 2× images.
public sealed class PedalArtwork : IValueConverter
{
    public static readonly PedalArtwork Instance = new();
    readonly Dictionary<string, Bitmap?> cache = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var bitmap = Thumbnail(value as string);
        return parameter is "Missing" ? bitmap == null : bitmap;
    }

    Bitmap? Thumbnail(string? family)
    {
        if (family == null || family is "Auto" or "Capture" || !PedalProfile.Choices.Contains(family))
            return null;
        if (cache.TryGetValue(family, out var cached)) return cached;

        try
        {
            using var stream = AssetLoader.Open(new Uri($"avares://PeStal/Assets/reaproveitar/pedais/{family}.png"));
            return cache[family] = Bitmap.DecodeToWidth(stream, 160);
        }
        catch (IOException)
        {
            return cache[family] = null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
