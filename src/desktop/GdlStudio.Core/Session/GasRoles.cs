namespace GdlStudio.Core.Session;

/// <summary>Bereich eines Kanals im Mischpult (Masterplan Kap. 14.1). Reine Anzeige-Gruppierung.</summary>
public enum StripArea { HardwareInput, VirtualInput, Bus, Output }

/// <summary>
/// Technische Rollen der Standardkanäle (Masterplan Kap. 2, 14). Die Rolle ist unabhängig vom
/// Anzeigenamen: Umbenennen ändert nur den Namen, nie Rolle, ID, Routing oder Gerätebindung.
/// Leere Rolle = benutzerdefinierter Kanal.
/// </summary>
public static class GasRoles
{
    // Hardware-Eingänge
    public const string Mic1 = "mic1", Mic2 = "mic2";
    // Virtuelle Eingänge (11 Standard)
    public const string System = "system", Voice = "voice", Game = "game", Media = "media",
        StreamIn = "streamin", Browser = "browser";
    public static string AuxIn(int n) => $"auxin{n}";
    // Ältere Standardkanäle (bleiben in alten Profilen erhalten, keine Standardkanäle mehr)
    public const string LegacyMusic = "music", LegacySoundboard = "soundboard";
    // Ausgänge (11 Standard-Rollen: 2 physisch, 9 virtuell)
    public const string Monitor = "monitor", Speakers = "speakers", Stream = "stream", Recording = "recording",
        ChatMic = "chatmic", Vod = "vod";
    public static string AuxOut(int n) => $"auxout{n}";

    public const int AuxCount = 5;

    /// <summary>Virtueller Eingang → Windows-Wiedergabegerät des Treibers.</summary>
    public static readonly IReadOnlyDictionary<string, string> VirtualInputDevices = new Dictionary<string, string>
    {
        [System] = "GAS SYSTEM IN", [Voice] = "GAS VOICE IN", [Game] = "GAS GAME IN", [Media] = "GAS MEDIA IN",
        [StreamIn] = "GAS STREAM IN", [Browser] = "GAS BROWSER IN",
        [AuxIn(1)] = "GAS AUX 1 IN", [AuxIn(2)] = "GAS AUX 2 IN", [AuxIn(3)] = "GAS AUX 3 IN",
        [AuxIn(4)] = "GAS AUX 4 IN", [AuxIn(5)] = "GAS AUX 5 IN",
    };

    /// <summary>Virtueller Ausgang → Ausgangsbindung im Host (interne Einspeisung des Treibers).</summary>
    public static readonly IReadOnlyDictionary<string, string> VirtualOutputFeeds = new Dictionary<string, string>
    {
        [Stream] = "feed:stream", [Recording] = "feed:recording", [ChatMic] = "feed:chatmic", [Vod] = "feed:vod",
        [AuxOut(1)] = "feed:auxout1", [AuxOut(2)] = "feed:auxout2", [AuxOut(3)] = "feed:auxout3",
        [AuxOut(4)] = "feed:auxout4", [AuxOut(5)] = "feed:auxout5",
    };

    /// <summary>Virtueller Ausgang → Windows-Aufnahmegerät, das Programme (OBS, Discord) auswählen.</summary>
    public static readonly IReadOnlyDictionary<string, string> VirtualOutputDevices = new Dictionary<string, string>
    {
        [Stream] = "GAS STREAM OUT", [Recording] = "GAS RECORDING OUT", [ChatMic] = "GAS CHAT MIC OUT", [Vod] = "GAS VOD OUT",
        [AuxOut(1)] = "GAS AUX 1 OUT", [AuxOut(2)] = "GAS AUX 2 OUT", [AuxOut(3)] = "GAS AUX 3 OUT",
        [AuxOut(4)] = "GAS AUX 4 OUT", [AuxOut(5)] = "GAS AUX 5 OUT",
    };

    /// <summary>Geräte des alten GDL-Treibers → Nachfolger im GAS-Treiber (Profil-Migration).</summary>
    public static readonly IReadOnlyDictionary<string, string> LegacyDeviceMap = new Dictionary<string, string>
    {
        ["GDL System"] = "GAS SYSTEM IN", ["GDL Chat"] = "GAS VOICE IN", ["GDL Game"] = "GAS GAME IN",
        ["GDL Media"] = "GAS MEDIA IN", ["GDL Browser"] = "GAS BROWSER IN",
        ["GDL AUX 1"] = "GAS AUX 1 IN", ["GDL AUX 2"] = "GAS AUX 2 IN", ["GDL AUX 3"] = "GAS AUX 3 IN",
        ["GDL AUX 4"] = "GAS AUX 4 IN", ["GDL AUX 5"] = "GAS AUX 5 IN",
    };

    /// <summary>Öffentliche Ausgänge: Ziel von Panic und Stream Safe.</summary>
    public static bool IsPublicOutput(string role) =>
        role is Stream or Recording or ChatMic or Vod || role.StartsWith("auxout", StringComparison.Ordinal);

    public static bool IsMic(string role) => role.StartsWith("mic", StringComparison.Ordinal);

    /// <summary>Kurzbeschriftung für Schnellknöpfe zu Ausgängen.</summary>
    public static string? ShortLabel(string role) => role switch
    {
        Monitor => "MON",
        Speakers => "SPK",
        Stream => "STR",
        Recording => "REC",
        ChatMic => "MIC",
        Vod => "VOD",
        _ when role.StartsWith("auxout", StringComparison.Ordinal) => "A" + role[6..],
        _ => null,
    };

    /// <summary>Bereich eines Kanals: Rolle zuerst, dann Gerätebindung.</summary>
    public static StripArea AreaOf(StripModel s) => s.Kind switch
    {
        StripKind.Master => StripArea.Output,
        StripKind.Input when IsMic(s.Role) || s.InputBinding.StartsWith("capture:", StringComparison.Ordinal)
                                          || s.InputBinding.StartsWith("mic:", StringComparison.Ordinal) => StripArea.HardwareInput,
        StripKind.Input => StripArea.VirtualInput,
        _ => StripArea.Bus,
    };

    /// <summary>Vollständiger Gerätename für Tooltips ("GAS GAME IN" bzw. "GAS STREAM OUT").</summary>
    public static string? EndpointName(StripModel s) =>
        VirtualInputDevices.TryGetValue(s.Role, out var i) ? i : VirtualOutputDevices.TryGetValue(s.Role, out var o) ? o : null;
}
