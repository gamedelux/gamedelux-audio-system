using System.ComponentModel;
using GdlStudio.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace GdlStudio.App.Controls;

/// <summary>
/// Limiter direkt am Kanal-Meter (wie „Lim“ bei VoiceMeeter): liegt über Skala und Meter.
/// Nur die gelbe Linie selbst lässt sich greifen (± <see cref="GrabPx"/>): Ein Klick irgendwo aufs Meter
/// verstellt nichts mehr – früher landete so der MAIN-Limiter unbemerkt bei −13 dB und alles war leiser.
/// Mausrad an der Linie = ±1 dB. Ein- und ausgeschaltet wird mit der Taste „LIM“ oben am Meter
/// (gelb = an, grau = aus; die zuletzt gesetzte Grenze bleibt erhalten).
/// Darüber ein gelber Bereich mit „Lim −13“; greift er, leuchtet er.
/// Die dB-Zuordnung entspricht dem Meter (−60 … +6 dB).
/// </summary>
public sealed partial class LimiterOverlay : ContentControl
{
    public static readonly DependencyProperty StripProperty = DependencyProperty.Register(
        nameof(Strip), typeof(StripViewModel), typeof(LimiterOverlay), new PropertyMetadata(null, (d, e) => ((LimiterOverlay)d).OnStripChanged(e)));
    public StripViewModel? Strip { get => (StripViewModel?)GetValue(StripProperty); set => SetValue(StripProperty, value); }

    public event EventHandler? GestureCompleted;

    private static readonly Color Yellow = Color.FromArgb(255, 0xFF, 0xD0, 0x00);
    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Rectangle _zone = new() { IsHitTestVisible = false };
    private readonly Rectangle _line = new() { Height = 2, IsHitTestVisible = false };
    private readonly TextBlock _label = new() { FontSize = 8, FontWeight = Microsoft.UI.Text.FontWeights.Bold, IsHitTestVisible = false, TextAlignment = TextAlignment.Center };
    private readonly TextBlock _tagText = new() { Text = "LIM", FontSize = 8, FontWeight = Microsoft.UI.Text.FontWeights.Bold, IsHitTestVisible = false, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _tag = new() { Height = TagHeight, CornerRadius = new CornerRadius(2), IsHitTestVisible = false };
    /// <summary>Höhe der LIM-Taste oben am Meter.</summary>
    public const double TagHeight = 13;
    private StripViewModel? _subscribed;
    private bool _dragging;
    // Pinsel einmal anlegen: Update läuft im Meter-Takt, neue Windows-Objekte pro Takt stauen die Freigabe
    // (Finalizer wartet auf den UI-Thread) und lassen den Speicher bis in die Gigabytes wachsen.
    private static readonly SolidColorBrush ZoneIdle = new(Color.FromArgb(45, 0xFF, 0xD0, 0x00));
    private static readonly SolidColorBrush ZoneActive = new(Color.FromArgb(90, 0xFF, 0xD0, 0x00));
    private static readonly SolidColorBrush YellowBrush = new(Color.FromArgb(255, 0xFF, 0xD0, 0x00));
    private static readonly SolidColorBrush WhiteBrush = new(Microsoft.UI.Colors.White);
    private static readonly SolidColorBrush BlackBrush = new(Microsoft.UI.Colors.Black);
    private static readonly SolidColorBrush TagOffBack = new(Color.FromArgb(255, 0x2A, 0x2E, 0x36));
    private static readonly SolidColorBrush TagOffText = new(Color.FromArgb(255, 0x8A, 0x92, 0xA0));
    private (bool On, double Db, bool Active, double W, double H) _shown = (false, double.NaN, false, -1, -1);

    public LimiterOverlay()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        _canvas.Children.Add(_zone);
        _canvas.Children.Add(_line);
        _canvas.Children.Add(_label);
        _tag.Child = _tagText;
        _canvas.Children.Add(_tag);
        Content = _canvas;
        ToolTipService.SetToolTip(this, "Limiter: LIM oben = an/aus · gelbe Linie ziehen = Grenze · Mausrad an der Linie = ±1 dB");
        SizeChanged += (_, _) => Update();
        Loaded += (_, _) => { Subscribe(Strip); Update(); };
        Unloaded += (_, _) => Subscribe(null);
        PointerPressed += (_, e) =>
        {
            var pt = e.GetCurrentPoint(this);
            if (Strip is null || !pt.Properties.IsLeftButtonPressed) return;
            if (pt.Position.Y <= TagHeight)
            {
                // LIM-Taste: an/aus, die Grenze bleibt gespeichert
                if (Strip.LimiterOn) Strip.LimiterOff();
                else Strip.SetLimiter(Strip.LimiterDb);
                GestureCompleted?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                return;
            }
            if (!NearLine(pt.Position.Y)) return;
            _dragging = CapturePointer(e.Pointer);
            e.Handled = true;
        };
        PointerMoved += (_, e) =>
        {
            if (!_dragging || Strip is null) return;
            Strip.SetLimiter(YToDb(e.GetCurrentPoint(this).Position.Y));
            e.Handled = true;
        };
        PointerReleased += (_, e) =>
        {
            if (!_dragging) return;
            ReleasePointerCapture(e.Pointer);
            End();
            e.Handled = true;
        };
        PointerCaptureLost += (_, _) => End();
        DoubleTapped += (_, e) =>
        {
            // Doppelklick auf die LIM-Taste wäre zweimal umschalten: schlucken, sonst nichts tun
            if (e.GetPosition(this).Y <= TagHeight) e.Handled = true;
        };
        PointerWheelChanged += (_, e) =>
        {
            var pt = e.GetCurrentPoint(this);
            if (Strip is null || !NearLine(pt.Position.Y)) return;
            var step = Math.Sign(pt.Properties.MouseWheelDelta);
            Strip.SetLimiter(Strip.LimiterDb + step);
            GestureCompleted?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        };
    }

