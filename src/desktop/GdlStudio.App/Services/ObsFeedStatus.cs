using System.IO.MemoryMappedFiles;

namespace GdlStudio.App.Services;

/// <summary>
/// Liest aus dem gemeinsamen Speicher des Hosts (src/obs/include/gas_feed_shm.h), ob das GAS-OBS-Plugin
/// einen Ausgang gerade abholt, und ob das Plugin installiert ist.
/// </summary>
internal static class ObsFeedStatus
{
    public static readonly (string Id, string Name)[] Feeds =
    [
        ("stream", "Stream"), ("vod", "VOD"), ("recording", "Recording"), ("chatmic", "Chat Mic"),
        ("auxout1", "AUX 1"), ("auxout2", "AUX 2"), ("auxout3", "AUX 3"), ("auxout4", "AUX 4"), ("auxout5", "AUX 5"),
    ];

    private const int ReaderTickOffset = 128;  // gas_feed_shm.reader_tick_ms
    private const long ReaderTimeoutMs = 2000; // GAS_SHM_READER_TIMEOUT_MS

    /// <summary>Plugin-Datei in einer der beiden Ordnerstrukturen, die OBS lädt.</summary>
    public static string? PluginPath()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "obs-studio", "plugins", "gas-obs");
        foreach (var p in new[] { Path.Combine(root, "gas-obs.dll"), Path.Combine(root, "bin", "64bit", "gas-obs.dll") })
            if (File.Exists(p)) return p;
        return null;
    }

    /// <summary>Namen der Ausgänge, die OBS gerade liest (leer, wenn keiner oder der Host nicht läuft).</summary>
    public static List<string> ReadByObs()
    {
        var list = new List<string>();
        var now = Environment.TickCount64;  // derselbe Zähler wie GetTickCount64() im Plugin
        foreach (var (id, name) in Feeds)
        {
            try
            {
                using var map = MemoryMappedFile.OpenExisting(@"Local\GameDeLuxAudio.Feed." + id, MemoryMappedFileRights.Read);
                using var view = map.CreateViewAccessor(0, ReaderTickOffset + 8, MemoryMappedFileAccess.Read);
                var tick = view.ReadInt64(ReaderTickOffset);
                if (tick > 0 && now - tick < ReaderTimeoutMs) list.Add(name);
            }
            catch (Exception ex) when (ex is FileNotFoundException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
            }
        }
        return list;
    }
}
