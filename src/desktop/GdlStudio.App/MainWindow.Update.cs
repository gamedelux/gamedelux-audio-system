using System.Diagnostics;
using GdlStudio.App.Services;
using GdlStudio.App.Views;
using GdlStudio.Core.Update;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GdlStudio.App;

/// <summary>Eingebauter Updater: sucht signierte Updates, lädt und prüft sie und installiert mit einem Klick.</summary>
public sealed partial class MainWindow
{
    private readonly UpdateService _updates = new(UpdateService.EmbeddedKey());
    private DispatcherQueueTimer? _updateTimer;
    private UpdateCheck? _lastUpdate;
    private bool _updateBusy;

    private static string OwnBuild => UpdateManifest.BuildOf(typeof(MainWindow).Assembly);

    private void InitUpdates()
    {
        _updateTimer = DispatcherQueue.CreateTimer();
        _updateTimer.Interval = TimeSpan.FromSeconds(30);  // erst nach dem Start, dann alle 6 h
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(6);
            if (_settings.UpdateAutoCheck && _settings.UpdateSource.Length > 0) await CheckUpdatesAsync(quiet: true);
        };
        _updateTimer.Start();
    }

    private async Task<UpdateCheck> CheckUpdatesAsync(bool quiet)
    {
        var r = await _updates.CheckAsync(_settings.UpdateSource, OwnBuild);
        _lastUpdate = r;
        AppLog.Write($"Update-Suche: {r.Message}");
        if (r.Available) _mixer.ReportMessage(r.Message + " – Einstellungen ▸ Über GAS ▸ Installieren.");
        else if (!quiet) _mixer.ReportMessage(r.Message);
        return r;
    }

    /// <summary>Karte „Updates“ für Einstellungen ▸ Über GAS.</summary>
    private (UIElement Content, Action Apply) BuildUpdateSection()
    {
        var p = new StackPanel { Spacing = 10 };
        p.Children.Add(new TextBlock
        {
            Text = $"Installierter Stand: {UpdateManifest.BuildText(OwnBuild)}" + (_updates.HasKey ? "" : " · ohne Update-Schlüssel gebaut (Updates aus)"),
            FontSize = 12, Opacity = 0.85,
        });
        var srcRow = new Grid { ColumnSpacing = 8 };
        srcRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        srcRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var source = new TextBox { Header = "Update-Quelle (Ordner oder https-Adresse)", Text = _settings.UpdateSource, PlaceholderText = @"z. B. C:\Users\…\OneDrive\GAS-Updates oder https://…/gas-update.json" };
        srcRow.Children.Add(source);
        var pickDir = new Button { Content = "Ordner wählen …", VerticalAlignment = VerticalAlignment.Bottom };
        pickDir.Click += async (_, _) =>
        {
            var picker = new Windows.Storage.Pickers.FolderPicker();
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            try { if (await picker.PickSingleFolderAsync() is { } f) source.Text = f.Path; }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { }
        };
        Grid.SetColumn(pickDir, 1);
        srcRow.Children.Add(pickDir);
        p.Children.Add(srcRow);
        var auto = new ToggleSwitch { Header = "Automatisch suchen (beim Start und alle 6 Stunden)", IsOn = _settings.UpdateAutoCheck };
        p.Children.Add(auto);
        var status = new TextBlock { Text = _lastUpdate?.Message ?? "", TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var progress = new ProgressBar { Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var check = new Button { Content = "Jetzt suchen" };
        var install = new Button { Content = "Installieren (GAS startet dabei neu)", IsEnabled = _lastUpdate?.Available == true };
        if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var accent) && accent is Style st) install.Style = st;
        check.Click += async (_, _) =>
        {
            if (_updateBusy) return;
            _settings.UpdateSource = source.Text.Trim();
            status.Text = "Suche …";
            var r = await CheckUpdatesAsync(quiet: true);
            status.Text = r.Message;
            install.IsEnabled = r.Available;
        };
        install.Click += async (_, _) =>
        {
            if (_updateBusy || _lastUpdate?.Manifest is not { } m) return;
            if (_mixer.IsRecording) { status.Text = "Erst die Aufnahme beenden – das Update startet GAS neu."; return; }
            if (_lastConverting > 0) { status.Text = "Die Aufnahme wird noch umgewandelt – bitte kurz warten."; return; }
            _updateBusy = true;
            check.IsEnabled = install.IsEnabled = false;
            progress.Visibility = Visibility.Visible;
            try
            {
                status.Text = "Lade und prüfe das Update …";
                var file = await _updates.DownloadAsync(_settings.UpdateSource, m, new Progress<double>(v => progress.Value = v));
                status.Text = "Geprüft (Signatur, Größe, SHA-256). Windows fragt gleich nach Admin-Rechten …";
                var log = Path.Combine(Core.Settings.SettingsStore.DefaultDirectory, "update-install.log");
                AppLog.Write($"Update: starte {file} (Stand {m.Build})");
                Process.Start(new ProcessStartInfo(file, $"/SILENT /NORESTART /SUPPRESSMSGBOXES /RESTARTAPP=1 /LOG=\"{log}\"") { UseShellExecute = true });
                SaveSettings();
                ExitApp();  // das Setup beendet auch den Audio-Host und startet GAS danach neu
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                status.Text = "Abgebrochen (Admin-Abfrage nicht bestätigt).";
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or UnauthorizedAccessException or TaskCanceledException or System.ComponentModel.Win32Exception)
            {
                status.Text = "Update fehlgeschlagen: " + ex.Message;
                AppLog.Write("Update: " + ex);
            }
            finally
            {
                _updateBusy = false;
                check.IsEnabled = true;
                install.IsEnabled = _lastUpdate?.Available == true;
                progress.Visibility = Visibility.Collapsed;
            }
        };
        buttons.Children.Add(check);
        buttons.Children.Add(install);
        p.Children.Add(buttons);
        p.Children.Add(progress);
        p.Children.Add(status);
        var card = SettingsDialog.Card("Updates", p,
            "Nur Updates mit gültiger Signatur des Herausgebers werden installiert; Größe und SHA-256 werden vor dem Start geprüft. Veröffentlichen: release.cmd im Projektordner.");
        return (card, () =>
        {
            _settings.UpdateSource = source.Text.Trim();
            _settings.UpdateAutoCheck = auto.IsOn;
        });
    }
}
