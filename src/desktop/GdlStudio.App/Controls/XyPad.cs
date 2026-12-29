using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;

namespace GdlStudio.App.Controls;

/// <summary>
/// GAS XY-Pad (Masterplan Kap. 17): X = Pan/Balance (derselbe Wert wie der Pan-Knopf),
/// Y = Stereobreite 0..200 % (nur Stereo). Klick setzt, Ziehen bewegt beide Achsen, Shift = fein,
/// Pfeiltasten = Schritte, Doppelklick = neutral. Ist die Y-Achse gesperrt, wirkt nur X.
/// </summary>
public sealed partial class XyPad : ContentControl
{
    public static readonly DependencyProperty XValueProperty = DependencyProperty.Register(
        nameof(XValue), typeof(double), typeof(XyPad), new PropertyMetadata(0.0, (d, _) => ((XyPad)d).UpdateVisual()));
    public static readonly DependencyProperty YValueProperty = DependencyProperty.Register(
        nameof(YValue), typeof(double), typeof(XyPad), new PropertyMetadata(1.0, (d, _) => ((XyPad)d).UpdateVisual()));
    public static readonly DependencyProperty IsYEnabledProperty = DependencyProperty.Register(
        nameof(IsYEnabled), typeof(bool), typeof(XyPad), new PropertyMetadata(true, (d, _) => ((XyPad)d).UpdateVisual()));
    public static readonly DependencyProperty YLabelProperty = DependencyProperty.Register(
        nameof(YLabel), typeof(string), typeof(XyPad), new PropertyMetadata("WIDTH", (d, _) => ((XyPad)d).UpdateVisual()));
    public static readonly DependencyProperty YBottomLabelProperty = DependencyProperty.Register(
        nameof(YBottomLabel), typeof(string), typeof(XyPad), new PropertyMetadata("NARROW", (d, _) => ((XyPad)d).UpdateVisual()));
    public string YBottomLabel { get => (string)GetValue(YBottomLabelProperty); set => SetValue(YBottomLabelProperty, value); }

    public static readonly DependencyProperty DotColorProperty = DependencyProperty.Register(
        nameof(DotColor), typeof(Brush), typeof(XyPad), new PropertyMetadata(null, (d, _) => ((XyPad)d).UpdateVisual()));

    public event EventHandler? GestureCompleted;

