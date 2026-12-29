using System.ComponentModel;
using GdlStudio.Core.Session;
using GdlStudio.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace GdlStudio.App.Controls;

/// <summary>
/// Zeitverlauf des Duckings zum Ziehen: wie schnell es runtergeht (Attack), wie lange es nach dem
/// letzten Wort unten bleibt (Hold) und wie langsam es wieder hochblendet (Release).
/// Die drei Punkte sind waagerecht ziehbar, Doppelklick setzt das Tempo auf „Mittel“.
/// </summary>
public sealed partial class DuckTimingPad : ContentControl
{
    private readonly StripViewModel _vm;
    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private int _drag = -1;          // 0 = Attack, 1 = Hold, 2 = Release
    private double _scaleMs;         // während des Ziehens fest, damit die Punkte nicht springen
    private const double SpeechMs = 600;  // dargestellte Sprechdauer (nur Grafik)

    public event EventHandler? GestureCompleted;

    public DuckTimingPad(StripViewModel vm)
    {
        _vm = vm;
        Height = 150;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _canvas;
        SizeChanged += (_, _) => Redraw();
        Loaded += (_, _) => { _vm.PropertyChanged += OnVm; Redraw(); };
        Unloaded += (_, _) => _vm.PropertyChanged -= OnVm;
        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += (_, e) => { ReleasePointerCapture(e.Pointer); End(); };
        PointerCaptureLost += (_, _) => End();
        DoubleTapped += (_, e) => { _vm.SetDuckTempo(DuckTempo.All[1]); GestureCompleted?.Invoke(this, EventArgs.Empty); e.Handled = true; };
        ToolTipService.SetToolTip(this, "Punkte waagerecht ziehen: runter (Attack), halten (Hold), zurück (Release). Doppelklick = Mittel.");
    }

