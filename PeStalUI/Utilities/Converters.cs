using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace PeStalUI.Utilities;

// Avalonia's IsVisible is a bool (there's no Visibility enum like WPF's), so these return bool.

/// <summary>A plugin's colour as the engine gives it ("#RRGGBB") into a brush, for the category dots.</summary>
public class StringToBrushConverter : IValueConverter
{
    public static readonly StringToBrushConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string? text = value as string;

        if (string.IsNullOrEmpty(text))
            return Brushes.Transparent;

        try
        {
            return new SolidColorBrush(Color.Parse(text));
        }
        catch (FormatException)
        {
            return Brushes.Transparent;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>True when the bound value is not null (sections with no plugin in them stay away).</summary>
public class NotNullToVisibilityConverter : IValueConverter
{
    public static readonly NotNullToVisibilityConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value != null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>True when the bound string equals the parameter (the FX-only buttons on the strip's chips).</summary>
public class StringEqualsToVisibilityConverter : IValueConverter
{
    public static readonly StringEqualsToVisibilityConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value as string, parameter as string, StringComparison.Ordinal);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>The LED's lamp: red when on, grey when off (the toggle's IsChecked, which is nullable).</summary>
public class BoolToLedBrushConverter : IValueConverter
{
    public static readonly BoolToLedBrushConverter Instance = new();

    static readonly IBrush On = new SolidColorBrush(Color.Parse("#FF3942"));
    static readonly IBrush Off = new SolidColorBrush(Color.Parse("#4F4F52"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? On : Off;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>True when the bound bool (or nullable bool) is true.</summary>
public class BoolToVisibilityConverter : IValueConverter
{
    public static readonly BoolToVisibilityConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>True when the bound string is non-empty (asset-name tags hide when nothing is selected).</summary>
public class StringNotEmptyToVisibilityConverter : IValueConverter
{
    public static readonly StringNotEmptyToVisibilityConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string text && text.Length > 0;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>1 (or ConverterParameter) when true, 0 when false — drives opacity crossfades (A1).</summary>
public class BoolToOpacityConverter : IValueConverter
{
    public static readonly BoolToOpacityConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double on = 1.0;
        if (parameter is string text && double.TryParse(text, System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
            on = parsed;
        return value is true ? on : 0.0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double d && d > 0.5;
}