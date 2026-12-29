namespace GdlStudio.Core.Soundboard;

/// <summary>Wiedergabeart eines Pads (gleiche Namen wie im Host-Protokoll).</summary>
public static class PadModes
{
    public const string Once = "once", Toggle = "toggle", Loop = "loop", Hold = "hold";

    public static readonly IReadOnlyList<(string Id, string Title, string Hint)> All =
    [
        (Once, "Einmal", "Druck spielt von vorn – auch wenn das Pad schon läuft"),
        (Toggle, "Ein/Aus", "Druck startet, nächster Druck stoppt"),
        (Loop, "Schleife", "spielt endlos, nächster Druck stoppt"),
        (Hold, "Halten", "spielt, solange Taste oder Pad gedrückt ist"),
    ];

    public static string Normalize(string? m) => All.Any(x => x.Id == m) ? m! : Once;
    public static string Title(string m) => All.FirstOrDefault(x => x.Id == m).Title ?? "Einmal";
}

/// <summary>Ein Soundboard-Pad. Leerer Pfad = leeres Pad.</summary>
public sealed record SoundPad
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public string ColorHex { get; init; } = "#4A90FF";
    public double GainDb { get; init; }
    public string Mode { get; init; } = PadModes.Once;
    /// <summary>Stoppt beim Start alle anderen Pads (z. B. für Musik-Betten).</summary>
    public bool Exclusive { get; init; }
    /// <summary>Globaler Hotkey (wie Live-Hotkeys, z. B. "Ctrl+Alt+Num1"); leer = keiner.</summary>
    public string Hotkey { get; init; } = "";

    public bool IsEmpty => Path.Length == 0;
    public string DisplayName => Name.Length > 0 ? Name : IsEmpty ? "" : System.IO.Path.GetFileNameWithoutExtension(Path);
}

public sealed class SoundboardSettings
{
    public const int MinPads = 8, MaxPads = 64;
    public static readonly string[] Palette = ["#4A90FF", "#3EE0B5", "#FF5C9A", "#F3C93B", "#B07CFF", "#FF8A3D", "#22D3EE", "#FF4F4F"];
    public static readonly string[] AudioExtensions = [".wav", ".mp3", ".flac", ".m4a", ".aac", ".wma", ".ogg", ".aif", ".aiff"];

    public List<SoundPad> Pads { get; set; } = [];
    public int Columns { get; set; } = 4;
    /// <summary>Lautstärke-Vorgabe neuer Pads (dB).</summary>
    public double DefaultGainDb { get; set; } = -6;

    public SoundboardSettings Clone() => new() { Pads = [.. Pads], Columns = Columns, DefaultGainDb = DefaultGainDb };

    public SoundboardSettings Normalize()
    {
        Pads ??= [];
        Pads = Pads.Where(p => p is not null).Take(MaxPads)
                   .Select(p => p with
                   {
                       Mode = PadModes.Normalize(p.Mode),
                       GainDb = double.IsFinite(p.GainDb) ? Math.Clamp(p.GainDb, -60, 12) : 0,
                       Name = p.Name ?? "",
                       Path = p.Path ?? "",
                       ColorHex = p.ColorHex is { Length: 7 } c && c[0] == '#' ? c : Palette[0],
                       Hotkey = p.Hotkey ?? "",
                   }).ToList();
        // doppelte IDs (von Hand kopiert) neu vergeben
        var seen = new HashSet<Guid>();
        for (int i = 0; i < Pads.Count; i++)
            if (!seen.Add(Pads[i].Id)) { Pads[i] = Pads[i] with { Id = Guid.NewGuid() }; seen.Add(Pads[i].Id); }
        while (Pads.Count < 16) Pads.Add(new SoundPad { ColorHex = Palette[Pads.Count % Palette.Length] });
        Columns = Math.Clamp(Columns, 2, 8);
        DefaultGainDb = double.IsFinite(DefaultGainDb) ? Math.Clamp(DefaultGainDb, -40, 6) : -6;
        return this;
    }

    public static bool IsAudioFile(string path) =>
        AudioExtensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
}