    /// <summary>Greifbereich um die Limiter-Linie (Pixel).</summary>
    public const double GrabPx = 7;

    private bool NearLine(double y) => Strip is { LimiterOn: true } s && Math.Abs(y - DbToY(s.LimiterDb)) <= GrabPx;

    private void End()
    {
        if (!_dragging) return;
        _dragging = false;
        GestureCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void OnStripChanged(DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded) Subscribe(e.NewValue as StripViewModel);
        Update();
    }

    private void Subscribe(StripViewModel? s)
    {
        if (_subscribed is not null) _subscribed.PropertyChanged -= OnStripPropertyChanged;
        _subscribed = s;
        if (s is not null) s.PropertyChanged += OnStripPropertyChanged;
    }

    private void OnStripPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StripViewModel.LimiterDb) or nameof(StripViewModel.LimiterOn) or nameof(StripViewModel.LimGrDb) or "" or null)
            Update();
    }

    // gleiche Zuordnung wie das Meter: (dB + 60) / 66
    private double DbToY(double db) => (1 - Math.Clamp((db + 60) / 66.0, 0, 1)) * ActualHeight;
    private double YToDb(double y) => Math.Clamp(Math.Round((1 - Math.Clamp(y / Math.Max(1, ActualHeight), 0, 1)) * 66 - 60), -60, 0);

    private void Update()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0 || Strip is null) return;
        var on = Strip.LimiterOn;
        var active = on && Strip.LimGrDb > 0.3;  // greift gerade
        var state = (on, on ? Strip.LimiterDb : double.NaN, active, ActualWidth, ActualHeight);
        if (state.Equals(_shown)) return;  // nichts geändert: keine Arbeit im Meter-Takt
        var first = _shown.W < 0 || _shown.On != on || _shown.W != ActualWidth || _shown.H != ActualHeight || !_shown.Db.Equals(state.Item2);
        _shown = state;
        _zone.Visibility = _line.Visibility = _label.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _tag.Width = ActualWidth;
        _tag.Background = on ? YellowBrush : TagOffBack;
        _tagText.Foreground = on ? BlackBrush : TagOffText;
        if (!on) return;
        _zone.Fill = active ? ZoneActive : ZoneIdle;
        _label.Foreground = active ? WhiteBrush : YellowBrush;
        if (!first) return;
        var y = DbToY(Strip.LimiterDb);
        _zone.Width = ActualWidth;
        _zone.Height = Math.Max(0, y);
        _zone.Stroke = YellowBrush;
        _zone.StrokeThickness = 1;
        _line.Width = ActualWidth;
        _line.Fill = YellowBrush;
        Canvas.SetTop(_line, y - 1);
        _label.Text = $"Lim\n{Strip.LimiterDb:0}";
        _label.Width = ActualWidth;
        _label.LineHeight = 9;
        _label.Measure(new Windows.Foundation.Size(ActualWidth, 40));
        // Beschriftung im gelben Bereich, bei sehr hoher Grenze darunter
        Canvas.SetTop(_label, y > _label.DesiredSize.Height + 2 ? y - _label.DesiredSize.Height - 2 : y + 3);
    }
}
