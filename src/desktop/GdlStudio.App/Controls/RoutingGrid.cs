using System.Collections.Specialized;
using System.ComponentModel;
using GdlStudio.Core.Audio;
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
/// Routing-Matrix als eine gezeichnete Fläche: passt sich jeder Fenstergröße an (Zellen werden
/// breiter/schmaler, Beschriftungen kippen bei Platzmangel senkrecht), keine Steuerelemente je Zelle –
/// dadurch öffnet das Fenster sofort. Klick = Route an/aus, Rechtsklick = Abgriff POST → PRE → PRE-DSP,
/// Mausrad auf aktiver Route = Pegel ±1 dB (Shift ±0,5 dB). Erst unterhalb einer Mindestgröße wird gescrollt.
/// </summary>
public sealed partial class RoutingGrid : ContentControl
{
    public static readonly DependencyProperty MatrixProperty = DependencyProperty.Register(
        nameof(Matrix), typeof(RoutingMatrixViewModel), typeof(RoutingGrid), new PropertyMetadata(null, (d, e) => ((RoutingGrid)d).OnMatrixChanged(e)));

    public RoutingMatrixViewModel? Matrix { get => (RoutingMatrixViewModel?)GetValue(MatrixProperty); set => SetValue(MatrixProperty, value); }

