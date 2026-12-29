using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;

namespace GdlStudio.App.Controls;

/// <summary>
/// Drehregler (Gain, Pan, Send). Vertikal ziehen, Shift = fein, Mausrad,
/// Doppelklick = Standardwert, Pfeiltasten.
/// </summary>
public sealed partial class Knob : ContentControl, IRangeHost
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(Knob), new PropertyMetadata(0.0, (d, e) => ((Knob)d).OnValue((double)e.OldValue, (double)e.NewValue)));
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(Knob), new PropertyMetadata(-1.0, (d, _) => ((Knob)d).UpdateVisual()));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(Knob), new PropertyMetadata(1.0, (d, _) => ((Knob)d).UpdateVisual()));
    public static readonly DependencyProperty DefaultValueProperty = DependencyProperty.Register(
        nameof(DefaultValue), typeof(double), typeof(Knob), new PropertyMetadata(0.0));
    public static readonly DependencyProperty IsBipolarProperty = DependencyProperty.Register(
        nameof(IsBipolar), typeof(bool), typeof(Knob), new PropertyMetadata(true, (d, _) => ((Knob)d).UpdateVisual()));
    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(
        nameof(Unit), typeof(string), typeof(Knob), new PropertyMetadata(""));

    /// <summary>Farbe von Wertebogen und Zeiger (CONSOLE V2: Bereichsfarbe des Kanals). Leer = Akzent.</summary>
    public static readonly DependencyProperty ArcBrushProperty = DependencyProperty.Register(
        nameof(ArcBrush), typeof(Brush), typeof(Knob), new PropertyMetadata(null, (d, _) => ((Knob)d).UpdateVisual()));
    public Brush? ArcBrush { get => (Brush?)GetValue(ArcBrushProperty); set => SetValue(ArcBrushProperty, value); }

    public event EventHandler? GestureCompleted;

    private const double Sweep = 270;
    private readonly Polyline _track = new() { StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly Grid _root = new();
    private readonly Ellipse _body = new() { StrokeThickness = 1 };
    private readonly Line _pointer = new() { StrokeThickness = 2, StrokeEndLineCap = PenLineCap.Round, StrokeStartLineCap = PenLineCap.Round };
    private readonly Polyline _arc = new() { StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private bool _dragging;
    private double _startY, _startValue;
    private RangeAutomationPeer? _peer;

    public Knob()
    {
        Width = 34;
        Height = 34;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        _root.Children.Add(_track);
        _root.Children.Add(_arc);
        _root.Children.Add(_body);
        _root.Children.Add(_pointer);
        _root.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _body.Margin = new Thickness(6);
        Content = _root;
        SizeChanged += (_, _) => UpdateVisual();
        Loaded += (_, _) => UpdateVisual();
        PointerPressed += (_, e) =>
        {
            Focus(FocusState.Pointer);
            _dragging = CapturePointer(e.Pointer);
            _startY = e.GetCurrentPoint(this).Position.Y;
            _startValue = Value;
            e.Handled = true;
        };
        PointerMoved += (_, e) =>
        {
            if (!_dragging) return;
            var fine = (e.KeyModifiers & VirtualKeyModifiers.Shift) != 0 ? 0.2 : 1.0;
            var dy = _startY - e.GetCurrentPoint(this).Position.Y;
            Value = Math.Clamp(_startValue + dy / 150.0 * (Maximum - Minimum) * fine, Minimum, Maximum);
            e.Handled = true;
        };
        PointerReleased += (_, e) => { ReleasePointerCapture(e.Pointer); End(); e.Handled = true; };
        PointerCaptureLost += (_, _) => End();
        PointerWheelChanged += (_, e) =>
        {
            var step = (Maximum - Minimum) / ((e.KeyModifiers & VirtualKeyModifiers.Shift) != 0 ? 400 : 50);
            Value = Math.Clamp(Value + Math.Sign(e.GetCurrentPoint(this).Properties.MouseWheelDelta) * step, Minimum, Maximum);
            GestureCompleted?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        };
        DoubleTapped += (_, e) => { Value = DefaultValue; GestureCompleted?.Invoke(this, EventArgs.Empty); e.Handled = true; };
        KeyDown += (_, e) =>
        {
            var step = SmallChange;
            if (e.Key is VirtualKey.Up or VirtualKey.Right) Value = Math.Clamp(Value + step, Minimum, Maximum);
            else if (e.Key is VirtualKey.Down or VirtualKey.Left) Value = Math.Clamp(Value - step, Minimum, Maximum);
            else return;
            GestureCompleted?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        };
    }

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double DefaultValue { get => (double)GetValue(DefaultValueProperty); set => SetValue(DefaultValueProperty, value); }
    public bool IsBipolar { get => (bool)GetValue(IsBipolarProperty); set => SetValue(IsBipolarProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public double SmallChange => (Maximum - Minimum) / 100;
    public double LargeChange => (Maximum - Minimum) / 10;
    public string ValueText => $"{Value:0.##} {Unit}".Trim();

    protected override AutomationPeer OnCreateAutomationPeer() => _peer = new RangeAutomationPeer(this, this);

    private void End()
    {
        if (!_dragging) return;
        _dragging = false;
        GestureCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void OnValue(double oldValue, double newValue)
    {
        UpdateVisual();
        _peer?.RaiseValueChanged(oldValue, newValue);
    }

    private void UpdateVisual()
    {
        var res = Application.Current.Resources;
        var accent = ArcBrush ?? (Brush)res["Gdl.Accent"];
        _body.Fill = (Brush)res["Gdl.FaderTrack"];
        _body.Stroke = (Brush)res["Gdl.Border"];
        _pointer.Stroke = accent;
        _arc.Stroke = accent;
        _track.Stroke = (Brush)res["Gdl.Border"];
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0 || Maximum <= Minimum) return;
        var c = size / 2;
        var t = (Math.Clamp(Value, Minimum, Maximum) - Minimum) / (Maximum - Minimum);
        var angle = -Sweep / 2 + t * Sweep;
        var rad = (angle - 90) * Math.PI / 180;
        var inner = c - 8;
        _pointer.X1 = c + Math.Cos(rad) * inner * 0.45;
        _pointer.Y1 = c + Math.Sin(rad) * inner * 0.45;
        _pointer.X2 = c + Math.Cos(rad) * inner;
        _pointer.Y2 = c + Math.Sin(rad) * inner;

        // Wertebogen: bipolar ab Mitte, unipolar ab Minimum.
        var startT = IsBipolar ? (Math.Clamp(DefaultValue, Minimum, Maximum) - Minimum) / (Maximum - Minimum) : 0;
        var (a0, a1) = (Math.Min(startT, t), Math.Max(startT, t));
        var points = new PointCollection();
        var r = c - 2;
        const int steps = 24;
        var full = new PointCollection();
        for (int i = 0; i <= 48; i++)
        {
            var ar = (-Sweep / 2 + i / 48.0 * Sweep - 90) * Math.PI / 180;
            full.Add(new Windows.Foundation.Point(c + Math.Cos(ar) * r, c + Math.Sin(ar) * r));
        }
        _track.Points = full;
        for (int i = 0; i <= steps; i++)
        {
            var at = a0 + (a1 - a0) * i / steps;
            var ar = (-Sweep / 2 + at * Sweep - 90) * Math.PI / 180;
            points.Add(new Windows.Foundation.Point(c + Math.Cos(ar) * r, c + Math.Sin(ar) * r));
        }
        _arc.Points = points;
    }
}
