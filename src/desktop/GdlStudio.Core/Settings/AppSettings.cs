using System.Text.Json;
using System.Text.Json.Serialization;

namespace GdlStudio.Core.Settings;

/// <summary>Benutzereinstellungen der Oberfläche. Alle Werte haben sichere Standards.</summary>
public sealed class AppSettings
{
    public const int CurrentSchema = 2;
    public static readonly int[] BufferOptionsMs = [5, 10, 20, 40];

    public int Schema { get; set; } = CurrentSchema;

    // Darstellung
    public string ThemeId { get; set; } = "console-v2";
    public double MeterDecayDbPerSecond { get; set; } = 20;
    public double PeakHoldSeconds { get; set; } = 1.5;
    /// <summary>Höhe des unteren Bereichs (Fat Channel / Matrix) und ob er eingeklappt ist.</summary>
    public double BottomPanelHeight { get; set; } = 320;
    public bool BottomPanelCollapsed { get; set; }
    /// <summary>Wie viele Subgroup-Schnellknöpfe ein Eingang zeigt (0 = keine, Standard: Sub 1 und 2).</summary>
    public int SubButtonCount { get; set; } = 2;

    // Audio (Host). "default" = Windows-Standardgerät, beim Mikrofon zusätzlich "none".
    public string OutputDeviceId { get; set; } = "default";
    public string InputDeviceId { get; set; } = "default";
    /// <summary>Name des Mikrofons: Windows vergibt je USB-Anschluss eine neue ID, der Name bleibt gleich.</summary>
    public string InputDeviceName { get; set; } = "";
    public int BufferMs { get; set; } = 10;

    // Aufnahme (Mehrspur: eine WAV-Datei je scharf geschaltetem Kanal)
    public string RecordingFolder { get; set; } = DefaultRecordingFolder;
    /// <summary>false = vor dem Fader (saubere Spur nach EQ/Dynamics, unabhängig vom Mix), true = nach dem Fader (wie gehört).</summary>
    public bool RecordPostFader { get; set; }
    /// <summary>Dateiformat der Aufnahme: wav32f, wav24, wav16, flac, mp3, aac (siehe <see cref="RecordFormats"/>).</summary>
    public string RecordFormat { get; set; } = "wav32f";

