using Microsoft.Win32;

namespace GdlStudio.App.Services;

/// <summary>
/// „Mit Windows starten“ über den Run-Schlüssel des eigenen Benutzerkontos (keine Admin-Rechte nötig).
/// GAS startet dann mit --tray, also nur als Symbol im Infobereich.
/// </summary>
internal static class WindowsAutostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "GameDeLux Audio System";
    public const string TrayArgument = "--tray";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string s && s.Length > 0;
    }

    /// <summary>Ein- oder ausschalten; der Eintrag zeigt immer auf die gerade laufende GAS-Datei.</summary>
    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled && Environment.ProcessPath is { } exe)
            key.SetValue(ValueName, $"\"{exe}\" {TrayArgument}", RegistryValueKind.String);
        else if (key.GetValue(ValueName) is not null)
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>Verknüpfung, die ein älteres Setup in den Autostart-Ordner gelegt hat (sonst startet GAS doppelt).</summary>
    public static string StartupShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "GameDeLux Audio System.lnk");
}
