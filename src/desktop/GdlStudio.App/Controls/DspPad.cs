using System.ComponentModel;
using GdlStudio.Core.Audio;
using GdlStudio.Core.Session;
using GdlStudio.Core.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace GdlStudio.App.Controls;

/// <summary>
/// DSP-Editor im Feld unter den Tasten EQ/COMP/GATE/DUCK (klein im Kanal, groß im Flyout).
/// EQ: farbige Punkte frei ziehen (X = Frequenz, Y = Gain), Mausrad = Güte (Q), Rechtsklick = Band an/aus.
/// COMP/GATE/DUCK: Punkt ziehen (X = Schwelle, Y = Ratio/Range/Absenkung).
/// Doppelklick auf einen EQ-Punkt setzt das Band zurück, Doppelklick ins Feld den ganzen Bereich.
/// VOX: Punkt ziehen (X = Tonhöhe −12..+12 Halbtöne, Y = Effektanteil), Mausrad = Tonhöhe.
/// Ziehen bei ausgeschaltetem Bereich schaltet ihn ein. Klick auf „‹ XY“ führt zum XY-Pad zurück.
/// Klein im Kanal: Klick auf die untere Zeile schaltet bei DUCK das Tempo, bei VOX den Effekt weiter.
/// </summary>
public sealed partial class DspPad : ContentControl
{
    public static readonly DependencyProperty StripProperty = DependencyProperty.Register(
        nameof(Strip), typeof(StripViewModel), typeof(DspPad), new PropertyMetadata(null, (d, e) => ((DspPad)d).OnStripChanged(e)));
    public static readonly DependencyProperty IsLargeProperty = DependencyProperty.Register(
        nameof(IsLarge), typeof(bool), typeof(DspPad), new PropertyMetadata(false, (d, _) => ((DspPad)d).Redraw()));

    public StripViewModel? Strip { get => (StripViewModel?)GetValue(StripProperty); set => SetValue(StripProperty, value); }

    public static readonly DependencyProperty FixedViewProperty = DependencyProperty.Register(
        nameof(FixedView), typeof(object), typeof(DspPad), new PropertyMetadata(null, (d, _) => ((DspPad)d).Redraw()));
    /// <summary>Fester Bereich (Fat Channel, großer Editor); null = folgt der Auswahl im Kanal.</summary>
    public object? FixedView { get => GetValue(FixedViewProperty); set => SetValue(FixedViewProperty, value); }
    public bool IsLarge { get => (bool)GetValue(IsLargeProperty); set => SetValue(IsLargeProperty, value); }

    public event EventHandler? GestureCompleted;

    /// <summary>Farben der EQ-Bänder (kräftig, gut unterscheidbar).</summary>
    public static readonly Color[] BandColors =
    [
        Color.FromArgb(255, 0x2F, 0x80, 0xFF),  // HPF blau
        Color.FromArgb(255, 0x22, 0xC5, 0x5E),  // Low-Shelf grün
        Color.FromArgb(255, 0xEF, 0x44, 0x44),  // Bell rot
        Color.FromArgb(255, 0xA8, 0x55, 0xF7),  // Bell lila
        Color.FromArgb(255, 0xEA, 0xB3, 0x08),  // Bell gelb
        Color.FromArgb(255, 0xF9, 0x73, 0x16),  // High-Shelf orange
        Color.FromArgb(255, 0x06, 0xB6, 0xD4),
        Color.FromArgb(255, 0xEC, 0x48, 0x99),
    ];

    private static readonly SolidColorBrush GrBrush = new(Color.FromArgb(255, 0xFF, 0x8A, 0x1F));
    private const double FMin = 20, FMax = 20000, EqRange = 18, DynMin = -60, DuckMin = -80;
    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Rectangle _grBar = new() { IsHitTestVisible = false };
    private readonly TextBlock _grText = new() { FontSize = 8, IsHitTestVisible = false };
    private StripViewModel? _subscribed;
    private int _dragBand = -1;          // EQ: gezogenes Band
    private bool _dragHandle;            // Dynamics: Punkt gezogen
    private Point _dragStart;
    private double _startA, _startB;     // Startwerte (z. B. Schwelle/Ratio)
    private long _lastPress;             // für die Doppelklick-Erkennung
    private Point _lastPos;

    public DspPad()
    {
        IsTabStop = true;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _canvas;
        SizeChanged += (_, _) => Redraw();
        Loaded += (_, _) => { Subscribe(Strip); Redraw(); };
        Unloaded += (_, _) => Subscribe(null);
        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += (_, e) => { ReleasePointerCapture(e.Pointer); EndDrag(); e.Handled = true; };
        PointerCaptureLost += (_, _) => EndDrag();
        PointerWheelChanged += OnWheel;
        DoubleTapped += OnDoubleTapped;
        RightTapped += OnRightTapped;
    }

