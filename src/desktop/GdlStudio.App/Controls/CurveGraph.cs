using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace GdlStudio.App.Controls;

public enum CurveGraphKind { Eq, Dynamics }

/// <summary>
/// Zeichnet normierte Kurven (flach: x0, y0, x1, y1 … jeweils 0..1) aus dem FatChannelViewModel:
/// EQ-Frequenzgang (log. Frequenzachse, ±18 dB) oder Dynamics-Kennlinie (-60..0 dB).
/// </summary>
public sealed partial class CurveGraph : ContentControl
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(object), typeof(CurveGraph), new PropertyMetadata(null, (d, _) => ((CurveGraph)d).Redraw()));
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(CurveGraphKind), typeof(CurveGraph), new PropertyMetadata(CurveGraphKind.Eq, (d, _) => ((CurveGraph)d).Redraw()));

    private readonly Canvas _canvas = new();

    public CurveGraph()
    {
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _canvas;
        SizeChanged += (_, _) => Redraw();
    }

    public object? Points { get => GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public CurveGraphKind Kind { get => (CurveGraphKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    private void Redraw()
    {
        var res = Application.Current.Resources;
        var (w, h) = (ActualWidth, ActualHeight);
        _canvas.Children.Clear();
        _canvas.Background = (Brush)res["Gdl.FaderTrack"];
        if (w <= 0 || h <= 0) return;
        var grid = (Brush)res["Gdl.Border"];
        var label = (Brush)res["Gdl.TextSecondary"];

        void HLine(double y, string text)
        {
            _canvas.Children.Add(new Line { X1 = 0, X2 = w, Y1 = y, Y2 = y, Stroke = grid, StrokeThickness = 1 });
            var t = new TextBlock { Text = text, FontSize = 9, Foreground = label };
            Canvas.SetLeft(t, 4);
            Canvas.SetTop(t, y - 12);
            _canvas.Children.Add(t);
        }
        void VLine(double x, string text)
        {
            _canvas.Children.Add(new Line { X1 = x, X2 = x, Y1 = 0, Y2 = h, Stroke = grid, StrokeThickness = 1 });
            var t = new TextBlock { Text = text, FontSize = 9, Foreground = label };
            Canvas.SetLeft(t, x + 3);
            Canvas.SetTop(t, h - 14);
            _canvas.Children.Add(t);
        }

        if (Kind == CurveGraphKind.Eq)
        {
            foreach (var db in new[] { 12, 6, 0, -6, -12 }) HLine(h * (0.5 - db / 36.0), db > 0 ? $"+{db}" : $"{db}");
            foreach (var (f, t) in new[] { (50.0, "50"), (100.0, "100"), (200.0, "200"), (500.0, "500"), (1000.0, "1k"), (2000.0, "2k"), (5000.0, "5k"), (10000.0, "10k") })
                VLine(w * Math.Log(f / 20) / Math.Log(1000), t);
        }
        else
        {
            foreach (var db in new[] { -12, -24, -36, -48 })
            {
                HLine(h * (-db / 60.0), $"{db}");
                VLine(w * (1 + db / 60.0), $"{db}");
            }
            _canvas.Children.Add(new Line { X1 = 0, Y1 = h, X2 = w, Y2 = 0, Stroke = grid, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 4 } });
        }

        if (Points is not double[] data || data.Length < 4) return;
        var poly = new Polyline { Stroke = (Brush)res["Gdl.Accent"], StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
        var collection = new PointCollection();
        for (int i = 0; i + 1 < data.Length; i += 2)
        {
            var (x, y) = (data[i], data[i + 1]);
            // Dynamics-Y ist "oben = laut", Canvas-Y wächst nach unten.
            var py = Kind == CurveGraphKind.Dynamics ? (1 - y) * h : y * h;
            collection.Add(new Windows.Foundation.Point(x * w, py));
        }
        poly.Points = collection;
        _canvas.Children.Add(poly);
    }
}
