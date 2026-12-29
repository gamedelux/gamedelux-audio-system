using GdlStudio.Core.Settings;

namespace GdlStudio.App.Services;

/// <summary>Einfaches Protokoll der Oberfläche: %LOCALAPPDATA%\GDL Audio Studio\app.log (max. 1 MB, dann neu).</summary>
public static class AppLog
{
    private static readonly object Gate = new();
    public static string PathName => Path.Combine(SettingsStore.DefaultDirectory, "app.log");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(SettingsStore.DefaultDirectory);
                var fi = new FileInfo(PathName);
                if (fi.Exists && fi.Length > 1_000_000) fi.Delete();
                File.AppendAllText(PathName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{Environment.CurrentManagedThreadId}] {message}{Environment.NewLine}");
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