    private void OnStripChanged(DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded) Subscribe(e.NewValue as StripViewModel);
        Redraw();
    }

    private void Subscribe(StripViewModel? s)
    {
        if (_subscribed is not null) _subscribed.PropertyChanged -= OnStripPropertyChanged;
        _subscribed = s;
        if (s is not null) s.PropertyChanged += OnStripPropertyChanged;
    }

    private void OnStripPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(StripViewModel.CompGrDb) or nameof(StripViewModel.LimGrDb): UpdateReduction(); break;
            case nameof(StripViewModel.DspRevision) or nameof(StripViewModel.DspView) or "" or null: Redraw(); break;
        }
    }

    private DspView View => FixedView is DspView v ? v : Strip?.DspView ?? DspView.Xy;
    private DspKind Kind => (DspKind)Math.Max(0, (int)View - 1);
    private double XyW => IsLarge ? 34 : 20;
    private double ResetX => IsLarge ? 44 : 25;
    private double ResetW => IsLarge ? 100 : 12;
    private StripModel? Model => Strip?.Model;
    private double Pad => IsLarge ? 26 : 10;
    private double Top => IsLarge ? 22 : 13;
    private Rect Plot => new(Pad, Top, Math.Max(1, ActualWidth - Pad - (IsLarge ? 22 : 8)), Math.Max(1, ActualHeight - Top - (IsLarge ? 22 : 9)));
    private double HandleR => IsLarge ? 10 : 4.5;

    // --- Koordinaten ---------------------------------------------------------------------

    private double FreqToX(double f) { var p = Plot; return p.X + Math.Log(Math.Clamp(f, FMin, FMax) / FMin) / Math.Log(FMax / FMin) * p.Width; }
    private double XToFreq(double x) { var p = Plot; return FMin * Math.Pow(FMax / FMin, Math.Clamp((x - p.X) / p.Width, 0, 1)); }
    private double GainToY(double g) { var p = Plot; return p.Y + (EqRange - Math.Clamp(g, -EqRange, EqRange)) / (2 * EqRange) * p.Height; }
    private double YToGain(double y) { var p = Plot; return EqRange - Math.Clamp((y - p.Y) / p.Height, 0, 1) * 2 * EqRange; }
    private double DbToX(double db, double min) { var p = Plot; return p.X + (Math.Clamp(db, min, 0) - min) / -min * p.Width; }
    private double XToDb(double x, double min) { var p = Plot; return min + Math.Clamp((x - p.X) / p.Width, 0, 1) * -min; }
    private double DbToY(double db, double min) { var p = Plot; return p.Y + (0 - Math.Clamp(db, min, 0)) / -min * p.Height; }
    private double YToDb(double y, double min) { var p = Plot; return -Math.Clamp((y - p.Y) / p.Height, 0, 1) * -min; }

    // --- Zeichnen -------------------------------------------------------------------------

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];
    private static SolidColorBrush B(Color c, double a = 1) => new(Color.FromArgb((byte)(255 * a), c.R, c.G, c.B));

    private void Redraw()
    {
        _canvas.Children.Clear();
        if (ActualWidth <= 4 || ActualHeight <= 4 || Model is null || View == DspView.Xy) return;
        var m = Model;
        var plot = Plot;
        var line = Res("Gdl.Border");
        var muted = Res("Gdl.TextSecondary");
        var on = Strip?.IsDspOn(Kind) ?? false;

        _canvas.Children.Add(new Rectangle { Width = ActualWidth, Height = ActualHeight, RadiusX = 3, RadiusY = 3, Fill = Res("Gdl.FaderTrack"), Stroke = on ? Res("Gdl.Accent") : line, StrokeThickness = 1 });

        // Raster
        if (View == DspView.Eq)
        {
            foreach (var f in new[] { 50.0, 100, 200, 500, 1000, 2000, 5000, 10000 })
                AddLine(FreqToX(f), plot.Y, FreqToX(f), plot.Bottom, line, 0.5);
            foreach (var g in new[] { -12.0, -6, 6, 12 }) AddLine(plot.X, GainToY(g), plot.Right, GainToY(g), line, 0.5);
            AddLine(plot.X, GainToY(0), plot.Right, GainToY(0), muted, 0.7);
            if (IsLarge)
            {
                foreach (var (f, lbl) in new[] { (100.0, "100"), (1000.0, "1k"), (10000.0, "10k") }) AddText(lbl, FreqToX(f) - 6, plot.Bottom + 4, muted, 9);
                foreach (var g in new[] { 12.0, 0, -12 }) AddText((g > 0 ? "+" : "") + g.ToString("0"), 4, GainToY(g) - 6, muted, 9);
            }
        }
        else
        {
            for (int i = 1; i < 4; i++)
            {
                AddLine(plot.X + plot.Width * i / 4, plot.Y, plot.X + plot.Width * i / 4, plot.Bottom, line, 0.5);
                AddLine(plot.X, plot.Y + plot.Height * i / 4, plot.Right, plot.Y + plot.Height * i / 4, line, 0.5);
            }
        }

        var accent = (SolidColorBrush)Res("Gdl.Accent");
        var curveBrush = on ? (Brush)accent : muted;
        switch (View)
        {
            case DspView.Eq: DrawEq(m, curveBrush, on); break;
            case DspView.Comp: DrawComp(m, curveBrush); break;
            case DspView.Gate: DrawGate(m, curveBrush); break;
            case DspView.Duck: DrawDuck(m, curveBrush, muted); break;
            case DspView.Limit: DrawLimit(m, curveBrush); break;
            case DspView.Vox: DrawVox(m, curveBrush, muted); break;
        }

        // Kopfzeile: „‹ XY“ (zurück), Bereich, Status
        var title = View switch { DspView.Eq => "EQ", DspView.Comp => "COMP", DspView.Gate => "GATE", DspView.Duck => "DUCK", DspView.Vox => "VOX", _ => "LIMIT" };
        if (FixedView is null)
        {
            // „‹ XY“ als kleine Taste (zurück zum XY-Feld)
            _canvas.Children.Add(new Rectangle { Width = XyW, Height = Top - 2, RadiusX = 2, RadiusY = 2, Stroke = line, StrokeThickness = 1, Fill = Res("Gdl.ButtonDark") }.At(1, 1));
            AddText("‹XY", 3, IsLarge ? 2 : 1.5, Res("Gdl.TextPrimary"), IsLarge ? 11 : 7.5, true);
        }
        // Zurücksetzen mit einem Klick (zusätzlich zum Doppelklick ins Feld)
        AddText(IsLarge ? "↺ Zurücksetzen" : "↺", ResetX, IsLarge ? 1 : 0, Res("Gdl.TextPrimary"), IsLarge ? 11 : 9.5, true);
        var t = AddText(title, 0, 1, on ? accent : muted, IsLarge ? 11 : 8, true);
        t.Measure(new Size(200, 40));
        Canvas.SetLeft(t, (ActualWidth - t.DesiredSize.Width) / 2);
        var st = AddText(on ? "AN" : "AUS", 0, 1, on ? accent : muted, IsLarge ? 11 : 8, true);
        st.Measure(new Size(200, 40));
        Canvas.SetLeft(st, ActualWidth - st.DesiredSize.Width - (IsLarge ? 6 : 14));
        if (!IsLarge)
        {
            var info = AddText(InfoText(m), 0, 0, muted, 7.5);
            info.Measure(new Size(400, 40));
            Canvas.SetLeft(info, Math.Max(2, (ActualWidth - info.DesiredSize.Width) / 2));
            Canvas.SetTop(info, ActualHeight - 10);
        }

        // Gain-Reduction-Balken rechts (nicht beim EQ)
        if (View is not (DspView.Eq or DspView.Vox))
        {
            _canvas.Children.Add(_grBar);
            _canvas.Children.Add(_grText);
            UpdateReduction();
        }
    }

    private string InfoText(StripModel m)
    {
        var d = m.Dynamics;
        return View switch
        {
            DspView.Eq => "Punkte ziehen · Rad = Q",
            DspView.Comp => $"{d.ThresholdDb:0} dB · {d.Ratio:0.#}:1",
            DspView.Gate => $"{d.GateThresholdDb:0} dB · −{d.GateRangeDb:0}",
            DspView.Limit => $"Grenze {d.LimiterCeilingDb:0} dB",
            DspView.Vox => d.VoxPresetName != "Normal" ? $"{d.VoxPresetName} · {d.VoxPitch:+0;-0;0} HT ▸" : "Effekt wählen ▸",
            _ => $"{d.DuckAmountDb:0} dB · {d.DuckTempoName} ▸",
        };
    }

    private void UpdateReduction()
    {
        if (Strip is null || View is DspView.Xy or DspView.Eq || !_canvas.Children.Contains(_grBar)) return;
        var gr = View switch { DspView.Comp => Strip.CompGrDb, DspView.Gate => Strip.GateGrDb, DspView.Limit => Strip.LimGrDb, _ => Strip.DuckGrDb };
        var plot = Plot;
        var w = IsLarge ? 8 : 3;
        var h = Math.Clamp(gr / 24.0, 0, 1) * plot.Height;
        _grBar.Width = w;
        _grBar.Height = h;
        _grBar.Fill ??= GrBrush;  // einmal; im Meter-Takt keine neuen Pinsel
        Canvas.SetLeft(_grBar, ActualWidth - w - 2);
        Canvas.SetTop(_grBar, plot.Y);
        var txt = IsLarge && gr >= 0.1 ? $"−{gr:0.0}" : "";
        if (_grText.Text != txt) _grText.Text = txt;
        _grText.Foreground ??= Res("Gdl.TextSecondary");
        Canvas.SetLeft(_grText, ActualWidth - 30);
        Canvas.SetTop(_grText, plot.Bottom + 4);
    }

    private void DrawEq(StripModel m, Brush curve, bool on)
    {
        var plot = Plot;
        var bands = m.Eq;
        var pts = new PointCollection();
        var fill = new PointCollection { new Point(plot.X, GainToY(0)) };
        int n = IsLarge ? 160 : 60;
        for (int i = 0; i < n; i++)
        {
            var x = plot.X + plot.Width * i / (n - 1);
            var db = EqMath.ResponseDb(bands, XToFreq(x));
            var p = new Point(x, GainToY(db));
            pts.Add(p);
            fill.Add(p);
        }
        fill.Add(new Point(plot.Right, GainToY(0)));
        var accentColor = ((SolidColorBrush)Res("Gdl.Accent")).Color;
        _canvas.Children.Add(new Polygon { Points = fill, Fill = B(on ? accentColor : Color.FromArgb(255, 128, 128, 128), 0.15), IsHitTestVisible = false });
        _canvas.Children.Add(new Polyline { Points = pts, Stroke = curve, StrokeThickness = IsLarge ? 2 : 1.4, IsHitTestVisible = false });

        for (int i = 0; i < bands.Count; i++)
        {
            var b = bands[i];
            var (hx, hy) = HandlePos(b);
            var c = BandColors[i % BandColors.Length];
            var r = HandleR;
            var dot = new Ellipse
            {
                Width = 2 * r, Height = 2 * r, IsHitTestVisible = false,
                Fill = B(c, b.Enabled ? (IsLarge ? 0.85 : 1) : 0.25),
                Stroke = b.Enabled ? new SolidColorBrush(Microsoft.UI.Colors.White) : B(c, 0.8),
                StrokeThickness = b.Enabled ? (IsLarge ? 1.5 : 0.8) : 1,
            };
            Canvas.SetLeft(dot, hx - r);
            Canvas.SetTop(dot, hy - r);
            _canvas.Children.Add(dot);
            if (IsLarge)
            {
                var label = b.Type switch { EqBandType.HighPass => "HPF", EqBandType.LowPass => "LPF", EqBandType.LowShelf => "LS", EqBandType.HighShelf => "HS", _ => (i - 1).ToString() };
                var t = AddText(label, 0, 0, new SolidColorBrush(Microsoft.UI.Colors.White), 9, true);
                t.Measure(new Size(60, 30));
                Canvas.SetLeft(t, hx - t.DesiredSize.Width / 2);
                Canvas.SetTop(t, hy - t.DesiredSize.Height / 2);
            }
        }
    }

    private (double X, double Y) HandlePos(EqBand b) =>
        (FreqToX(b.FrequencyHz), b.Type is EqBandType.HighPass or EqBandType.LowPass ? GainToY(0) : GainToY(b.GainDb));

    private void DrawComp(StripModel m, Brush curve)
    {
        var d = m.Dynamics;
        var pts = new PointCollection();
        for (int i = 0; i <= 60; i++)
        {
            var inDb = DynMin + i;
            var outDb = DynamicsMath.CompressorOutputDb(inDb, d.ThresholdDb, d.Ratio, d.KneeDb, d.MakeupDb);
            pts.Add(new Point(DbToX(inDb, DynMin), DbToY(outDb, DynMin)));
        }
        AddLine(DbToX(DynMin, DynMin), DbToY(DynMin, DynMin), DbToX(0, DynMin), DbToY(0, DynMin), Res("Gdl.TextSecondary"), 0.35);
        _canvas.Children.Add(new Polyline { Points = pts, Stroke = curve, StrokeThickness = IsLarge ? 2 : 1.4, IsHitTestVisible = false });
        var hy = DynamicsMath.CompressorOutputDb(d.ThresholdDb, d.ThresholdDb, d.Ratio, d.KneeDb, d.MakeupDb);
        AddHandle(DbToX(d.ThresholdDb, DynMin), DbToY(hy, DynMin), Color.FromArgb(255, 0x22, 0xC5, 0x5E));
        if (IsLarge) AddText($"Schwelle {d.ThresholdDb:0.0} dB   Ratio {d.Ratio:0.0}:1   Make-up {d.MakeupDb:+0.0;-0.0} dB", Pad, ActualHeight - 18, Res("Gdl.TextSecondary"), 10);
    }

    private void DrawGate(StripModel m, Brush curve)
    {
        var d = m.Dynamics;
        var pts = new PointCollection();
        for (int i = 0; i <= 60; i++)
        {
            var inDb = DynMin + i;
            var outDb = DynamicsMath.GateOutputDb(inDb, d.GateThresholdDb, d.GateRangeDb);
            pts.Add(new Point(DbToX(inDb, DynMin), DbToY(outDb, DynMin)));
        }
        _canvas.Children.Add(new Polyline { Points = pts, Stroke = curve, StrokeThickness = IsLarge ? 2 : 1.4, IsHitTestVisible = false });
        AddLine(DbToX(d.GateThresholdDb, DynMin), Plot.Y, DbToX(d.GateThresholdDb, DynMin), Plot.Bottom, curve, 0.4);
        AddHandle(DbToX(d.GateThresholdDb, DynMin), DbToY(Math.Max(DynMin, -d.GateRangeDb * (-DynMin) / 90.0), DynMin), Color.FromArgb(255, 0x22, 0xC5, 0x5E));
        if (IsLarge) AddText($"Schwelle {d.GateThresholdDb:0.0} dB   Range {d.GateRangeDb:0} dB   Hold {d.GateHoldMs:0} ms", Pad, ActualHeight - 18, Res("Gdl.TextSecondary"), 10);
    }

    private void DrawDuck(StripModel m, Brush curve, Brush muted)
    {
        var d = m.Dynamics;
        var plot = Plot;
        var tx = DbToX(d.DuckThresholdDb, DuckMin);
        var ay = DbToY(d.DuckAmountDb, -60);
        // Kennlinie: unter der Schwelle 0 dB, darüber die Absenkung
        var pts = new PointCollection { new(plot.X, DbToY(0, -60)), new(tx, DbToY(0, -60)), new(tx, ay), new(plot.Right, ay) };
        _canvas.Children.Add(new Polyline { Points = pts, Stroke = curve, StrokeThickness = IsLarge ? 2 : 1.4, IsHitTestVisible = false });
        AddHandle(tx, ay, Color.FromArgb(255, 0xEA, 0xB3, 0x08));
        if (IsLarge) AddText($"Quelle {Strip?.DuckSourceName}   Schwelle {d.DuckThresholdDb:0} dB   Absenkung {d.DuckAmountDb:0} dB", Pad, ActualHeight - 18, muted, 10);
    }

    private void DrawLimit(StripModel m, Brush curve)
    {
        var d = m.Dynamics;
        var pts = new PointCollection();
        for (int i = 0; i <= 60; i++)
        {
            var inDb = DynMin + i;
            pts.Add(new Point(DbToX(inDb, DynMin), DbToY(Math.Min(inDb, d.LimiterCeilingDb), DynMin)));
        }
        _canvas.Children.Add(new Polyline { Points = pts, Stroke = curve, StrokeThickness = IsLarge ? 2 : 1.4, IsHitTestVisible = false });
        AddLine(Plot.X, DbToY(d.LimiterCeilingDb, DynMin), Plot.Right, DbToY(d.LimiterCeilingDb, DynMin), new SolidColorBrush(Color.FromArgb(255, 0xFF, 0xD0, 0x00)), 0.7);
        AddHandle(DbToX(d.LimiterCeilingDb, DynMin), DbToY(d.LimiterCeilingDb, DynMin), Color.FromArgb(255, 0xFF, 0xD0, 0x00));
        if (IsLarge) AddText($"Grenze {d.LimiterCeilingDb:0} dB   Release {d.LimiterReleaseMs:0} ms   (Spitzen darüber werden sofort abgefangen)", Pad, ActualHeight - 18, Res("Gdl.TextSecondary"), 10);
    }

    // VOX: X = Tonhöhe (−12..+12 Halbtöne), Y = Effektanteil (oben 100 %)
    private const double PitchRange = 12;
    private double PitchToX(double p) { var r = Plot; return r.X + (Math.Clamp(p, -PitchRange, PitchRange) + PitchRange) / (2 * PitchRange) * r.Width; }
    private double XToPitch(double x) { var r = Plot; return -PitchRange + Math.Clamp((x - r.X) / r.Width, 0, 1) * 2 * PitchRange; }
    private double MixToY(double v) { var r = Plot; return r.Bottom - Math.Clamp(v, 0, 1) * r.Height; }
    private double YToMix(double y) { var r = Plot; return Math.Clamp((r.Bottom - y) / r.Height, 0, 1); }

    private void DrawVox(StripModel m, Brush curve, Brush muted)
    {
        var d = m.Dynamics;
        var plot = Plot;
        AddLine(PitchToX(0), plot.Y, PitchToX(0), plot.Bottom, muted, 0.8);
        var hx = PitchToX(d.VoxPitch);
        var hy = MixToY(d.VoxMix);
        // Welle: Tonhöhe = Dichte, Roboter = Zacken, Funk = flach
        var pts = new PointCollection();
        var cycles = 2.5 * Math.Pow(2, d.VoxPitch / 12.0);
        var amp = (plot.Bottom - hy) * 0.45 + 2;
        var mid = plot.Y + plot.Height / 2;
        int n = IsLarge ? 200 : 70;
        for (int i = 0; i < n; i++)
        {
            var t = (double)i / (n - 1);
            var v = Math.Sin(2 * Math.PI * cycles * t);
            if (d.VoxRobotHz > 0) v *= 1 - d.VoxRobotMix + d.VoxRobotMix * Math.Sign(Math.Sin(2 * Math.PI * (4 + d.VoxRobotHz / 25) * t));
            if (d.VoxRadio) v = Math.Clamp(v * 1.6, -0.7, 0.7);
            if (d.VoxDrive > 0) v = Math.Tanh(v * (1 + d.VoxDrive * 4)) / Math.Tanh(1 + d.VoxDrive * 4);
            pts.Add(new Point(plot.X + t * plot.Width, mid - v * Math.Min(amp, plot.Height / 2)));
        }
        _canvas.Children.Add(new Polyline { Points = pts, Stroke = curve, StrokeThickness = IsLarge ? 1.6 : 1, Opacity = 0.75, IsHitTestVisible = false });
        AddLine(plot.X, hy, plot.Right, hy, curve, 0.35);
        AddHandle(hx, hy, Color.FromArgb(255, 0xA8, 0x55, 0xF7));
        if (IsLarge)
        {
            foreach (var (p, lbl) in new[] { (-12.0, "−12"), (-6.0, "−6"), (0.0, "0"), (6.0, "+6"), (12.0, "+12") }) AddText(lbl, PitchToX(p) - 8, plot.Bottom + 4, muted, 9);
            AddText($"{d.VoxPresetName}   Tonhöhe {d.VoxPitch:+0.0;-0.0;0} Halbtöne   Effekt {d.VoxMix * 100:0} %", Pad + 60, ActualHeight - 18, muted, 10);
        }
    }

    private void AddHandle(double x, double y, Color c)
    {
        var r = HandleR;
        var e = new Ellipse { Width = 2 * r, Height = 2 * r, Fill = B(c), Stroke = new SolidColorBrush(Microsoft.UI.Colors.White), StrokeThickness = IsLarge ? 1.5 : 0.8, IsHitTestVisible = false };
        Canvas.SetLeft(e, x - r);
        Canvas.SetTop(e, y - r);
        _canvas.Children.Add(e);
    }

    private void AddLine(double x1, double y1, double x2, double y2, Brush b, double opacity) =>
        _canvas.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = b, StrokeThickness = 1, Opacity = opacity, IsHitTestVisible = false });

    private TextBlock AddText(string text, double x, double y, Brush b, double size, bool bold = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, Foreground = b, IsHitTestVisible = false, CharacterSpacing = 40 };
        if (bold) t.FontWeight = Microsoft.UI.Text.FontWeights.Bold;
        Canvas.SetLeft(t, x);
        Canvas.SetTop(t, y);
        _canvas.Children.Add(t);
        return t;
    }

    // --- Bedienung ------------------------------------------------------------------------

    private int HitBand(Point p)
    {
        if (Model is null) return -1;
        int best = -1;
        double bestD = (HandleR + (IsLarge ? 6 : 5)) * (HandleR + (IsLarge ? 6 : 5));
        for (int i = 0; i < Model.Eq.Count; i++)
        {
            var (x, y) = HandlePos(Model.Eq[i]);
            var d = (x - p.X) * (x - p.X) + (y - p.Y) * (y - p.Y);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (Strip is null || Model is null) return;
        Focus(FocusState.Pointer);
        var p = e.GetCurrentPoint(this);
        if (!p.Properties.IsLeftButtonPressed) return;
        var pos = p.Position;
        e.Handled = true;
        // Eigene Doppelklick-Erkennung: beim Ziehen ist der Zeiger gefangen, dann kommt DoubleTapped nicht zuverlässig an.
        var now = Environment.TickCount64;
        var isDouble = now - _lastPress < 450 && Math.Abs(pos.X - _lastPos.X) < 6 && Math.Abs(pos.Y - _lastPos.Y) < 6;
        _lastPress = isDouble ? 0 : now;
        _lastPos = pos;
        if (isDouble && pos.Y >= Top + 3)
        {
            ResetAt(pos);
            return;
        }
        if (pos.Y < Top && pos.X >= ResetX - 2 && pos.X < ResetX + ResetW)  // „↺“
        {
            Strip.ResetDsp(Kind);
            GestureCompleted?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (FixedView is null && pos.Y < Top + 3 && pos.X < ResetX - 2) { Strip.DspView = DspView.Xy; return; }  // „‹ XY“
        if (!IsLarge && pos.Y > ActualHeight - 12 && View is (DspView.Duck or DspView.Vox))  // untere Zeile: weiterschalten
        {
            if (View == DspView.Duck) Strip.NextDuckTempo(); else Strip.NextVoxPreset();
            GestureCompleted?.Invoke(this, EventArgs.Empty);
            return;
        }
        _dragStart = pos;
        var d = Model.Dynamics;
        switch (View)
        {
            case DspView.Eq:
                _dragBand = HitBand(pos);
                if (_dragBand < 0) return;
                break;
            case DspView.Comp: _startA = d.ThresholdDb; _startB = d.Ratio; _dragHandle = true; break;
            case DspView.Gate: _startA = d.GateThresholdDb; _startB = d.GateRangeDb; _dragHandle = true; break;
            case DspView.Duck: _dragHandle = true; break;
            case DspView.Limit: _dragHandle = true; break;
            case DspView.Vox: _dragHandle = true; break;
        }
        CapturePointer(e.Pointer);
        Apply(pos);
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragBand < 0 && !_dragHandle) return;
        Apply(e.GetCurrentPoint(this).Position);
        e.Handled = true;
    }

    private void Apply(Point pos)
    {
        var s = Strip;
        if (s is null) return;
        var fine = InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down) ? 0.2 : 1.0;
        var dx = (pos.X - _dragStart.X) * fine;
        var dy = (pos.Y - _dragStart.Y) * fine;
        switch (View)
        {
            case DspView.Eq when _dragBand >= 0:
            {
                var i = _dragBand;
                var f = Math.Round(XToFreq(pos.X));
                var g = Math.Round(YToGain(pos.Y) * 2) / 2;  // 0,5-dB-Raster
                s.ChangeDsp("EQ", m =>
                {
                    m.EqEnabled = true;
                    var b = m.Eq[i];
                    m.Eq[i] = b.Type is EqBandType.HighPass or EqBandType.LowPass
                        ? b with { FrequencyHz = f, Enabled = true }
                        : b with { FrequencyHz = f, GainDb = g, Enabled = true };
                }, ("eq", s.Id, i));
                break;
            }
            case DspView.Comp:
            {
                var thr = Math.Round(Math.Clamp(_startA + dx / Plot.Width * 60, -60, 0), 1);
                var ratio = Math.Round(Math.Clamp(_startB * Math.Exp(dy / 45.0), 1, 30), 1);
                s.ChangeDsp("Kompressor", m => { m.Dynamics.CompressorEnabled = true; m.Dynamics.ThresholdDb = thr; m.Dynamics.Ratio = ratio; }, ("comp", s.Id));
                break;
            }
            case DspView.Gate:
            {
                var thr = Math.Round(Math.Clamp(_startA + dx / Plot.Width * 60, -90, 0), 1);
                var range = Math.Round(Math.Clamp(_startB + dy / Plot.Height * 90, 0, 90));
                s.ChangeDsp("Gate", m => { m.Dynamics.GateEnabled = true; m.Dynamics.GateThresholdDb = thr; m.Dynamics.GateRangeDb = range; }, ("gate", s.Id));
                break;
            }
            case DspView.Duck:
            {
                var thr = Math.Round(XToDb(pos.X, DuckMin));
                var amt = Math.Round(YToDb(pos.Y, -60));
                s.ChangeDsp("Ducking", m => { m.Dynamics.DuckEnabled = true; m.Dynamics.DuckThresholdDb = thr; m.Dynamics.DuckAmountDb = amt; }, ("duck", s.Id));
                break;
            }
            case DspView.Limit:
                // Punkt frei ziehen: senkrecht (oder waagerecht) = Grenze
                s.SetLimiter(Math.Round(YToDb(pos.Y, DynMin)));
                break;
            case DspView.Vox:
            {
                var pitch = fine < 1 ? Math.Round(XToPitch(pos.X), 1) : Math.Round(XToPitch(pos.X));
                var mix = Math.Round(YToMix(pos.Y), 2);
                s.ChangeDsp("Stimme", m => { m.Dynamics.VoxEnabled = true; m.Dynamics.VoxPitch = pitch; m.Dynamics.VoxMix = mix; }, ("vox", s.Id));
                break;
            }
        }
    }

    private void EndDrag()
    {
        if (_dragBand < 0 && !_dragHandle) return;
        _dragBand = -1;
        _dragHandle = false;
        GestureCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        if (Strip is not { } s || Model is null) return;
        var p = e.GetCurrentPoint(this);
        var steps = p.Properties.MouseWheelDelta / 120.0;
        switch (View)
        {
            case DspView.Eq:
            {
                var i = HitBand(p.Position);
                if (i < 0) return;
                s.ChangeDsp("EQ-Güte", m => m.Eq[i] = m.Eq[i] with { Q = Math.Round(Math.Clamp(m.Eq[i].Q * Math.Pow(1.15, steps), 0.1, 18), 2) }, ("eqq", s.Id, i));
                break;
            }
            case DspView.Comp:
                s.ChangeDsp("Make-up", m => m.Dynamics.MakeupDb = Math.Clamp(Math.Round(m.Dynamics.MakeupDb + steps * 0.5, 1), -12, 24), ("makeup", s.Id));
                break;
            case DspView.Gate:
                s.ChangeDsp("Gate-Release", m => m.Dynamics.GateReleaseMs = Math.Clamp(Math.Round(m.Dynamics.GateReleaseMs * Math.Pow(1.15, steps)), 5, 5000), ("gaterel", s.Id));
                break;
            case DspView.Limit:
                s.ChangeDsp("Limiter-Release", m => m.Dynamics.LimiterReleaseMs = Math.Clamp(Math.Round(m.Dynamics.LimiterReleaseMs * Math.Pow(1.15, steps)), 5, 2000), ("limrel", s.Id));
                break;
            case DspView.Duck:
                s.ChangeDsp("Ducking-Release", m => m.Dynamics.DuckReleaseMs = Math.Clamp(Math.Round(m.Dynamics.DuckReleaseMs * Math.Pow(1.15, steps)), 10, 5000), ("duckrel", s.Id));
                break;
            case DspView.Vox:
                s.ChangeDsp("Tonhöhe", m => { m.Dynamics.VoxEnabled = true; m.Dynamics.VoxPitch = Math.Clamp(Math.Round(m.Dynamics.VoxPitch + Math.Sign(steps)), -12, 12); }, ("voxpitch", s.Id));
                break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        // wird in OnPressed erkannt (auch während des Ziehens); hier nur noch als Handled markieren
        e.Handled = true;
    }

    private void ResetAt(Point pos)
    {
        if (Strip is not { } s || Model is null) return;
        _dragBand = -1;
        _dragHandle = false;
        if (View == DspView.Eq && HitBand(pos) is var i and >= 0)
        {
            var def = EqMath.DefaultBands();
            s.ChangeDsp("EQ-Band zurückgesetzt", m => m.Eq[i] = i < def.Count ? def[i] with { Enabled = m.Eq[i].Enabled } : m.Eq[i] with { GainDb = 0 });
        }
        else
        {
            s.ResetDsp(Kind);
        }
        GestureCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void OnRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (Strip is not { } s || View != DspView.Eq) return;
        var i = HitBand(e.GetPosition(this));
        if (i < 0) return;
        s.ChangeDsp("EQ-Band an/aus", m => m.Eq[i] = m.Eq[i] with { Enabled = !m.Eq[i].Enabled });
        GestureCompleted?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }
}

internal static class CanvasExt
{
    public static T At<T>(this T e, double x, double y) where T : UIElement
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        return e;
    }
}