    private const double MinCellW = 22, MaxCellW = 96, MinCellH = 16, MaxCellH = 40, SectionGap = 10;
    private readonly ScrollViewer _scroll = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollMode = ScrollMode.Auto, VerticalScrollMode = ScrollMode.Auto, ZoomMode = ZoomMode.Disabled,
    };
    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Canvas _cells = new() { IsHitTestVisible = false };
    private readonly Rectangle _hoverRow = new() { IsHitTestVisible = false, Opacity = 0.18 };
    private readonly Rectangle _hoverCol = new() { IsHitTestVisible = false, Opacity = 0.18 };
    private readonly Rectangle _hoverCell = new() { IsHitTestVisible = false, StrokeThickness = 2, RadiusX = 3, RadiusY = 3 };
    private RoutingMatrixViewModel? _vm;
    private bool _redrawQueued;

    // Live-Signal: wo gerade Ton ankommt (Zeilen = Quellen, Spalten = Ziele, aktive Zellen leuchten mit dem Quellpegel)
    private readonly List<(Rectangle Bar, Guid Id, double MaxW)> _rowMeters = [];
    private readonly List<(Rectangle Bar, Guid Id, double MaxW)> _colMeters = [];
    private readonly List<(Rectangle Cell, Guid Source)> _liveCells = [];
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _liveTimer;

    // Geometrie des letzten Layouts
    private double _labelW, _headerH, _cellW, _cellH;
    private double[] _colX = [], _rowY = [];

    public static readonly Color PostColor = Color.FromArgb(255, 0x9C, 0xFF, 0x1E);   // kräftiges Grün
    public static readonly Color PreColor = Color.FromArgb(255, 0x2F, 0x9B, 0xFF);    // Blau
    public static readonly Color PreDspColor = Color.FromArgb(255, 0xB4, 0x5C, 0xFF); // Lila

    public RoutingGrid()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        _scroll.Content = _canvas;
        Content = _scroll;
        SizeChanged += (_, _) => QueueRedraw();
        Loaded += (_, _) =>
        {
            Attach(Matrix);
            QueueRedraw();
            if (_liveTimer is null)
            {
                _liveTimer = DispatcherQueue.CreateTimer();
                _liveTimer.Interval = TimeSpan.FromMilliseconds(60);
                _liveTimer.Tick += (_, _) => UpdateLive();
            }
            _liveTimer.Start();
        };
        Unloaded += (_, _) => { Attach(null); _liveTimer?.Stop(); };
        _canvas.PointerMoved += OnMoved;
        _canvas.PointerExited += (_, _) => { HideHover(); _vm?.SetHover(null); };
        _canvas.PointerPressed += OnPressed;
        _canvas.PointerWheelChanged += OnWheel;
    }

    private void OnMatrixChanged(DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded) Attach(e.NewValue as RoutingMatrixViewModel);
        QueueRedraw();
    }

    private void Attach(RoutingMatrixViewModel? vm)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmChanged;
            _vm.Rows.CollectionChanged -= OnRowsChanged;
        }
        _vm = vm;
        if (vm is not null)
        {
            vm.PropertyChanged += OnVmChanged;
            vm.Rows.CollectionChanged += OnRowsChanged;
        }
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RoutingMatrixViewModel.SummaryText)) DrawCells();
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueRedraw();

    /// <summary>Viele Änderungen (z. B. Neuaufbau) → nur einmal neu zeichnen.</summary>
    private void QueueRedraw()
    {
        if (_redrawQueued) return;
        _redrawQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => { _redrawQueued = false; Redraw(); });
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    private void Redraw()
    {
        _canvas.Children.Clear();
        _rowMeters.Clear();
        _colMeters.Clear();
        var vm = _vm ?? Matrix;
        if (vm is null || ActualWidth < 50 || ActualHeight < 50) return;
        var rows = vm.Rows;
        var cols = vm.Targets;
        if (rows.Count == 0 || cols.Count == 0) return;

        int colSections = cols.Count(c => c.Gap > 0);
        int rowSections = rows.Count(r => r.HasSection) - 1;
        _labelW = Math.Clamp(ActualWidth * 0.14, 110, 190);
        var availW = ActualWidth - _labelW - 18 - colSections * SectionGap;
        _cellW = Math.Clamp(availW / cols.Count, MinCellW, MaxCellW);
        var horizontalHeaders = _cellW >= 70;
        _headerH = horizontalHeaders ? 52 : Math.Clamp(cols.Max(c => c.Name.Length) * 6.2 + 22, 60, 130);
        var availH = ActualHeight - _headerH - 16 - Math.Max(0, rowSections) * SectionGap;
        _cellH = Math.Clamp(availH / rows.Count, MinCellH, MaxCellH);

        // Spalten- und Zeilenpositionen (mit Abstand zwischen den Bereichen)
        _colX = new double[cols.Count];
        double x = _labelW;
        for (int i = 0; i < cols.Count; i++)
        {
            if (cols[i].Gap > 0) x += SectionGap;
            _colX[i] = x;
            x += _cellW;
        }
        _rowY = new double[rows.Count];
        double y = _headerH;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].HasSection && i > 0) y += SectionGap;
            _rowY[i] = y;
            y += _cellH;
        }
        _canvas.Width = x + 8;
        _canvas.Height = y + 8;

        var border = Res("Gdl.Border");
        var text = Res("Gdl.TextPrimary");
        var muted = Res("Gdl.TextSecondary");
        var accent = Res("Gdl.Accent");
        var raised = Res("Gdl.SurfaceRaised");

        // Kopfzeile: Ziele
        string lastSection = "";
        for (int i = 0; i < cols.Count; i++)
        {
            var c = cols[i];
            var hdr = new Border
            {
                Width = _cellW - 2, Height = _headerH - 18, CornerRadius = new CornerRadius(3), Background = raised,
                BorderBrush = border, BorderThickness = new Thickness(1),
            };
            var colorBar = new Border { Height = 3, CornerRadius = new CornerRadius(1), Background = HexBrush(c.ColorHex), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(3, 3, 3, 0) };
            var g = new Grid();
            g.Children.Add(colorBar);
            var label = new TextBlock
            {
                Text = c.Name, FontSize = _cellW < 30 ? 10 : 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = text,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            if (horizontalHeaders)
            {
                label.TextWrapping = TextWrapping.WrapWholeWords;
                label.MaxLines = 2;
                label.Margin = new Thickness(5, 9, 4, 3);
                label.VerticalAlignment = VerticalAlignment.Bottom;
                g.Children.Add(label);
            }
            else
            {
                // senkrecht (von unten nach oben lesbar)
                label.Width = _headerH - 26;
                var holder = new Canvas { Width = _cellW - 2, Height = _headerH - 18 };
                label.RenderTransform = new RotateTransform { Angle = -90 };
                Canvas.SetLeft(label, (_cellW - 2) / 2 - 8);
                Canvas.SetTop(label, _headerH - 22);
                holder.Children.Add(label);
                g.Children.Add(holder);
            }
            hdr.Child = g;
            ToolTipService.SetToolTip(hdr, c.Name);
            Canvas.SetLeft(hdr, _colX[i] + 1);
            Canvas.SetTop(hdr, 16);
            _canvas.Children.Add(hdr);
            // Pegel am Ziel: kommt dort gerade Ton an?
            var colBar = new Rectangle { Height = 3, Width = 0, RadiusX = 1, RadiusY = 1, IsHitTestVisible = false, Fill = new SolidColorBrush(PostColor) };
            Canvas.SetLeft(colBar, _colX[i] + 3);
            Canvas.SetTop(colBar, _headerH - 6);
            _canvas.Children.Add(colBar);
            _colMeters.Add((colBar, c.Model.Id, _cellW - 6));
            if (c.SectionLabel.Length > 0 && c.SectionLabel != lastSection)
            {
                AddText(c.SectionLabel, _colX[i] + 2, 0, accent, 10, true);
                lastSection = c.SectionLabel;
            }
        }
        AddText("QUELLE ↓   ZIEL →", 4, _headerH - 18, muted, 10, true);

        // Zeilen: Quellen
        for (int r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            if (row.HasSection && r > 0)
                AddLine(4, _rowY[r] - SectionGap / 2, x, _rowY[r] - SectionGap / 2, border, 0.8);
            var lab = new Border
            {
                Width = _labelW - 8, Height = _cellH - 2, CornerRadius = new CornerRadius(3), Background = raised,
                BorderBrush = border, BorderThickness = new Thickness(1),
            };
            var lg = new Grid { ColumnSpacing = 5 };
            lg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            lg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            lg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            lg.Children.Add(new Border { CornerRadius = new CornerRadius(3, 0, 0, 3), Background = HexBrush(row.ColorHex) });
            var name = new TextBlock { Text = row.Name, FontSize = _cellH < 22 ? 10.5 : 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(name, 1);
            lg.Children.Add(name);
            var section = new TextBlock { Text = row.HasSection ? row.SectionLabel : "", FontSize = 8.5, Foreground = accent, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            Grid.SetColumn(section, 2);
            lg.Children.Add(section);
            lab.Child = lg;
            ToolTipService.SetToolTip(lab, row.Name);
            Canvas.SetLeft(lab, 4);
            Canvas.SetTop(lab, _rowY[r] + 1);
            _canvas.Children.Add(lab);
            // Pegel der Quelle (unten im Namensfeld)
            var rowBar = new Rectangle { Height = 2, Width = 0, IsHitTestVisible = false, Fill = new SolidColorBrush(PostColor) };
            Canvas.SetLeft(rowBar, 10);
            Canvas.SetTop(rowBar, _rowY[r] + _cellH - 4);
            _canvas.Children.Add(rowBar);
            _rowMeters.Add((rowBar, row.Source.Id, _labelW - 20));
        }

        // Raster
        var gridBrush = Res("Gdl.FaderTrack");
        for (int r = 0; r < rows.Count; r++)
            for (int i = 0; i < cols.Count; i++)
            {
                var cell = CellOf(r, i);
                var bg = new Rectangle
                {
                    Width = _cellW - 2, Height = _cellH - 2, RadiusX = 2, RadiusY = 2, IsHitTestVisible = false,
                    Fill = cell is { IsAllowedCell: true } ? gridBrush : Res("Gdl.Background"),
                    Stroke = border, StrokeThickness = 0.6, Opacity = cell is { IsAllowedCell: true } ? 1 : 0.35,
                };
                Canvas.SetLeft(bg, _colX[i] + 1);
                Canvas.SetTop(bg, _rowY[r] + 1);
                _canvas.Children.Add(bg);
            }

        _hoverRow.Fill = _hoverCol.Fill = accent;
        _hoverCell.Stroke = new SolidColorBrush(Microsoft.UI.Colors.White);
        _canvas.Children.Add(_hoverRow);
        _canvas.Children.Add(_hoverCol);
        _canvas.Children.Add(_cells);
        _canvas.Children.Add(_hoverCell);
        HideHover();
        DrawCells();

        RouteCellViewModel? CellOf(int r, int c) => r < rows.Count && c < rows[r].Cells.Count ? rows[r].Cells[c] : null;
    }

    /// <summary>Nur die aktiven Routen neu zeichnen (nach Klick, Pegel- oder Abgriffwechsel).</summary>
    private void DrawCells()
    {
        _cells.Children.Clear();
        _liveCells.Clear();
        var vm = _vm ?? Matrix;
        if (vm is null || _rowY.Length != vm.Rows.Count || _colX.Length != vm.Targets.Count) { QueueRedraw(); return; }
        foreach (var (row, r) in vm.Rows.Select((x, i) => (x, i)))
        {
            for (int i = 0; i < row.Cells.Count && i < _colX.Length; i++)
            {
                var cell = row.Cells[i];
                if (cell.Route is not { } route) continue;
                var color = route.Tap switch { Tap.PreFader => PreColor, Tap.PreDsp => PreDspColor, _ => PostColor };
                var rect = new Rectangle
                {
                    Width = _cellW - 4, Height = _cellH - 4, RadiusX = 3, RadiusY = 3,
                    Fill = new SolidColorBrush(Color.FromArgb(route.Enabled ? (byte)235 : (byte)70, color.R, color.G, color.B)),
                };
                Canvas.SetLeft(rect, _colX[i] + 2);
                Canvas.SetTop(rect, _rowY[r] + 2);
                _cells.Children.Add(rect);
                if (route.Enabled) _liveCells.Add((rect, row.Source.Id));
                if (_cellW >= 40 && _cellH >= 18)
                {
                    var label = _cellH >= 30 ? $"{cell.TapText}\n{cell.GainText}" : _cellW >= 64 ? $"{cell.TapText} {cell.GainText}" : cell.GainText;
                    var t = new TextBlock
                    {
                        Text = label, FontSize = 9.5, FontWeight = Microsoft.UI.Text.FontWeights.Bold, TextAlignment = TextAlignment.Center,
                        Foreground = new SolidColorBrush(Color.FromArgb(255, 0x10, 0x13, 0x0C)), Width = _cellW - 4, LineHeight = 11,
                    };
                    t.Measure(new Size(_cellW, _cellH));
                    Canvas.SetLeft(t, _colX[i] + 2);
                    Canvas.SetTop(t, _rowY[r] + (_cellH - t.DesiredSize.Height) / 2);
                    _cells.Children.Add(t);
                }
            }
        }
    }

    /// <summary>Live-Signal: Balken an Quellen und Zielen, aktive Routen leuchten mit dem Pegel der Quelle.</summary>
    private void UpdateLive()
    {
        var vm = _vm ?? Matrix;
        if (vm is null) return;
        var cache = new Dictionary<Guid, double>();
        double Level(Guid id) => cache.TryGetValue(id, out var v) ? v : cache[id] = vm.LevelOf(id);
        foreach (var (bar, id, maxW) in _rowMeters) bar.Width = Math.Max(0, maxW * Level(id));
        foreach (var (bar, id, maxW) in _colMeters) bar.Width = Math.Max(0, maxW * Level(id));
        foreach (var (cell, src) in _liveCells)
        {
            var l = Level(src);
            cell.Opacity = l > 0.05 ? 0.55 + 0.45 * Math.Min(1, l * 1.25) : 0.45;  // ohne Ton gedämpft, mit Ton hell
        }
    }

    private (int Row, int Col)? HitCell(Point p)
    {
        int col = -1, row = -1;
        for (int i = 0; i < _colX.Length; i++) if (p.X >= _colX[i] && p.X < _colX[i] + _cellW) { col = i; break; }
        for (int r = 0; r < _rowY.Length; r++) if (p.Y >= _rowY[r] && p.Y < _rowY[r] + _cellH) { row = r; break; }
        return row >= 0 && col >= 0 ? (row, col) : null;
    }

    private RouteCellViewModel? CellAt(Point p)
    {
        var vm = _vm ?? Matrix;
        if (vm is null || HitCell(p) is not { } h || h.Row >= vm.Rows.Count) return null;
        var cells = vm.Rows[h.Row].Cells;
        return h.Col < cells.Count ? cells[h.Col] : null;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(_canvas).Position;
        if (HitCell(p) is not { } h) { HideHover(); _vm?.SetHover(null); return; }
        _hoverRow.Visibility = _hoverCol.Visibility = _hoverCell.Visibility = Visibility.Visible;
        _hoverRow.Width = _colX[^1] + _cellW - 4; _hoverRow.Height = _cellH;
        Canvas.SetLeft(_hoverRow, 4); Canvas.SetTop(_hoverRow, _rowY[h.Row]);
        _hoverCol.Width = _cellW; _hoverCol.Height = _rowY[^1] + _cellH - 16;
        Canvas.SetLeft(_hoverCol, _colX[h.Col]); Canvas.SetTop(_hoverCol, 16);
        _hoverCell.Width = _cellW - 2; _hoverCell.Height = _cellH - 2;
        Canvas.SetLeft(_hoverCell, _colX[h.Col] + 1); Canvas.SetTop(_hoverCell, _rowY[h.Row] + 1);
        var cell = CellAt(p);
        cell?.Hover();
        ToolTipService.SetToolTip(_canvas, cell?.Tooltip);
    }

    private void HideHover() => _hoverRow.Visibility = _hoverCol.Visibility = _hoverCell.Visibility = Visibility.Collapsed;

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(_canvas);
        if (CellAt(pt.Position) is not { } cell) return;
        if (pt.Properties.IsRightButtonPressed)
        {
            if (cell.CycleTapCommand.CanExecute(null)) cell.CycleTapCommand.Execute(null);
        }
        else if (pt.Properties.IsLeftButtonPressed && cell.ToggleCommand.CanExecute(null))
        {
            cell.ToggleCommand.Execute(null);
        }
        cell.Hover();
        e.Handled = true;
    }

    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(_canvas);
        if (CellAt(pt.Position) is not { Route: { } route } cell || _vm is null) return;
        var step = (e.KeyModifiers & Windows.System.VirtualKeyModifiers.Shift) != 0 ? 0.5 : 1.0;
        var db = double.IsNegativeInfinity(route.GainDb) ? -60 : route.GainDb;
        _vm.SetRouteGain(route, FaderScale.ClampDb(db + Math.Sign(pt.Properties.MouseWheelDelta) * step));
        cell.Hover();
        e.Handled = true;
    }

    private void AddLine(double x1, double y1, double x2, double y2, Brush b, double opacity) =>
        _canvas.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = b, StrokeThickness = 1, Opacity = opacity, IsHitTestVisible = false });

    private void AddText(string s, double x, double y, Brush b, double size, bool bold)
    {
        var t = new TextBlock { Text = s, FontSize = size, Foreground = b, IsHitTestVisible = false, CharacterSpacing = 60 };
        if (bold) t.FontWeight = Microsoft.UI.Text.FontWeights.Bold;
        Canvas.SetLeft(t, x);
        Canvas.SetTop(t, y);
        _canvas.Children.Add(t);
    }

    private static SolidColorBrush HexBrush(string hex)
    {
        try
        {
            var h = hex.TrimStart('#');
            if (h.Length == 6) h = "FF" + h;
            var v = Convert.ToUInt32(h, 16);
            return new SolidColorBrush(Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v));
        }
        catch (FormatException) { return new SolidColorBrush(Microsoft.UI.Colors.Gray); }
    }
}
