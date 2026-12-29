using GdlStudio.Core.Theming;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace GdlStudio.App.Services;

/// <summary>
/// Überträgt die Theme-Tokens aus GdlStudio.Core auf die gemeinsam genutzten Brushes
/// in App.xaml. Alle Views referenzieren diese Brushes, daher wirkt ein Wechsel sofort.
/// </summary>
public static class ThemeService
{
    public static Color ToColor(Rgb c) => ColorHelper.FromArgb(255, c.R, c.G, c.B);

    public static void Apply(Theme theme, FrameworkElement root)
    {
        var res = Application.Current.Resources;
        foreach (var (token, rgb) in theme.Colors)
        {
            if (res.TryGetValue("Gdl." + token, out var o) && o is SolidColorBrush brush) brush.Color = ToColor(rgb);
        }

        if (res["Gdl.MetalGradient"] is LinearGradientBrush metal)
        {
            var baseColor = theme[ThemeToken.BrushedMetal];
            metal.GradientStops.Clear();
            // Dezente "gebürstete" Wirkung durch eng gestaffelte Helligkeitsstufen.
            double[] offsets = [0, 0.18, 0.32, 0.5, 0.66, 0.82, 1];
            double[] shades = [1.10, 0.96, 1.06, 0.94, 1.08, 0.97, 1.04];
            for (int i = 0; i < offsets.Length; i++)
                metal.GradientStops.Add(new GradientStop { Offset = offsets[i], Color = Shade(baseColor, shades[i]) });
        }

        if (res["Gdl.MeterGradient"] is LinearGradientBrush meter)
        {
            // Skala -60..+6 dBFS: grün bis -18, gelb bis -6, rot darüber (harte Übergänge).
            const double yellowFrom = (-18 + 60) / 66.0, redFrom = (-6 + 60) / 66.0;
            var low = ToColor(theme[ThemeToken.MeterLow]);
            var mid = ToColor(theme[ThemeToken.MeterMid]);
            var high = ToColor(theme[ThemeToken.MeterHigh]);
            meter.GradientStops.Clear();
            meter.GradientStops.Add(new GradientStop { Offset = 0, Color = low });
            meter.GradientStops.Add(new GradientStop { Offset = yellowFrom, Color = low });
            meter.GradientStops.Add(new GradientStop { Offset = yellowFrom, Color = mid });
            meter.GradientStops.Add(new GradientStop { Offset = redFrom, Color = mid });
            meter.GradientStops.Add(new GradientStop { Offset = redFrom, Color = high });
            meter.GradientStops.Add(new GradientStop { Offset = 1, Color = high });
        }

        root.RequestedTheme = theme.IsLight ? ElementTheme.Light : ElementTheme.Dark;
    }

    private static Color Shade(Rgb c, double f) => ColorHelper.FromArgb(255,
        (byte)Math.Clamp(c.R * f, 0, 255), (byte)Math.Clamp(c.G * f, 0, 255), (byte)Math.Clamp(c.B * f, 0, 255));
}
