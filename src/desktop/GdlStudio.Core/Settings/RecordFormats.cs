namespace GdlStudio.Core.Settings;

/// <summary>Aufnahmeformate, wie der Host sie kennt (Feld "format" bei startRecording).</summary>
public sealed record RecordFormatOption(string Id, string Title, string Extension, bool Lossy);

public static class RecordFormats
{
    public static IReadOnlyList<RecordFormatOption> All { get; } =
    [
        new("wav32f", "WAV 32-Bit Float – Studio, nie übersteuert (größte Dateien)", ".wav", false),
        new("wav24", "WAV 24-Bit – Studio-Standard", ".wav", false),
        new("wav16", "WAV 16-Bit – CD-Qualität", ".wav", false),
        new("flac", "FLAC 24-Bit – verlustfrei, etwa halb so groß", ".flac", false),
        new("mp3", "MP3 320 kbit/s – klein, für Clips und zum Teilen", ".mp3", true),
        new("aac", "AAC 192 kbit/s (M4A) – klein, gut für Video", ".m4a", true),
    ];

    public static RecordFormatOption Find(string? id) => All.FirstOrDefault(f => f.Id == id) ?? All[0];
}
