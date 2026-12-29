using GdlStudio.Core.Audio;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace GdlStudio.App.Controls;

/// <summary>
/// dB-Skala links neben Meter und Fader (CONSOLE V2). Gleiche Geometrie wie <see cref="Fader"/>:
/// die Striche stehen exakt auf Höhe der Faderkappe für den jeweiligen Wert.
/// </summary>
public sealed partial class DbScale : ContentControl
{
    private readonly Canvas _canvas = new();

    public DbScale()
    {
        IsTabStop = false;
        IsHitTestVisible = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _canvas;
        SizeChanged += (_, _) => Rebuild();
        Loaded += (_, _) => Rebuild();
        ActualThemeChanged += (_, _) => Rebuild();
    }

    private void Rebuild()
    {
        _canvas.Children.Clear();
        if (ActualHeight <= 0 || ActualWidth <= 0) return;
        var res = Application.Current.Resources;
        var usable = Math.Max(1, ActualHeight - Fader.CapHeight);
        double Y(double pos) => Fader.CapHeight / 2 + (1 - pos) * usable;
        void Label(string text, double y, bool unity)
        {
            var t = new TextBlock
            {
                Text = text,
                FontSize = 8.5,
                Width = ActualWidth - 3,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.None,
                TextAlignment = TextAlignment.Right,
                Foreground = (Brush)res[unity ? "Gdl.TextPrimary" : "Gdl.TextSecondary"],
                FontWeight = unity ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            };
            Canvas.SetLeft(t, -2);  // etwas Platz nach links, damit „-24“ ganz zu sehen ist
            Canvas.SetTop(t, y - 7);
            _canvas.Children.Add(t);
            var tick = new Rectangle { Width = 3, Height = 1, Fill = (Brush)res[unity ? "Gdl.Accent" : "Gdl.TextSecondary"] };
            Canvas.SetLeft(tick, ActualWidth - 3);
            Canvas.SetTop(tick, y);
            _canvas.Children.Add(tick);
        }
        var head = new TextBlock { Text = "dB", FontSize = 9, Width = ActualWidth - 4, TextAlignment = TextAlignment.Right, Foreground = (Brush)res["Gdl.TextSecondary"] };
        Canvas.SetTop(head, -2);
        _canvas.Children.Add(head);
        foreach (var db in FaderScale.Ticks) Label(db > 0 ? $"+{db:0}" : $"{db:0}", Y(FaderScale.ToPosition(db)), db == 0);
        Label("-∞", Y(0), false);
    }
}
