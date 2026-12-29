using GdlStudio.Core.Session;

namespace GdlStudio.Core.Settings;

/// <summary>Eintrag der Profilliste: Anzeigename und Datei.</summary>
public sealed record ProfileInfo(string Name, string Path, DateTime ModifiedUtc);

/// <summary>
/// Gespeicherte Profile. Ein Profil ist die komplette Mischpult-Einrichtung (Kanäle, Reihenfolge,
/// Routing, Pegel, Quellen, eigene Reiter) im selben JSON-Format wie die automatisch gespeicherte
/// Sitzung. Profile liegen als ".gdlprofile" im Profilordner und lassen sich als Datei weitergeben.
/// </summary>
public static class ProfileStore
{
    public const string Extension = ".gdlprofile";
    public static string DefaultDirectory => Path.Combine(SettingsStore.DefaultDirectory, "profiles");

    /// <summary>Dateiname aus dem Profilnamen: ungültige Zeichen werden zu "_".</summary>
    public static string FileNameFor(string name)
    {
        var clean = new string(name.Trim().Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '/' or '\\' or ':' ? '_' : c).ToArray());
        clean = clean.Trim('.', ' ');
        return (clean.Length == 0 ? "Profil" : clean) + Extension;
    }

    public static IReadOnlyList<ProfileInfo> List(string directory)
    {
        if (!Directory.Exists(directory)) return [];
        var list = new List<ProfileInfo>();
        foreach (var file in Directory.EnumerateFiles(directory, "*" + Extension))
        {
            var s = Load(file);
            if (s is null) continue;
            list.Add(new ProfileInfo(s.ProfileName, file, File.GetLastWriteTimeUtc(file)));
        }
        return [.. list.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Speichert die Sitzung unter dem Namen im Profilordner; gleicher Name überschreibt.</summary>
    public static string Save(string directory, string name, SessionModel session)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Profilname fehlt", nameof(name));
        var previous = session.ProfileName;
        session.ProfileName = name;
        var path = Path.Combine(directory, FileNameFor(name));
        try { Export(path, session); }
        catch { session.ProfileName = previous; throw; }
        return path;
    }

    /// <summary>Unterordner, in den gelöschte Profile wandern (wiederherstellbar).</summary>
    public const string TrashFolder = "Gelöscht";

    /// <summary>
    /// Löscht ein Profil aus der Liste. Die Datei wird nicht endgültig entfernt, sondern in den Unterordner
    /// „Gelöscht“ verschoben (bei gleichem Namen mit Zeitstempel) – so lässt sie sich zurückholen.
    /// Gibt den neuen Pfad zurück.
    /// </summary>
    public static string Delete(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Profil nicht gefunden", path);
        var dir = Path.Combine(Path.GetDirectoryName(path)!, TrashFolder);
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, Path.GetFileName(path));
        if (File.Exists(target))
            target = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(path)} {DateTime.Now:yyyy-MM-dd HH-mm-ss}{Extension}");
        File.Move(path, target);
        return target;
    }

    /// <summary>Schreibt die Sitzung als Profildatei an einen beliebigen Ort (Weitergabe).</summary>
    public static void Export(string path, SessionModel session)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        // Ohne ".prev"-Sicherung: die Datei landet oft in Downloads o. Ä. und soll dort allein liegen.
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, SessionStore.Serialize(session));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Liest eine Profildatei; null bei beschädigter Datei oder ungültigem Routing (die Datei bleibt unangetastet).</summary>
    public static SessionModel? Load(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > 8 * 1024 * 1024) return null;
            return SessionStore.Deserialize(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Bereitet ein fremdes Profil für diesen PC vor: fehlende AUX-Eingänge ergänzen, Kanäle ohne
    /// Zuordnung an die GDL-Geräte binden. Programmquellen bleiben, sie greifen sobald das Programm läuft.
    /// </summary>
    public static SessionModel PrepareImported(SessionModel s)
    {
        GasMigration.Upgrade(s);
        DefaultSession.EnsureAuxBuses(s);
        DefaultSession.ApplyDefaultBindings(s);
        return s;
    }
}