    private void OnVm(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StripViewModel.DspRevision) or "" or null) Redraw();
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];
    private const double L = 34, R = 12, T = 22, B = 22;

    private double TotalMs()
    {
        var d = _vm.Model.Dynamics;
        return Math.Max(2500, (d.DuckAttackMs + SpeechMs + d.DuckHoldMs + d.DuckReleaseMs) * 1.2);
    }

    private double Scale => _drag >= 0 ? _scaleMs : TotalMs();
    private double MsToPx(double ms) => ms / Scale * Math.Max(1, ActualWidth - L - R);

    /// <summary>X-Positionen: Beginn Sprechen, Ende Attack, Ende Sprechen, Ende Hold, Ende Release.</summary>
    private double[] Xs()
    {
        var d = _vm.Model.Dynamics;
        var x0 = L + MsToPx(Scale * 0.06);
        var xa = x0 + MsToPx(d.DuckAttackMs);
        var xs = x0 + MsToPx(Math.Max(SpeechMs, d.DuckAttackMs));
        var xh = xs + MsToPx(d.DuckHoldMs);
        var xr = xh + MsToPx(d.DuckReleaseMs);
        return [x0, xa, xs, xh, xr];
    }

    private void Redraw()
    {
        _canvas.Children.Clear();
        if (ActualWidth < 40) return;
        var d = _vm.Model.Dynamics;
        var on = d.DuckEnabled;
        var accent = Res("Gdl.Accent");
        var muted = Res("Gdl.TextSecondary");
        var line = Res("Gdl.Border");
        _canvas.Children.Add(new Rectangle { Width = ActualWidth, Height = ActualHeight, RadiusX = 3, RadiusY = 3, Fill = Res("Gdl.FaderTrack"), Stroke = on ? accent : line, StrokeThickness = 1 });
        var top = T + 4;
        var bottom = ActualHeight - B - 4;
        var x = Xs();
        // Sprechen (Quelle aktiv) als Balken
        var speech = new Rectangle { Width = x[2] - x[0], Height = 6, Fill = new SolidColorBrush(Color.FromArgb(150, 0xFF, 0x4F, 0x4F)) };
        Canvas.SetLeft(speech, x[0]); Canvas.SetTop(speech, 6);
        _canvas.Children.Add(speech);
        Text($"{_vm.DuckSourceName} spricht", x[0], 13, muted, 9);
        // Pegelverlauf des gedämpften Kanals
        var pts = new PointCollection
        {
            new(L, top), new(x[0], top), new(x[1], bottom), new(x[2], bottom), new(x[3], bottom), new(x[4], top), new(ActualWidth - R, top),
        };
        _canvas.Children.Add(new Polyline { Points = pts, Stroke = on ? accent : muted, StrokeThickness = 2 });
        Text("0 dB", 4, top - 7, muted, 9);
        Text($"{d.DuckAmountDb:0}", 4, bottom - 7, muted, 9);
        // Ziehpunkte
        Handle(x[1], bottom, Color.FromArgb(255, 0xEF, 0x44, 0x44));
        Handle(x[3], bottom, Color.FromArgb(255, 0xEA, 0xB3, 0x08));
        Handle(x[4], top, Color.FromArgb(255, 0x22, 0xC5, 0x5E));
        // Beschriftung
        var y = ActualHeight - B + 3;
        Text($"runter {d.DuckAttackMs:0} ms", Math.Max(L, x[0] - 4), y, muted, 10);
        Text($"hält {d.DuckHoldMs:0} ms", x[2] + 4, y, muted, 10);
        Text($"zurück {d.DuckReleaseMs:0} ms", Math.Min(ActualWidth - 110, x[3] + (x[4] - x[3]) / 2 - 30), y, muted, 10);
        Text($"Tempo: {d.DuckTempoName}", ActualWidth - 110, 4, Res("Gdl.TextPrimary"), 11, true);
    }

    private void Handle(double cx, double cy, Color c)
    {
        var e = new Ellipse { Width = 16, Height = 16, Fill = new SolidColorBrush(c), Stroke = new SolidColorBrush(Microsoft.UI.Colors.White), StrokeThickness = 1.5, IsHitTestVisible = false };
        Canvas.SetLeft(e, cx - 8); Canvas.SetTop(e, cy - 8);
        _canvas.Children.Add(e);
    }

    private void Text(string t, double x, double y, Brush b, double size, bool bold = false)
    {
        var tb = new TextBlock { Text = t, FontSize = size, Foreground = b, IsHitTestVisible = false };
        if (bold) tb.FontWeight = Microsoft.UI.Text.FontWeights.Bold;
        Canvas.SetLeft(tb, x); Canvas.SetTop(tb, y);
        _canvas.Children.Add(tb);
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(this);
        if (!p.Properties.IsLeftButtonPressed) return;
        var x = Xs();
        var cand = new[] { x[1], x[3], x[4] };
        var best = -1;
        var bestD = 18.0;
        for (int i = 0; i < 3; i++)
        {
            var dd = Math.Abs(cand[i] - p.Position.X);
            if (dd < bestD) { bestD = dd; best = i; }
        }
        if (best < 0) return;
        _scaleMs = TotalMs();
        _drag = best;
        CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_drag < 0) return;
        var px = e.GetCurrentPoint(this).Position.X;
        var x = Xs();
        var msPerPx = Scale / Math.Max(1, ActualWidth - L - R);
        switch (_drag)
        {
            case 0:
            {
                var v = Math.Round(Math.Clamp((px - x[0]) * msPerPx, 1, 1000));
                _vm.ChangeDsp("Ducking-Attack", m => { m.Dynamics.DuckEnabled = true; m.Dynamics.DuckAttackMs = v; }, ("duckatt", _vm.Id));
                break;
            }
            case 1:
            {
                var v = Math.Clamp(Math.Round((px - x[2]) * msPerPx / 10) * 10, 0, 3000);
                _vm.ChangeDsp("Ducking-Hold", m => { m.Dynamics.DuckEnabled = true; m.Dynamics.DuckHoldMs = v; }, ("duckhold", _vm.Id));
                break;
            }
            case 2:
            {
                var v = Math.Round(Math.Clamp((px - x[3]) * msPerPx / 10, 1, 500)) * 10;
                _vm.ChangeDsp("Ducking-Release", m => { m.Dynamics.DuckEnabled = true; m.Dynamics.DuckReleaseMs = v; }, ("duckrel", _vm.Id));
                break;
            }
        }
        e.Handled = true;
    }

    private void End()
    {
        if (_drag < 0) return;
        _drag = -1;
        Redraw();
        GestureCompleted?.Invoke(this, EventArgs.Empty);
    }
}
