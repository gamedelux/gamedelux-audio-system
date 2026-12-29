using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using GdlStudio.App.Services;
using GdlStudio.Core.ViewModels;

namespace GdlStudio.App.Controls;

/// <summary>
/// Waagerechtes LED-Meter für die Ausgangskarten im Control Room (Recording, VOD …): grün → gelb → rot,
/// feine Segmentfugen wie im Entwurf. Level: 0..1 auf der -60..+6-dBFS-Skala (wie <see cref="LevelMeter"/>).
/// </summary>
public sealed partial class HMeter : ContentControl
{
    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(double), typeof(HMeter), new PropertyMetadata(0.0, (d, _) => ((HMeter)d).Update()));

    private const double SegmentPitch = 4;
    private readonly Grid _root = new();
    private readonly Rectangle _fill = new();
    private readonly Rectangle _mask = new() { HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Canvas _gaps = new();

    /// <summary>Holt den Pegel im Meter-Takt selbst aus dem Kanal (DataContext): false = links, true = rechts.</summary>
    public static readonly DependencyProperty RightChannelProperty = DependencyProperty.Register(
        nameof(RightChannel), typeof(bool), typeof(HMeter), new PropertyMetadata(false));
    public bool RightChannel { get => (bool)GetValue(RightChannelProperty); set => SetValue(RightChannelProperty, value); }

    /// <summary>true: Pegel aus dem Kanal (DataContext) im Meter-Takt statt über die Level-Eigenschaft.</summary>
    public static readonly DependencyProperty FollowStripProperty = DependencyProperty.Register(
        nameof(FollowStrip), typeof(bool), typeof(HMeter), new PropertyMetadata(false));
    public bool FollowStrip { get => (bool)GetValue(FollowStripProperty); set => SetValue(FollowStripProperty, value); }

    private double _shown = -1;

    public HMeter()
    {
        IsTabStop = false;
        Height = 7;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        _root.Children.Add(_fill);
        _root.Children.Add(_mask);
        _root.Children.Add(_gaps);
        Content = _root;
        SizeChanged += (_, _) => Rebuild();
        Loaded += (_, _) =>
        {
            _follow = FollowStrip;
            _right = RightChannel;
            MeterClock.Tick -= OnMeterTick;
            MeterClock.Tick += OnMeterTick;
            Rebuild();
        };
        Unloaded += (_, _) => MeterClock.Tick -= OnMeterTick;
        DataContextChanged += (_, e) => { _strip = e.NewValue as StripViewModel; _shown = -1; Update(); };
        ActualThemeChanged += (_, _) => Rebuild();
    }

    public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }

    private void Rebuild()
    {
        if (ActualWidth <= 0) return;
        var res = Application.Current.Resources;
        Windows.UI.Color C(string key) => ((SolidColorBrush)res[key]).Color;
        _fill.Fill = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 0),
            GradientStops =
            {
                new GradientStop { Color = C("Gdl.MeterLow"), Offset = 0 },
                new GradientStop { Color = C("Gdl.MeterLow"), Offset = 0.70 },
                new GradientStop { Color = C("Gdl.MeterMid"), Offset = 0.86 },
                new GradientStop { Color = C("Gdl.MeterHigh"), Offset = 1 },
            },
        };
        _mask.Fill = (Brush)res["Gdl.MeterOff"];
        _shown = -1;
        _gaps.Children.Clear();
        var gap = (Brush)res["Gdl.StripBody"];
        for (double x = SegmentPitch - 1; x < ActualWidth; x += SegmentPitch)
        {
            var r = new Rectangle { Width = 1, Height = ActualHeight, Fill = gap };
            Canvas.SetLeft(r, x);
            _gaps.Children.Add(r);
        }
        Update();
    }

    private StripViewModel? _strip;
    private bool _follow, _right;

    private void OnMeterTick()
    {
        if (_follow && _strip is not null) Update();
    }

    private double CurrentLevel() => _follow && _strip is { } s
        ? (_right ? s.MeterFractionR : s.MeterFractionL)
        : Level;

    private void Update()
    {
        if (ActualWidth <= 0) return;
        var level = Math.Clamp(CurrentLevel(), 0, 1);
        if (Math.Abs(level - _shown) < 0.003) return;
        _shown = level;
        _mask.Width = Math.Max(0, (1 - level) * ActualWidth);
    }
}
