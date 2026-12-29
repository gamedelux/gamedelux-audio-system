using System.Diagnostics;
using GdlStudio.Core.Settings;

namespace GdlStudio.App.Services;

/// <summary>
/// Startet gdl-host.exe unsichtbar mit den gespeicherten Geräten. Der Host schreibt sein
/// Protokoll selbst nach %LOCALAPPDATA%\GDL Audio Studio\host.log.
/// </summary>
public sealed class HostLauncher : IDisposable
{
    private Process? _process;

    public bool StartedByUs => _process is { HasExited: false };
    public string? LastError { get; private set; }

    /// <summary>Sucht den Host neben der App, sonst im Build-Ordner des Repos (Entwicklungsstart).</summary>
    public static string? FindHost()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "gdl-host.exe");
        if (File.Exists(beside)) return beside;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 10 && dir is not null; i++, dir = dir.Parent)
        {
            foreach (var preset in new[] { "windows-msvc-release", "windows-msvc-debug" })
            {
                var p = Path.Combine(dir.FullName, "build", preset, "src", "host", "gdl-host.exe");
                if (File.Exists(p)) return p;
            }
        }
        return null;
    }

    public bool Start(AppSettings settings)
    {
        var exe = FindHost();
        if (exe is null)
        {
            LastError = "gdl-host.exe nicht gefunden (weder neben der App noch unter build\\windows-msvc-release).";
            return false;
        }
        try
        {
            Directory.CreateDirectory(SettingsStore.DefaultDirectory);
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(exe)!,
            };
            psi.ArgumentList.Add("--out");
            psi.ArgumentList.Add(settings.OutputDeviceId);
            psi.ArgumentList.Add("--mic");
            psi.ArgumentList.Add(settings.InputDeviceId);
            if (!string.IsNullOrEmpty(settings.InputDeviceName))
            {
                psi.ArgumentList.Add("--mic-name");
                psi.ArgumentList.Add(settings.InputDeviceName);
            }
            psi.ArgumentList.Add("--buffer");
            psi.ArgumentList.Add(settings.BufferMs.ToString(System.Globalization.CultureInfo.InvariantCulture));
            // Der Host schreibt sein Protokoll selbst – es läuft weiter, auch wenn die App beendet wird.
            psi.ArgumentList.Add("--log");
            psi.ArgumentList.Add(Path.Combine(SettingsStore.DefaultDirectory, "host.log"));
            var p = Process.Start(psi);
            if (p is null) { LastError = "Host-Prozess startete nicht."; return false; }
            _process = p;
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            LastError = "Host-Start fehlgeschlagen: " + ex.Message;
            return false;
        }
    }

    /// <summary>Beendet nur den selbst gestarteten Host.</summary>
    public void Stop()
    {
        if (_process is { HasExited: false } p)
        {
            try
            {
                p.Kill();
                p.WaitForExit(2000);
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
    }

    public void Dispose()
    {
        _process?.Dispose();
        _process = null;
    }
}
