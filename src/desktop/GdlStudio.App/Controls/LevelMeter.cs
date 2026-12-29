using System.Windows.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using GdlStudio.App.Services;
using GdlStudio.Core.ViewModels;

namespace GdlStudio.App.Controls;

/// <summary>
/// Stereo-LED-Meter (-60..+6 dBFS) mit Peak-Hold-Linie und klickbarer Clip-LED.
/// Die Werte stammen aus StripViewModel (Engine-Daten bzw. gekennzeichneter Demo-Modus). Ist der
/// DataContext ein Kanal, holt sich das Meter seine Pegel selbst im <see cref="MeterClock"/>-Takt
/// (ohne Binding); LevelL/R und PeakL/R bleiben für andere Verwendungen.
/// </summary>
public sealed partial class LevelMeter : ContentControl
{
    public static readonly DependencyProperty LevelLProperty = Register(nameof(LevelL));
    public static readonly DependencyProperty LevelRProperty = Register(nameof(LevelR));
    public static readonly DependencyProperty PeakLProperty = Register(nameof(PeakL));
    public static readonly DependencyProperty PeakRProperty = Register(nameof(PeakR));
    public static readonly DependencyProperty IsClippedProperty = DependencyProperty.Register(
        nameof(IsClipped), typeof(bool), typeof(LevelMeter), new PropertyMetadata(false, (d, _) => ((LevelMeter)d).Update()));
    public static readonly DependencyProperty ClipResetCommandProperty = DependencyProperty.Register(
        nameof(ClipResetCommand), typeof(ICommand), typeof(LevelMeter), new PropertyMetadata(null));

    private static DependencyProperty Register(string name) => DependencyProperty.Register(
        name, typeof(double), typeof(LevelMeter), new PropertyMetadata(0.0, (d, _) => ((LevelMeter)d).Update()));

    private const double ClipHeight = 6, Gap = 2, SegmentPitch = 3;
    private readonly Grid _root = new() { ColumnSpacing = Gap };
    private readonly Bar _left = new(), _right = new();
    private readonly Border _clip = new() { Height = ClipHeight, CornerRadius = new CornerRadius(1) };

