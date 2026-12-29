using GdlStudio.Core.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;

namespace GdlStudio.App.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var b = value is true || (value is int i && i > 0) || (value is string s && s.Length > 0);
        return b ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        (value is Visibility.Visible) ^ Invert;
}

public sealed class BoolToOpacityConverter : IValueConverter
{
    /// <summary>Deckkraft für false (Standard 0.35 = gedimmt, 0 = unsichtbar).</summary>
    public double Off { get; set; } = 0.35;
    public object Convert(object value, Type targetType, object parameter, string language) => value is true ? 1.0 : Off;
    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}

/// <summary>Kanalfarben sind Nutzerdaten (frei wählbar), keine Theme-Farben.</summary>
/// <summary>"#RRGGBB" → Color (für SolidColorBrush mit eigener Deckkraft, z. B. Abschnittsbänder).</summary>
public sealed class HexToColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        Rgb rgb;
        try { rgb = Rgb.Parse(value as string ?? "#808080"); } catch (FormatException) { rgb = new Rgb(128, 128, 128); }
        return Services.ThemeService.ToColor(rgb);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}

public sealed class HexToBrushConverter : IValueConverter
{
    private static readonly Dictionary<string, SolidColorBrush> Cache = [];

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var hex = value as string ?? "#808080";
        if (!Cache.TryGetValue(hex, out var brush))
        {
            Rgb rgb;
            try { rgb = Rgb.Parse(hex); } catch (FormatException) { rgb = new Rgb(128, 128, 128); }
            brush = new SolidColorBrush(Services.ThemeService.ToColor(rgb));
            Cache[hex] = brush;
        }
        return brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}

/// <summary>Wählt einen Theme-Brush abhängig von einem bool (Schlüssel aus App.xaml).</summary>
public sealed class BoolToBrushConverter : IValueConverter
{
    public string TrueKey { get; set; } = "Gdl.Accent";
    public string FalseKey { get; set; } = "Gdl.SurfaceRaised";

    public object Convert(object value, Type targetType, object parameter, string language) =>
        Application.Current.Resources[value is true ? TrueKey : FalseKey];

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
