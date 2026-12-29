using System.ComponentModel;
using GdlStudio.App.Services;
using GdlStudio.Core.Settings;
using GdlStudio.Core.Soundboard;
using GdlStudio.Core.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.Core;

namespace GdlStudio.App.Views;

/// <summary>
/// Soundboard Pro: Raster aus Pads. Klick spielt, Rechtsklick bearbeitet, Datei auf ein Pad ziehen belegt es.
/// Fortschrittsbalken und Restzeit kommen aus dem Meter-Ereignis des Hosts.
/// </summary>
public sealed class SoundboardView : UserControl
{
    private readonly SoundboardViewModel _vm;
    private readonly Grid _grid = new() { RowSpacing = 8, ColumnSpacing = 8 };
    private readonly TextBlock _channel = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly Button _setup = new() { Content = "Kanal einrichten", Padding = new Thickness(12, 4, 12, 4) };
    private readonly Dictionary<Guid, PadTile> _tiles = [];

    /// <summary>Während ein Pad-Hotkey neu belegt wird, die globalen Hotkeys pausieren.</summary>
    public Action<bool>? SuspendHotkeys { get; set; }
    /// <summary>Fenster-Handle für den Dateidialog.</summary>
    public IntPtr OwnerHwnd { get; set; }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    public SoundboardView(SoundboardViewModel vm)
    {
        _vm = vm;
        var root = new Grid { RowSpacing = 12 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Kopf: Titel, Kanal, Knöpfe
        var head = new Grid { ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel { Spacing = 2 };
        title.Children.Add(new TextBlock { Text = "Soundboard", FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Res("Gdl.TextPrimary") });
        _channel.Foreground = Res("Gdl.TextSecondary");
        title.Children.Add(_channel);
        head.Children.Add(title);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        _setup.Click += (_, _) => { _vm.EnsureChannel(); Refresh(); };
        buttons.Children.Add(_setup);
        var stop = new Button { Padding = new Thickness(12, 4, 12, 4), Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xC8, 0x1E, 0x1E)) };
        stop.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new FontIcon { Glyph = "\uE71A", FontSize = 13 }, new TextBlock { Text = "Alles stoppen" } } };
        AutomationProperties.SetName(stop, "Alles stoppen");
        stop.Click += async (_, _) => await _vm.StopAllAsync();
        buttons.Children.Add(stop);
        var more = new Button { Content = "+ Reihe", Padding = new Thickness(10, 4, 10, 4) };
        ToolTipService.SetToolTip(more, "Weitere Pads hinzufügen (bis 64)");
        more.Click += (_, _) => _vm.AddRow();
        buttons.Children.Add(more);
        var cols = new ComboBox { MinWidth = 110 };
        for (int c = 2; c <= 8; c++) cols.Items.Add($"{c} Spalten");
        cols.SelectedIndex = _vm.Columns - 2;
        cols.SelectionChanged += (_, _) => { if (cols.SelectedIndex >= 0) _vm.SetColumns(cols.SelectedIndex + 2); };
        buttons.Children.Add(cols);
        Grid.SetColumn(buttons, 1);
        head.Children.Add(buttons);
        root.Children.Add(head);

        var scroll = new ScrollViewer { Content = _grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        _status.Foreground = Res("Gdl.Warning");
        var foot = new StackPanel { Spacing = 4 };
        foot.Children.Add(_status);
        foot.Children.Add(new TextBlock
        {
            Text = "Klick: abspielen · Rechtsklick: bearbeiten (Datei, Name, Farbe, Pegel, Modus, Hotkey) · Audiodatei auf ein Pad ziehen: belegen · Hotkeys wirken auch im Spiel und mit dem Stream Deck.",
            FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = Res("Gdl.TextSecondary"),
        });
        Grid.SetRow(foot, 2);
        root.Children.Add(foot);
        Content = root;

        _vm.PropertyChanged += OnVmChanged;
        _vm.Pads.CollectionChanged += (_, _) => BuildGrid();
        BuildGrid();
        Refresh();
        Unloaded += (_, _) => _vm.PropertyChanged -= OnVmChanged;
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SoundboardViewModel.Columns)) BuildGrid();
        Refresh();
    }

    private void Refresh()
    {
        _channel.Text = _vm.ChannelText;
        _setup.Visibility = _vm.HasChannel ? Visibility.Collapsed : Visibility.Visible;
        _status.Text = _vm.Status;
    }

    private void BuildGrid()
    {
        foreach (var t in _tiles.Values) t.Detach();
        _tiles.Clear();
        _grid.Children.Clear();
        _grid.ColumnDefinitions.Clear();
        _grid.RowDefinitions.Clear();
        var cols = _vm.Columns;
        for (int c = 0; c < cols; c++) _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var rows = (_vm.Pads.Count + cols - 1) / cols;
        for (int r = 0; r < rows; r++) _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(104) });
        foreach (var pad in _vm.Pads)
        {
            var tile = new PadTile(pad, this);
            Grid.SetColumn(tile.Root, pad.Index % cols);
            Grid.SetRow(tile.Root, pad.Index / cols);
            _grid.Children.Add(tile.Root);
            _tiles[pad.Id] = tile;
        }
    }

    // --- Pad-Kachel ----------------------------------------------------------------------

    private sealed class PadTile
    {
        public Border Root { get; }
        private readonly PadViewModel _pad;
        private readonly SoundboardView _owner;
        private readonly TextBlock _name = new() { FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _info = new() { FontSize = 11, Opacity = 0.8 };
        private readonly TextBlock _num = new() { FontSize = 11, Opacity = 0.6 };
        private readonly TextBlock _time = new() { FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
        private readonly Border _bar = new() { Height = 4, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2) };
        private readonly Grid _barTrack = new() { Height = 4, VerticalAlignment = VerticalAlignment.Bottom };
        private bool _styledPlaying;

        public PadTile(PadViewModel pad, SoundboardView owner)
        {
            _pad = pad;
            _owner = owner;
            var g = new Grid { Padding = new Thickness(12, 10, 12, 10) };
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var top = new Grid();
            top.Children.Add(_num);
            top.Children.Add(_time);
            g.Children.Add(top);
            Grid.SetRow(_name, 1);
            _name.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(_name);
            Grid.SetRow(_info, 2);
            g.Children.Add(_info);
            _barTrack.Children.Add(new Border { Background = new SolidColorBrush(Windows.UI.Color.FromArgb(40, 255, 255, 255)), CornerRadius = new CornerRadius(2) });
            _barTrack.Children.Add(_bar);
            _barTrack.Margin = new Thickness(0, 6, 0, 0);
            Grid.SetRow(_barTrack, 3);
            g.Children.Add(_barTrack);
            Root = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2), Child = g, AllowDrop = true };
            Root.PointerPressed += OnPressed;
            Root.PointerReleased += OnReleased;
            Root.PointerCaptureLost += (_, _) => _ = _owner._vm.ReleaseAsync(_pad.Id);
            Root.RightTapped += async (_, e) => { e.Handled = true; await _owner.EditAsync(_pad); };
            Root.DragOver += (_, e) =>
            {
                if (e.DataView.Contains(StandardDataFormats.StorageItems))
                {
                    e.AcceptedOperation = DataPackageOperation.Copy;
                    e.DragUIOverride.Caption = "Auf Pad legen";
                }
            };
            Root.Drop += async (_, e) =>
            {
                if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
                var items = await e.DataView.GetStorageItemsAsync();
                if (items.FirstOrDefault() is Windows.Storage.StorageFile f) await _owner._vm.AssignFileAsync(_pad.Id, f.Path);
                _owner.Refresh();
            };
            pad.PropertyChanged += OnPadChanged;
            Root.SizeChanged += (_, _) => UpdateBar();
            Restyle();
        }

        public void Detach() => _pad.PropertyChanged -= OnPadChanged;

        private void OnPadChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(PadViewModel.Progress) or nameof(PadViewModel.RemainingText)) { UpdateBar(); return; }
            Restyle();
        }

        private void OnPressed(object sender, PointerRoutedEventArgs e)
        {
            if (!e.GetCurrentPoint(Root).Properties.IsLeftButtonPressed) return;
            if (_pad.IsEmpty) { _ = _owner.EditAsync(_pad); return; }
            Root.CapturePointer(e.Pointer);
            _ = _owner._vm.PressAsync(_pad.Id);
            e.Handled = true;
        }

        private void OnReleased(object sender, PointerRoutedEventArgs e)
        {
            Root.ReleasePointerCaptures();
            _ = _owner._vm.ReleaseAsync(_pad.Id);
        }

        private static Windows.UI.Color Hex(string h)
        {
            try
            {
                return Windows.UI.Color.FromArgb(255, Convert.ToByte(h.Substring(1, 2), 16), Convert.ToByte(h.Substring(3, 2), 16), Convert.ToByte(h.Substring(5, 2), 16));
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException) { return Windows.UI.Color.FromArgb(255, 0x4A, 0x90, 0xFF); }
        }

        private void Restyle()
        {
            var c = Hex(_pad.ColorHex);
            var playing = _pad.IsPlaying;
            _styledPlaying = playing;
            Root.Background = _pad.IsEmpty
                ? (Brush)Application.Current.Resources["Gdl.Surface"]
                : new SolidColorBrush(Windows.UI.Color.FromArgb((byte)(playing ? 210 : 70), c.R, c.G, c.B));
            Root.BorderBrush = _pad.IsEmpty ? (Brush)Application.Current.Resources["Gdl.Border"] : new SolidColorBrush(c);
            var text = playing ? new SolidColorBrush(Microsoft.UI.Colors.Black) : (Brush)Application.Current.Resources["Gdl.TextPrimary"];
            _name.Foreground = _info.Foreground = _num.Foreground = _time.Foreground = text;
            _name.Text = _pad.IsEmpty ? "+ Datei" : _pad.Name;
            _name.Opacity = _pad.IsEmpty ? 0.5 : 1;
            _num.Text = _pad.NumberText + (_pad.HotkeyText.Length > 0 ? "  ·  " + _pad.HotkeyText : "");
            _info.Text = _pad.IsEmpty ? "" : _pad.ModeText + " · " + _pad.GainText;
            _bar.Background = playing ? new SolidColorBrush(Microsoft.UI.Colors.Black) : new SolidColorBrush(c);
            _barTrack.Visibility = _pad.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
            ToolTipService.SetToolTip(Root, _pad.ToolTip);
            AutomationProperties.SetName(Root, $"Pad {_pad.NumberText}: {_pad.Name}");
            UpdateBar();
        }

        private void UpdateBar()
        {
            _bar.Width = Math.Max(0, _barTrack.ActualWidth * _pad.Progress);
            _time.Text = _pad.RemainingText;
            if (_pad.IsPlaying != _styledPlaying) Restyle();
        }
    }

    // --- Pad bearbeiten ------------------------------------------------------------------

    private async Task EditAsync(PadViewModel pad)
    {
        var m = pad.Model;
        string path = m.Path, color = m.ColorHex, hotkey = m.Hotkey;
        var panel = new StackPanel { Spacing = 12, MinWidth = 460 };
        var name = new TextBox { Header = "Name", Text = m.Name, PlaceholderText = "Name auf dem Pad" };
        panel.Children.Add(name);

        var fileRow = new Grid { ColumnSpacing = 8 };
        fileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        fileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var fileText = new TextBox { Header = "Audiodatei (WAV, MP3, FLAC, M4A/AAC, WMA …)", Text = path, IsReadOnly = true, PlaceholderText = "keine Datei" };
        fileRow.Children.Add(fileText);
        var pick = new Button { Content = "Datei wählen …", VerticalAlignment = VerticalAlignment.Bottom };
        pick.Click += async (_, _) =>
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.MusicLibrary };
            foreach (var ext in SoundboardSettings.AudioExtensions) picker.FileTypeFilter.Add(ext);
            if (OwnerHwnd != IntPtr.Zero) WinRT.Interop.InitializeWithWindow.Initialize(picker, OwnerHwnd);
            try
            {
                var f = await picker.PickSingleFileAsync();
                if (f is null) return;
                path = f.Path;
                fileText.Text = path;
                if (name.Text.Trim().Length == 0) name.Text = Path.GetFileNameWithoutExtension(path);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
            {
                fileText.Text = "Dateiauswahl nicht möglich: " + ex.Message;
            }
        };
        Grid.SetColumn(pick, 1);
        fileRow.Children.Add(pick);
        panel.Children.Add(fileRow);

        var colors = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var swatches = new List<Border>();
        foreach (var hex in SoundboardSettings.Palette)
        {
            var c = hex;
            var sw = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(3),
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, Convert.ToByte(c.Substring(1, 2), 16), Convert.ToByte(c.Substring(3, 2), 16), Convert.ToByte(c.Substring(5, 2), 16))),
            };
            AutomationProperties.SetName(sw, "Farbe " + c);
            swatches.Add(sw);
            void Mark() { foreach (var s in swatches) s.BorderBrush = new SolidColorBrush(s == sw ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Transparent); }
            sw.Tapped += (_, _) => { color = c; Mark(); };
            if (c == color) sw.Loaded += (_, _) => Mark();
            colors.Children.Add(sw);
        }
        var colorBox = new StackPanel { Spacing = 4 };
        colorBox.Children.Add(new TextBlock { Text = "Farbe", FontSize = 12, Foreground = Res("Gdl.TextSecondary") });
        colorBox.Children.Add(colors);
        panel.Children.Add(colorBox);

        var gain = new Slider { Header = "Pegel (dB)", Minimum = -40, Maximum = 12, StepFrequency = 0.5, Value = m.GainDb };
        panel.Children.Add(gain);
        var mode = new ComboBox { Header = "Modus", HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var (_, t, hint) in PadModes.All) mode.Items.Add($"{t} – {hint}");
        mode.SelectedIndex = Math.Max(0, PadModes.All.ToList().FindIndex(x => x.Id == m.Mode));
        panel.Children.Add(mode);
        var exclusive = new ToggleSwitch { Header = "Exklusiv: beim Start alle anderen Pads stoppen", IsOn = m.Exclusive };
        panel.Children.Add(exclusive);

        var hk = new TextBox
        {
            Header = "Hotkey (Feld anklicken, Kombination drücken; Entf leert)", IsReadOnly = true, PlaceholderText = "– keiner –",
            Text = HotkeyCombo.TryParse(hotkey, out var cur) ? cur.Display : "",
        };
        hk.GotFocus += (_, _) => SuspendHotkeys?.Invoke(true);
        hk.LostFocus += (_, _) => SuspendHotkeys?.Invoke(false);
        hk.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var vk = (int)e.Key;
            if (HotkeyCombo.IsModifierKey(vk) || e.Key is VirtualKey.Menu or VirtualKey.Control or VirtualKey.Shift or VirtualKey.LeftWindows or VirtualKey.RightWindows) return;
            if (e.Key is VirtualKey.Tab) { e.Handled = false; return; }
            if (e.Key is VirtualKey.Back or VirtualKey.Delete) { hotkey = ""; hk.Text = ""; return; }
            static bool Down(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);
            var combo = new HotkeyCombo(Down(VirtualKey.Control), Down(VirtualKey.Menu), Down(VirtualKey.Shift), Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows), vk);
            if (!HotkeyCombo.TryParse(combo.ToString(), out var ok)) { hk.Text = ""; hk.PlaceholderText = "Bitte mit Strg, Alt, Umschalt oder Win (oder F13–F24, Ziffernblock)"; return; }
            hotkey = ok.ToString();
            hk.Text = ok.Display;
        };
        panel.Children.Add(hk);

        var dlg = new ContentDialog
        {
            Title = $"Pad {pad.NumberText} bearbeiten",
            Content = new ScrollViewer { Content = panel, MaxHeight = 620 },
            PrimaryButtonText = "Übernehmen", SecondaryButtonText = pad.IsEmpty ? "" : "Pad leeren", CloseButtonText = "Abbrechen",
            DefaultButton = ContentDialogButton.Primary, XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
        };
        var result = await dlg.ShowAsync();
        SuspendHotkeys?.Invoke(false);
        if (result == ContentDialogResult.Secondary) { await _vm.ClearAsync(pad.Id); Refresh(); return; }
        if (result != ContentDialogResult.Primary) return;
        var newMode = PadModes.All[Math.Max(0, mode.SelectedIndex)].Id;
        _vm.Update(pad.Id, p => p with
        {
            Name = name.Text.Trim(), Path = path, ColorHex = color, GainDb = Math.Round(gain.Value * 2) / 2,
            Mode = newMode, Exclusive = exclusive.IsOn, Hotkey = hotkey,
        });
        Refresh();
    }
}
