using GdlStudio.App.Services;
using GdlStudio.App.Views;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GdlStudio.App;

/// <summary>Infobereich (unten rechts) und „Mit Windows starten“: X legt GAS weg, der Ton läuft weiter.</summary>
public sealed partial class MainWindow
{
    private TrayIcon? _tray;
    private bool _exitRequested;

    private static string IconPath => Path.Combine(AppContext.BaseDirectory, "Assets", "gas.ico");

    private void InitTray()
    {
        try { if (File.Exists(IconPath)) AppWindow.SetIcon(IconPath); }
        catch (Exception ex) when (ex is ArgumentException or IOException or System.Runtime.InteropServices.COMException) { AppLog.Write("Symbol: " + ex.Message); }

        _tray = new TrayIcon(IconPath);
        _tray.OpenRequested += ShowFromTray;
        _tray.ExitRequested += ExitApp;
        _tray.CoughToggleRequested += () => _mixer.ToggleCough();
        _tray.IsCoughLatched = () => _mixer.CoughLatched;
        _tray.Show();

        AppWindow.Closing += (_, e) =>
        {
            if (_exitRequested || !_settings.CloseToTray) return;
            e.Cancel = true;
            HideToTray(quiet: false);
        };

        // Autostart-Eintrag an die Einstellung angleichen (zeigt immer auf die laufende GAS-Datei).
        try
        {
            if (_settings.StartWithWindows || WindowsAutostart.IsEnabled()) WindowsAutostart.Set(_settings.StartWithWindows);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            AppLog.Write("Autostart: " + ex.Message);
        }
    }

    private void DisposeTray()
    {
        _tray?.Dispose();
        _tray = null;
    }

    /// <summary>Fenster weg, GAS läuft im Infobereich weiter.</summary>
    public void HideToTray(bool quiet)
    {
        _tray?.Show();
        AppWindow.Hide();
        AppLog.Write("In den Infobereich gelegt");
        if (!quiet && !_settings.TrayHintShown)
        {
            _tray?.Notify("GAS läuft weiter", "Klick auf das Symbol unten rechts öffnet GAS wieder. Beenden über Rechtsklick ▸ GAS beenden.");
            _settings.TrayHintShown = true;
            SaveSettings();
        }
    }

    /// <summary>Aus dem Infobereich (oder von einem zweiten Start) wieder nach vorn holen.</summary>
    public void ShowFromTray()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
    }

    /// <summary>Wirklich beenden (Menü im Infobereich, Skripte über das Exit-Signal).</summary>
    public void ExitApp()
    {
        _exitRequested = true;
        Close();
    }

    // --- Einstellungen: Start & Fenster ---------------------------------------------------------

    /// <summary>Bereich „Start &amp; Fenster“ der Einstellungen: Autostart und Infobereich.</summary>
    private (UIElement Content, Action Apply) BuildStartSection()
    {
        var withWindows = new ToggleSwitch
        {
            Header = "Mit Windows starten",
            IsOn = _settings.StartWithWindows,
            OnContent = "an – GAS startet beim Anmelden still im Infobereich unten rechts",
            OffContent = "aus",
        };
        var toTray = new ToggleSwitch
        {
            Header = "Schließen (X) legt GAS in den Infobereich",
            IsOn = _settings.CloseToTray,
            OnContent = "an – Fenster verschwindet, Ton und Routing laufen weiter",
            OffContent = "aus – X beendet GAS",
        };
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(withWindows);
        panel.Children.Add(toTray);
        var card = SettingsDialog.Card("Windows und Infobereich", panel,
            "Wieder öffnen: Klick auf das GAS-Symbol unten rechts neben der Uhr (ggf. unter dem Pfeil ^). Ganz beenden: Rechtsklick auf das Symbol ▸ GAS beenden.");
        return (card, () => ApplyStart(withWindows.IsOn, toTray.IsOn));
    }

    private void ApplyStart(bool withWindowsOn, bool toTrayOn)
    {
        var changed = _settings.StartWithWindows != withWindowsOn;
        _settings.StartWithWindows = withWindowsOn;
        _settings.CloseToTray = toTrayOn;
        if (!changed) return;
        try
        {
            WindowsAutostart.Set(withWindowsOn);
            // Alte Autostart-Verknüpfung des Setups entfernen, sonst startet GAS doppelt.
            if (withWindowsOn && File.Exists(WindowsAutostart.StartupShortcut)) File.Delete(WindowsAutostart.StartupShortcut);
            _mixer.ReportMessage(withWindowsOn ? "GAS startet ab jetzt mit Windows (im Infobereich)." : "GAS startet nicht mehr mit Windows.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _mixer.ReportMessage("Autostart konnte nicht gesetzt werden: " + ex.Message);
        }
    }
}
