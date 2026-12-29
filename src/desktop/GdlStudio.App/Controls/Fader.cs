using GdlStudio.Core.Audio;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;

namespace GdlStudio.App.Controls;

/// <summary>
/// Vertikaler Pultfader mit dB-Skala. Value ist die Faderposition 0..1 (Kennlinie:
/// <see cref="FaderScale"/>). Bedienung: Ziehen (Shift = fein), Mausrad (±1 dB,
/// Shift ±0,1 dB), Doppelklick = 0 dB, Pfeiltasten ±0,5 dB, Bild ±3 dB,
/// Pos1 = 0 dB, Ende = -∞.
/// </summary>
public sealed partial class Fader : ContentControl, IRangeHost
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(Fader), new PropertyMetadata(FaderScale.UnityPosition, OnValueChanged));

    public static readonly DependencyProperty ShowScaleProperty = DependencyProperty.Register(
        nameof(ShowScale), typeof(bool), typeof(Fader), new PropertyMetadata(true, (d, _) => ((Fader)d).Rebuild()));

    public event EventHandler? GestureCompleted;

    /// <summary>Kappenhöhe: auch für die getrennte Skala (<see cref="DbScale"/>), damit Striche und Kappe übereinstimmen.</summary>
    internal const double CapHeight = 24;
    private const double TrackWidth = 4;
    private double CapWidth => ShowScale ? 34 : Math.Clamp(ActualWidth - 4, 18, 36);
    private readonly Canvas _canvas = new();
    private readonly Rectangle _track = new() { Width = TrackWidth, RadiusX = 3, RadiusY = 3 };
    private readonly Rectangle _unityMark = new() { Height = 2 };
    private readonly Rectangle _fill = new() { Width = TrackWidth, RadiusX = 2, RadiusY = 2, IsHitTestVisible = false };
    private readonly Rectangle _capLine = new() { Height = 3, RadiusX = 1, RadiusY = 1, IsHitTestVisible = false };

    public static readonly DependencyProperty CapColorProperty = DependencyProperty.Register(
        nameof(CapColor), typeof(Brush), typeof(Fader), new PropertyMetadata(null, (d, _) => ((Fader)d).Rebuild()));
    /// <summary>Kräftige Farbe für Kappenlinie und Pegelweg (z. B. Bereichsfarbe des Kanals).</summary>
    public Brush? CapColor { get => (Brush?)GetValue(CapColorProperty); set => SetValue(CapColorProperty, value); }
    private readonly Border _cap = new() { Height = CapHeight, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1) };
    private readonly StackPanel _grip = new() { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
    private bool _dragging;
    private double _dragStartY, _dragStartValue;
    private RangeAutomationPeer? _peer;

    public Fader()
    {
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        MinWidth = 20;
        MinHeight = 120;
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        // Griffkappe: drei Rillen, mittlere als 0-Linie betont
        for (int i = 0; i < 3; i++) _grip.Children.Add(new Rectangle { Height = i == 1 ? 2 : 1, Margin = new Thickness(4, 0, 4, 0) });
        _cap.Child = _grip;
        _canvas.Background = Background;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _canvas;
        Rebuild();
        SizeChanged += (_, _) => Rebuild();
        Loaded += (_, _) => Rebuild();
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCaptureLost += (_, _) => EndDrag();
        PointerWheelChanged += OnWheel;
        DoubleTapped += (_, e) => { SetDb(0); GestureCompleted?.Invoke(this, EventArgs.Empty); e.Handled = true; };
        KeyDown += OnKeyDown;
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1.0 : 0.4;
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, Math.Clamp(value, 0, 1));
    }

    public bool ShowScale
    {
        get => (bool)GetValue(ShowScaleProperty);
        set => SetValue(ShowScaleProperty, value);
    }

    public double Minimum => 0;
    public double Maximum => 1;
    public double SmallChange => 0.01;
    public double LargeChange => 0.05;
    public string ValueText => FaderScale.Format(FaderScale.ToDb(Value)) + " dB";

    protected override AutomationPeer OnCreateAutomationPeer() => _peer = new RangeAutomationPeer(this, this);

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var f = (Fader)d;
        f.PositionCap();
        f._peer?.RaiseValueChanged((double)e.OldValue, (double)e.NewValue);
    }

    private double TrackX => ShowScale ? ActualWidth - CapWidth / 2 - 4 : ActualWidth / 2;
    private double Usable => Math.Max(1, ActualHeight - CapHeight);
    private double YFor(double position) => CapHeight / 2 + (1 - position) * Usable;

    private void Rebuild()
    {
        var res = Application.Current.Resources;
        _track.Fill = (Brush)res["Gdl.FaderTrack"];
        _unityMark.Fill = (Brush)res["Gdl.Accent"];
        var color = CapColor ?? (Brush)res["Gdl.Accent"];
        // Kappe wie ein Hardware-Fader: dunkler Körper mit Lichtkante, kräftige Farblinie in der Mitte
        _cap.Background = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(0, 1),
            GradientStops =
            {
                new GradientStop { Color = Windows.UI.Color.FromArgb(255, 0x5A, 0x5E, 0x52), Offset = 0 },
                new GradientStop { Color = Windows.UI.Color.FromArgb(255, 0x34, 0x37, 0x2E), Offset = 0.45 },
                new GradientStop { Color = Windows.UI.Color.FromArgb(255, 0x1A, 0x1C, 0x16), Offset = 1 },
            },
        };
        _cap.BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x0A, 0x0B, 0x08));
        _cap.Width = CapWidth;
        var grips = _grip.Children.OfType<Rectangle>().ToList();
        for (int i = 0; i < grips.Count; i++)
        {
            grips[i].Fill = i == 1 ? color : new SolidColorBrush(Windows.UI.Color.FromArgb(160, 0x0A, 0x0B, 0x08));
            grips[i].Height = i == 1 ? 3 : 1;
        }
        _fill.Fill = color;
        _fill.Opacity = 0.9;

        _canvas.Children.Clear();
        if (ActualHeight <= 0 || ActualWidth <= 0) return;

        var x = TrackX;
        _track.Height = Usable;
        Canvas.SetLeft(_track, x - TrackWidth / 2);
        Canvas.SetTop(_track, CapHeight / 2);
        _canvas.Children.Add(_track);
        _canvas.Children.Add(_fill);

        if (ShowScale)
        {
            foreach (var tick in FaderScale.Ticks)
            {
                var y = YFor(FaderScale.ToPosition(tick));
                var line = new Rectangle { Width = tick == 0 ? 10 : 6, Height = 1, Fill = (Brush)res[tick == 0 ? "Gdl.Accent" : "Gdl.TextSecondary"] };
                Canvas.SetLeft(line, x - CapWidth / 2 - 12);
                Canvas.SetTop(line, y);
                _canvas.Children.Add(line);
                var label = new TextBlock
                {
                    Text = tick > 0 ? $"+{tick:0}" : $"{tick:0}",
                    FontSize = 9,
                    Width = 22,
                    TextAlignment = TextAlignment.Right,
                    Foreground = (Brush)res[tick == 0 ? "Gdl.TextPrimary" : "Gdl.TextSecondary"],
                };
                Canvas.SetLeft(label, x - CapWidth / 2 - 38);
                Canvas.SetTop(label, y - 7);
                _canvas.Children.Add(label);
            }
            var inf = new TextBlock { Text = "-∞", FontSize = 9, Width = 22, TextAlignment = TextAlignment.Right, Foreground = (Brush)res["Gdl.TextSecondary"] };
            Canvas.SetLeft(inf, x - CapWidth / 2 - 38);
            Canvas.SetTop(inf, YFor(0) - 7);
            _canvas.Children.Add(inf);
        }

        _unityMark.Width = TrackWidth + 8;
        Canvas.SetLeft(_unityMark, x - (TrackWidth + 8) / 2);
        Canvas.SetTop(_unityMark, YFor(FaderScale.UnityPosition) - 1);
        _canvas.Children.Add(_unityMark);

        _canvas.Children.Add(_cap);
        PositionCap();
    }

    private void PositionCap()
    {
        if (ActualHeight <= 0) return;
        Canvas.SetLeft(_cap, TrackX - CapWidth / 2);
        Canvas.SetTop(_cap, YFor(Value) - CapHeight / 2);
        // Pegelweg: farbig vom unteren Ende bis zur Kappe
        var top = YFor(Value);
        _fill.Height = Math.Max(0, YFor(0) - top);
        Canvas.SetLeft(_fill, TrackX - TrackWidth / 2);
        Canvas.SetTop(_fill, top);
    }

    private void SetDb(double db) => Value = FaderScale.ToPosition(FaderScale.ClampDb(db));

    private void StepDb(double delta)
    {
        var db = FaderScale.ToDb(Value);
        if (double.IsNegativeInfinity(db)) db = delta > 0 ? -60 - delta : db;
        SetDb(db + delta);
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!IsEnabled) return;
        Focus(FocusState.Pointer);
        _dragging = CapturePointer(e.Pointer);
        _dragStartY = e.GetCurrentPoint(this).Position.Y;
        _dragStartValue = Value;
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        var dy = e.GetCurrentPoint(this).Position.Y - _dragStartY;
        var fine = (e.KeyModifiers & VirtualKeyModifiers.Shift) != 0 ? 0.2 : 1.0;
        Value = _dragStartValue - dy / Usable * fine;
        e.Handled = true;
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        ReleasePointerCapture(e.Pointer);
        EndDrag();
        e.Handled = true;
    }

    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        GestureCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        if (!IsEnabled) return;
        var delta = e.GetCurrentPoint(this).Properties.MouseWheelDelta;
        var step = (e.KeyModifiers & VirtualKeyModifiers.Shift) != 0 ? 0.1 : 1.0;
        StepDb(Math.Sign(delta) * step);
        GestureCompleted?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!IsEnabled) return;
        switch (e.Key)
        {
            case VirtualKey.Up: StepDb(0.5); break;
            case VirtualKey.Down: StepDb(-0.5); break;
            case VirtualKey.PageUp: StepDb(3); break;
            case VirtualKey.PageDown: StepDb(-3); break;
            case VirtualKey.Home: SetDb(0); break;
            case VirtualKey.End: Value = 0; break;
            default: return;
        }
        GestureCompleted?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }
}