    // X: -1..1, Y: 0..2 (unten schmal/mono, oben breit), neutral 0 / 1.
    private const double YMin = 0, YMax = 2;
    private readonly Canvas _canvas = new();
    private readonly Rectangle _frame = new() { StrokeThickness = 1, RadiusX = 3, RadiusY = 3 };
    private readonly Line _hAxis = new() { StrokeThickness = 1 }, _vAxis = new() { StrokeThickness = 1 };
    private readonly Line _hGuide = new() { StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 2, 2 } }, _vGuide = new() { StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 2, 2 } };
    private readonly Ellipse _dot = new() { Width = 11, Height = 11, StrokeThickness = 2 };
    private readonly Ellipse _dotCore = new() { Width = 3, Height = 3 };
    private readonly TextBlock _title = Label("XY"), _yTop = Label(""), _yBottom = Label("NARROW"), _l = Label("L"), _r = Label("R");
    private readonly List<Line> _grid = [];
    private bool _dragging;
    private Windows.Foundation.Point _start;
    private double _startX, _startY;

    public XyPad()
    {
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        _canvas.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _canvas.Children.Add(_frame);
        for (int i = 0; i < 6; i++) { var g = new Line { StrokeThickness = 1, Opacity = 0.35 }; _grid.Add(g); _canvas.Children.Add(g); }
        foreach (var e in new UIElement[] { _hAxis, _vAxis, _hGuide, _vGuide, _title, _yTop, _yBottom, _l, _r, _dot, _dotCore }) _canvas.Children.Add(e);
        Content = _canvas;
        SizeChanged += (_, _) => UpdateVisual();
        Loaded += (_, _) => UpdateVisual();
        ActualThemeChanged += (_, _) => UpdateVisual();

        PointerPressed += (_, e) =>
        {
            Focus(FocusState.Pointer);
            _dragging = CapturePointer(e.Pointer);
            var p = e.GetCurrentPoint(this).Position;
            _start = p;
            SetFromPoint(p);            // Klick setzt den Punkt
            _startX = XValue;
            _startY = YValue;
            e.Handled = true;
        };
        PointerMoved += (_, e) =>
        {
            if (!_dragging) return;
            var p = e.GetCurrentPoint(this).Position;
            if ((e.KeyModifiers & VirtualKeyModifiers.Shift) != 0)
            {
                // fein: Bewegung relativ, ein Fünftel der Strecke
                var (w, h) = Area();
                XValue = Math.Clamp(_startX + (p.X - _start.X) / w * 2 * 0.2, -1, 1);
                if (IsYEnabled) YValue = Math.Clamp(_startY - (p.Y - _start.Y) / h * (YMax - YMin) * 0.2, YMin, YMax);
            }
            else
            {
                SetFromPoint(p);
            }
            e.Handled = true;
        };
        PointerReleased += (_, e) => { ReleasePointerCapture(e.Pointer); End(); e.Handled = true; };
        PointerCaptureLost += (_, _) => End();
        DoubleTapped += (_, e) =>
        {
            XValue = 0;
            if (IsYEnabled) YValue = 1;
            GestureCompleted?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        };
        KeyDown += (_, e) =>
        {
            var fine = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            var sx = fine ? 0.01 : 0.05;
            var sy = fine ? 0.01 : 0.05;
            switch (e.Key)
            {
                case VirtualKey.Left: XValue = Math.Clamp(XValue - sx, -1, 1); break;
                case VirtualKey.Right: XValue = Math.Clamp(XValue + sx, -1, 1); break;
                case VirtualKey.Up when IsYEnabled: YValue = Math.Clamp(YValue + sy, YMin, YMax); break;
                case VirtualKey.Down when IsYEnabled: YValue = Math.Clamp(YValue - sy, YMin, YMax); break;
                default: return;
            }
            GestureCompleted?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        };
    }

    public double XValue { get => (double)GetValue(XValueProperty); set => SetValue(XValueProperty, value); }
    public double YValue { get => (double)GetValue(YValueProperty); set => SetValue(YValueProperty, value); }
    public bool IsYEnabled { get => (bool)GetValue(IsYEnabledProperty); set => SetValue(IsYEnabledProperty, value); }
    public string YLabel { get => (string)GetValue(YLabelProperty); set => SetValue(YLabelProperty, value); }
    public Brush? DotColor { get => (Brush?)GetValue(DotColorProperty); set => SetValue(DotColorProperty, value); }

    private static TextBlock Label(string t) => new() { Text = t, FontSize = 8, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 60, IsHitTestVisible = false };

    // Zeichenfläche (innerhalb von Rand und Beschriftung)
    private const double Pad = 12;
    private (double W, double H) Area() => (Math.Max(1, ActualWidth - 2 * Pad), Math.Max(1, ActualHeight - 2 * Pad - 4));

    private void SetFromPoint(Windows.Foundation.Point p)
    {
        var (w, h) = Area();
        XValue = Math.Round(Math.Clamp((p.X - Pad) / w * 2 - 1, -1, 1), 2);
        if (IsYEnabled) YValue = Math.Round(Math.Clamp(YMax - (p.Y - Pad - 4) / h * (YMax - YMin), YMin, YMax), 2);
    }

    private void End()
    {
        if (!_dragging) return;
        _dragging = false;
        GestureCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateVisual()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var res = Application.Current.Resources;
        var line = (Brush)res["Gdl.Border"];
        var muted = (Brush)res["Gdl.TextSecondary"];
        var accent = DotColor ?? (Brush)res["Gdl.Accent"];
        _frame.Width = ActualWidth;
        _frame.Height = ActualHeight;
        _frame.Fill = (Brush)res["Gdl.FaderTrack"];
        _frame.Stroke = line;

        var (w, h) = Area();
        double x0 = Pad, y0 = Pad + 4;
        // Raster: 3 senkrechte, 3 waagrechte Linien
        for (int i = 0; i < 3; i++)
        {
            var gx = _grid[i];
            gx.Stroke = line;
            gx.X1 = gx.X2 = x0 + w * (i + 1) / 4.0;
            gx.Y1 = y0; gx.Y2 = y0 + h;
            var gy = _grid[i + 3];
            gy.Stroke = line;
            gy.Y1 = gy.Y2 = y0 + h * (i + 1) / 4.0;
            gy.X1 = x0; gy.X2 = x0 + w;
        }
        _hAxis.Stroke = _vAxis.Stroke = muted;
        _hAxis.X1 = x0; _hAxis.X2 = x0 + w; _hAxis.Y1 = _hAxis.Y2 = y0 + h / 2;
        _vAxis.Y1 = y0; _vAxis.Y2 = y0 + h; _vAxis.X1 = _vAxis.X2 = x0 + w / 2;

        var px = x0 + (Math.Clamp(XValue, -1, 1) + 1) / 2 * w;
        var yv = IsYEnabled ? Math.Clamp(YValue, YMin, YMax) : 1;
        var py = y0 + (YMax - yv) / (YMax - YMin) * h;
        _hGuide.Stroke = _vGuide.Stroke = accent;
        _hGuide.X1 = x0; _hGuide.X2 = px; _hGuide.Y1 = _hGuide.Y2 = py;
        _vGuide.X1 = _vGuide.X2 = px; _vGuide.Y1 = py; _vGuide.Y2 = y0 + h;
        _hGuide.Opacity = _vGuide.Opacity = 0.6;

        _dot.Stroke = accent;
        _dot.Fill = (Brush)res["Gdl.FaderTrack"];
        _dotCore.Fill = accent;
        Canvas.SetLeft(_dot, px - _dot.Width / 2);
        Canvas.SetTop(_dot, py - _dot.Height / 2);
        Canvas.SetLeft(_dotCore, px - _dotCore.Width / 2);
        Canvas.SetTop(_dotCore, py - _dotCore.Height / 2);

        foreach (var t in new[] { _title, _yTop, _yBottom, _l, _r }) t.Foreground = muted;
        _yTop.Text = YLabel;
        _yTop.Opacity = _yBottom.Opacity = IsYEnabled ? 1 : 0.45;
        _yBottom.Text = IsYEnabled ? YBottomLabel : "—";
        Canvas.SetLeft(_title, 4); Canvas.SetTop(_title, 2);
        _yTop.Measure(new Windows.Foundation.Size(200, 50));
        Canvas.SetLeft(_yTop, (ActualWidth - _yTop.DesiredSize.Width) / 2); Canvas.SetTop(_yTop, 2);
        _yBottom.Measure(new Windows.Foundation.Size(200, 50));
        Canvas.SetLeft(_yBottom, (ActualWidth - _yBottom.DesiredSize.Width) / 2); Canvas.SetTop(_yBottom, ActualHeight - 12);
        Canvas.SetLeft(_l, 3); Canvas.SetTop(_l, y0 + h / 2 - 6);
        _r.Measure(new Windows.Foundation.Size(50, 50));
        Canvas.SetLeft(_r, ActualWidth - _r.DesiredSize.Width - 3); Canvas.SetTop(_r, y0 + h / 2 - 6);
        _dot.Opacity = IsEnabled ? 1 : 0.4;
    }
}
