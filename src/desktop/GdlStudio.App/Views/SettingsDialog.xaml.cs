using System.Diagnostics;
using GdlStudio.Core.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GdlStudio.App.Views;

/// <summary>Alle Einstellungen an einem Ort, links nach Bereichen gegliedert.</summary>
public sealed partial class SettingsDialog : ContentDialog
{
    /// <summary>Bereiche in der Reihenfolge der Navigation.</summary>
    public static readonly (string Id, string Glyph, string Title)[] Pages =
    [
        ("audio", "\uE7F5", "Audio"),
        ("recording", "\uE7C8", "Aufnahme"),
        ("live", "\uE765", "Live & Hotkeys"),
        ("obs", "\uE714", "OBS"),
        ("midi", "\uEC4F", "MIDI"),
        ("start", "\uE7E8", "Start & Fenster"),
        ("look", "\uE790", "Darstellung"),
        ("about", "\uE946", "Über GAS"),
    ];

    private readonly Dictionary<string, FrameworkElement> _pages;

    public SettingsDialog(SettingsViewModel viewModel, string page = "audio")
    {
        InitializeComponent();
        ViewModel = viewModel;
        DataContext = viewModel;
        _pages = new()
        {
            ["audio"] = PageAudio, ["recording"] = PageRecording, ["live"] = PageLive, ["obs"] = PageObs,
            ["midi"] = PageMidi, ["start"] = PageStart, ["look"] = PageLook, ["about"] = PageAbout,
        };
        var version = typeof(SettingsDialog).Assembly.GetName().Version?.ToString(3) ?? "";
        VersionLabel.Text = "GAS CONSOLE v" + version;
        AboutVersion.Text = "Version " + version;
        foreach (var (id, glyph, title) in Pages)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Padding = new Thickness(4, 6, 4, 6) };
            row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16 });
            row.Children.Add(new TextBlock { Text = title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
            Nav.Items.Add(new ListViewItem { Content = row, Tag = id });
        }
        Show(page);
    }

    public SettingsViewModel ViewModel { get; }

    /// <summary>Größe an das Hauptfenster anpassen (kleine Bildschirme, Fenster nicht maximiert).</summary>
    public void FitTo(double windowWidth, double windowHeight)
    {
        if (windowWidth > 0) Shell.Width = Math.Clamp(windowWidth - 96, 640, 1020);
        if (windowHeight > 0) Shell.Height = Math.Clamp(windowHeight - 190, 380, 640);
    }

    /// <summary>Fenster-Handle für den Ordnerdialog (WinUI 3 ohne Paket braucht es).</summary>
    public IntPtr OwnerHwnd { get; set; }

    /// <summary>Inhalt eines Bereichs, der im Code gebaut wird (Live, OBS, Start).</summary>
    public void SetPageContent(string page, UIElement content)
    {
        var host = page switch { "live" => LiveHost, "obs" => ObsHost, "midi" => MidiHost, "start" => StartHost, "update" => UpdateHost, _ => null };
        if (host is not null) host.Content = content;
    }

    public void Show(string page)
    {
        if (!_pages.ContainsKey(page)) page = "audio";
        foreach (var (id, el) in _pages) el.Visibility = id == page ? Visibility.Visible : Visibility.Collapsed;
        foreach (var item in Nav.Items.OfType<ListViewItem>())
            if ((string)item.Tag == page && !ReferenceEquals(Nav.SelectedItem, item)) Nav.SelectedItem = item;
        Scroller.ChangeView(null, 0, null, true);
    }

    private void OnNavChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Nav.SelectedItem is ListViewItem { Tag: string id }) Show(id);
    }

    /// <summary>Karte im Stil der Einstellungen (für die im Code gebauten Bereiche).</summary>
    public static Border Card(string title, UIElement body, string? hint = null)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            Text = title, FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["Gdl.TextPrimary"],
        });
        if (hint is not null)
            panel.Children.Add(new TextBlock { Text = hint, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.Resources["Gdl.TextSecondary"] });
        panel.Children.Add(body);
        return new Border
        {
            Background = (Brush)Application.Current.Resources["Gdl.SurfaceRaised"],
            BorderBrush = (Brush)Application.Current.Resources["Gdl.Border"],
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(18, 16, 18, 18),
            Child = panel,
        };
    }

    private async void OnPickRecordingFolder(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.VideosLibrary };
        picker.FileTypeFilter.Add("*");
        if (OwnerHwnd != IntPtr.Zero) WinRT.Interop.InitializeWithWindow.Initialize(picker, OwnerHwnd);
        try
        {
            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null) ViewModel.RecordingFolder = folder.Path;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            ViewModel.DeviceStatus = "Ordnerauswahl nicht möglich: " + ex.Message;
        }
    }

    private void OnOpenDataFolder(object sender, RoutedEventArgs e)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GDL Audio Studio");
        try
        {
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ViewModel.DeviceStatus = "Ordner nicht verfügbar: " + ex.Message;
        }
    }
}