    public LevelMeter()
    {
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(ClipHeight + Gap) });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.ColumnDefinitions.Add(new ColumnDefinition());
        _root.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumnSpan(_clip, 2);
        _clip.VerticalAlignment = VerticalAlignment.Top;
        _clip.Tapped += (_, e) => { ClipResetCommand?.Execute(null); e.Handled = true; };
        ToolTipService.SetToolTip(_clip, "Clip – klicken zum Zurücksetzen · F9 oder CLIP unten rechts: alle im Studio");
        _root.Children.Add(_clip);
        Grid.SetRow(_left.Root, 1);
        Grid.SetRow(_right.Root, 1);
        Grid.SetColumn(_right.Root, 1);
        _root.Children.Add(_left.Root);
        _root.Children.Add(_right.Root);
        Content = _root;
        SizeChanged += (_, _) => Update();
        Loaded += (_, _) => { MeterClock.Tick -= OnMeterTick; MeterClock.Tick += OnMeterTick; RefreshTheme(); };
        Unloaded += (_, _) => MeterClock.Tick -= OnMeterTick;
        DataContextChanged += (_, e) => { _strip = e.NewValue as StripViewModel; Update(); };
        ActualThemeChanged += (_, _) => RefreshTheme();
    }

    public double LevelL { get => (double)GetValue(LevelLProperty); set => SetValue(LevelLProperty, value); }
    public double LevelR { get => (double)GetValue(LevelRProperty); set => SetValue(LevelRProperty, value); }
    public double PeakL { get => (double)GetValue(PeakLProperty); set => SetValue(PeakLProperty, value); }
    public double PeakR { get => (double)GetValue(PeakRProperty); set => SetValue(PeakRProperty, value); }
    public bool IsClipped { get => (bool)GetValue(IsClippedProperty); set => SetValue(IsClippedProperty, value); }
    public ICommand? ClipResetCommand { get => (ICommand?)GetValue(ClipResetCommandProperty); set => SetValue(ClipResetCommandProperty, value); }

    private StripViewModel? _strip;

    private void OnMeterTick()
    {
        if (_strip is not { HasAudio: true } s) return;
        var h = ActualHeight - ClipHeight - Gap;
        if (h <= 0) return;
        if (h != _barHeight) { Update(); return; }
        _left.Update(s.MeterFractionL, s.PeakHoldFractionL, h);
        _right.Update(s.MeterFractionR, s.PeakHoldFractionR, h);
    }

    private bool? _clipShown;
    private double _barHeight = -1;

    // Pegel ändern sich 30× pro Sekunde: nur Transformationen setzen (kein Layout, keine
    // Ressourcen-Lookups). Pinsel werden nur bei Größen- oder Themenwechsel neu gesetzt.
    private void Update()
    {
        var h = ActualHeight - ClipHeight - Gap;
        if (h <= 0) return;
        if (h != _barHeight || _clipShown != IsClipped)
        {
            var res = Application.Current.Resources;
            _clip.Background = (Brush)res[IsClipped ? "Gdl.MeterHigh" : "Gdl.MeterOff"];
            _clipShown = IsClipped;
            if (h != _barHeight)
            {
                _left.ApplyBrushes(h, res);
                _right.ApplyBrushes(h, res);
                _barHeight = h;
            }
        }
        if (_strip is { } s)
        {
            _left.Update(s.MeterFractionL, s.PeakHoldFractionL, h);
            _right.Update(s.MeterFractionR, s.PeakHoldFractionR, h);
        }
        else
        {
            _left.Update(LevelL, PeakL, h);
            _right.Update(LevelR, PeakR, h);
        }
    }

    /// <summary>Thema gewechselt: Pinsel neu holen.</summary>
    public void RefreshTheme() { _barHeight = -1; _clipShown = null; Update(); }

    private sealed class Bar
    {
        public readonly Grid Root = new();
        private readonly Rectangle _fill = new();
        private readonly ScaleTransform _maskScale = new() { ScaleY = 1 };
        private readonly Rectangle _mask = new();
        private readonly TranslateTransform _peakMove = new();
        private readonly Rectangle _peak = new() { Height = 2, VerticalAlignment = VerticalAlignment.Top };
        private readonly Rectangle _segments = new();
        private double _lastLevel = -1, _lastPeak = -1;

        public Bar()
        {
            _mask.RenderTransform = _maskScale;   // Ursprung oben: Maske schrumpft nach oben weg
            _peak.RenderTransform = _peakMove;
            Root.Children.Add(_fill);
            Root.Children.Add(_mask);
            Root.Children.Add(_segments);
            Root.Children.Add(_peak);
        }

        public void ApplyBrushes(double height, ResourceDictionary res)
        {
            _fill.Fill = (Brush)res["Gdl.MeterGradient"];
            _mask.Fill = (Brush)res["Gdl.MeterOff"];
            _peak.Fill = (Brush)res["Gdl.TextPrimary"];
            // LED-Raster: feine horizontale Fugen in Hintergrundfarbe.
            _segments.Fill = SegmentBrush(res, height);
            _lastLevel = _lastPeak = -1;
        }

        public void Update(double level, double peak, double height)
        {
            level = Math.Clamp(level, 0, 1);
            peak = Math.Clamp(peak, 0, 1);
            if (Math.Abs(level - _lastLevel) > 0.002)
            {
                _maskScale.ScaleY = 1 - level;
                _lastLevel = level;
            }
            if (Math.Abs(peak - _lastPeak) > 0.002)
            {
                _peak.Visibility = peak > 0.001 ? Visibility.Visible : Visibility.Collapsed;
                _peakMove.Y = Math.Max(0, (1 - peak) * height - 1);
                _lastPeak = peak;
            }
        }

        // Ein Verlauf mit harten Stopps pro Fuge, ohne SpreadMethod="Repeat": Repeat macht in
        // WinUI darüberliegende Elemente zufällig transparent (graue "Schatten" auf den Kanalzügen).
        // Zwischengespeichert pro Höhe und Farbe; neu berechnet nur bei Größen- oder Theme-Wechsel.
        private static readonly Dictionary<(int Height, Windows.UI.Color Color), Brush> Cache = [];

        private static Brush SegmentBrush(ResourceDictionary res, double height)
        {
            var bg = ((SolidColorBrush)res["Gdl.StripBody"]).Color;
            var key = ((int)Math.Round(height), bg);
            if (Cache.TryGetValue(key, out var cached)) return cached;
            if (Cache.Count > 64) Cache.Clear();
            var h = Math.Max(1, key.Item1);
            var b = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(0, 1),
                MappingMode = BrushMappingMode.RelativeToBoundingBox,
                SpreadMethod = GradientSpreadMethod.Pad,
            };
            var clear = Windows.UI.Color.FromArgb(0, bg.R, bg.G, bg.B);
            for (double y = 0; y + SegmentPitch <= h; y += SegmentPitch)
            {
                double gapStart = (y + SegmentPitch * 0.66) / h, gapEnd = (y + SegmentPitch) / h;
                b.GradientStops.Add(new GradientStop { Offset = y / h, Color = clear });
                b.GradientStops.Add(new GradientStop { Offset = gapStart, Color = clear });
                b.GradientStops.Add(new GradientStop { Offset = gapStart, Color = bg });
                b.GradientStops.Add(new GradientStop { Offset = gapEnd, Color = bg });
            }
            Cache[key] = b;
            return b;
        }
    }
}