    public static string DefaultRecordingFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) is { Length: > 0 } v ? v : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "GAS Aufnahmen");

    // Live: Räuspern, Piep, Hotkeys
    /// <summary>Räuspern/Piep schalten das Mic auch für Voice stumm (Chat Mic und Windows-Mikrofon, also Discord).</summary>
    public bool CoughMutesVoice { get; set; }
    /// <summary>true = Räuspern per Hotkey umschalten (für Stream Deck, das nur kurz drückt), false = solange gehalten.</summary>
    public bool CoughToggleMode { get; set; }
    /// <summary>Globale Hotkeys: Aktion → Tastenkombination („Ctrl+Alt+C“). Leer = aus.</summary>
    public Dictionary<string, string> Hotkeys { get; set; } = HotkeyDefaults.Create();
    /// <summary>Soundboard-Pads (Dateien, Namen, Farben, Modus, Hotkeys).</summary>
    public GdlStudio.Core.Soundboard.SoundboardSettings Soundboard { get; set; } = new();
    /// <summary>Update-Quelle: Ordner (lokal, Netzwerk, OneDrive) oder HTTPS-Adresse mit gas-update.json. Leer = aus.</summary>
    public string UpdateSource { get; set; } = "";
    /// <summary>Beim Start und alle 6 Stunden nach Updates suchen.</summary>
    public bool UpdateAutoCheck { get; set; } = true;
    /// <summary>MIDI-Controller: Geräte, Zuordnungen, Rückmeldung.</summary>
    public GdlStudio.Core.Midi.MidiSettings Midi { get; set; } = new();

    // OBS (obs-websocket 5, in OBS 28+ eingebaut): Szene → Profil / Mic im Stream stumm
    public bool ObsEnabled { get; set; }
    public string ObsHost { get; set; } = "127.0.0.1";
    public int ObsPort { get; set; } = 4455;
    /// <summary>OBS-Passwort, mit Windows-DPAPI für dieses Benutzerkonto verschlüsselt (Base64). Nie im Klartext.</summary>
    public string ObsPasswordProtected { get; set; } = "";
    public List<ObsSceneRule> ObsRules { get; set; } = [];

    // Start & Fenster
    /// <summary>Mit Windows starten (Run-Eintrag des Benutzers), dann nur als Symbol im Infobereich.</summary>
    public bool StartWithWindows { get; set; }
    /// <summary>X schließt nicht, sondern legt GAS in den Infobereich unten rechts; Ton läuft weiter.</summary>
    public bool CloseToTray { get; set; } = true;
    /// <summary>Hinweis „GAS läuft weiter“ beim ersten Wegklicken schon gezeigt.</summary>
    public bool TrayHintShown { get; set; }

    // Start
    public bool AutoStartHost { get; set; } = true;
    public bool RestoreSession { get; set; } = true;
    public bool StartCentered { get; set; } = true;
    /// <summary>Beendet beim Schließen den Host, sofern die Oberfläche ihn selbst gestartet hat.</summary>
    public bool StopHostOnExit { get; set; } = true;

    public AppSettings Clone()
    {
        var c = (AppSettings)MemberwiseClone();
        c.Hotkeys = new Dictionary<string, string>(Hotkeys ?? []);
        c.ObsRules = (ObsRules ?? []).Select(r => r with { }).ToList();
        c.Soundboard = (Soundboard ?? new()).Clone();
        c.Midi = (Midi ?? new()).Clone();
        return c;
    }

    /// <summary>Korrigiert unzulässige Werte (z. B. aus einer von Hand bearbeiteten Datei).</summary>
    public AppSettings Normalize()
    {
        // Umbau auf CONSOLE V2: wer noch das alte Standard-Theme hatte, bekommt einmalig das neue.
        // Ein bewusst gewähltes anderes Theme bleibt.
        if (Schema < 2 && ThemeId == "midnight-blue") ThemeId = "console-v2";
        Schema = CurrentSchema;
        if (string.IsNullOrWhiteSpace(ThemeId)) ThemeId = "console-v2";
        MeterDecayDbPerSecond = double.IsFinite(MeterDecayDbPerSecond) ? Math.Clamp(MeterDecayDbPerSecond, 5, 60) : 20;
        PeakHoldSeconds = double.IsFinite(PeakHoldSeconds) ? Math.Clamp(PeakHoldSeconds, 0, 10) : 1.5;
        if (string.IsNullOrWhiteSpace(OutputDeviceId) || OutputDeviceId == "none") OutputDeviceId = "default";
        if (string.IsNullOrWhiteSpace(InputDeviceId)) InputDeviceId = "default";
        if (!BufferOptionsMs.Contains(BufferMs)) BufferMs = 10;
        SubButtonCount = Math.Clamp(SubButtonCount, 0, 8);
        if (string.IsNullOrWhiteSpace(RecordingFolder)) RecordingFolder = DefaultRecordingFolder;
        if (!RecordFormats.All.Any(f => f.Id == RecordFormat)) RecordFormat = "wav32f";
        BottomPanelHeight = double.IsFinite(BottomPanelHeight) ? Math.Clamp(BottomPanelHeight, 180, 900) : 320;
        Hotkeys ??= HotkeyDefaults.Create();
        Soundboard = (Soundboard ?? new()).Normalize();
        Midi = (Midi ?? new()).Normalize();
        UpdateSource = (UpdateSource ?? "").Trim();
        foreach (var a in HotkeyDefaults.Actions)
            if (!Hotkeys.ContainsKey(a.Id)) Hotkeys[a.Id] = a.DefaultCombo;
        foreach (var k in Hotkeys.Keys.ToList())
            if (Hotkeys[k] is { Length: > 0 } c && !HotkeyCombo.TryParse(c, out _)) Hotkeys[k] = "";
        if (string.IsNullOrWhiteSpace(ObsHost)) ObsHost = "127.0.0.1";
        if (ObsPort is < 1 or > 65535) ObsPort = 4455;
        ObsPasswordProtected ??= "";
        ObsRules ??= [];
        ObsRules.RemoveAll(r => r is null || string.IsNullOrWhiteSpace(r.Scene));
        return this;
    }
}

[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

/// <summary>
/// Speichert JSON-Dateien atomar (temporäre Datei + Ersetzen) und legt beschädigte Dateien
/// als .bak beiseite, statt sie zu überschreiben.
/// </summary>
public static class AtomicJsonFile
{
    public static void Write(string path, string json)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        if (File.Exists(path)) File.Replace(tmp, path, path + ".prev", ignoreMetadataErrors: true);
        else File.Move(tmp, path);
    }

    public static void Quarantine(string path)
    {
        try { File.Copy(path, path + ".bak", overwrite: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public static class SettingsStore
{
    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GDL Audio Studio");

    public static string DefaultPath => Path.Combine(DefaultDirectory, "settings.json");

    public static AppSettings Load(string path)
    {
        if (!File.Exists(path)) return new AppSettings();
        try
        {
            var s = JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJsonContext.Default.AppSettings);
            return (s ?? new AppSettings()).Normalize();
        }
        catch (JsonException)
        {
            AtomicJsonFile.Quarantine(path);
            return new AppSettings();
        }
    }

    public static void Save(string path, AppSettings settings) =>
        AtomicJsonFile.Write(path, JsonSerializer.Serialize(settings.Clone().Normalize(), SettingsJsonContext.Default.AppSettings));
}
