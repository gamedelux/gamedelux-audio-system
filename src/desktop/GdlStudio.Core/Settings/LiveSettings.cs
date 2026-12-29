using System.Security.Cryptography;
using System.Text;

namespace GdlStudio.Core.Settings;

/// <summary>OBS-Szene → was GAS tun soll (Profil laden und/oder Mic im Stream stumm).</summary>
public sealed record ObsSceneRule
{
    public string Scene { get; set; } = "";
    /// <summary>Profilname; leer = Profil bleibt.</summary>
    public string Profile { get; set; } = "";
    /// <summary>Mic in dieser Szene im Stream stumm (wie Räuspern, Mithören bleibt).</summary>
    public bool MuteMic { get; set; }
}

public sealed record HotkeyAction(string Id, string Name, string DefaultCombo, bool CanHold);

public static class HotkeyDefaults
{
    public const string Cough = "cough", Bleep = "bleep", MicMute = "micmute", Listen = "listen", Duck = "duck", NextProfile = "nextprofile",
        Marker = "marker";

    /// <summary>Standardbelegung mit Strg+Alt, damit Spiele und Programme kaum betroffen sind.</summary>
    public static readonly IReadOnlyList<HotkeyAction> Actions =
    [
        new(Cough, "Räuspern (Mic im Stream stumm)", "Ctrl+Alt+C", true),
        new(Bleep, "Piep (Piepton statt Stimme im Stream)", "Ctrl+Alt+B", true),
        new(MicMute, "Mikrofone stumm / an", "Ctrl+Alt+M", false),
        new(Listen, "Personal ↔ Stream hören", "Ctrl+Alt+S", false),
        new(Duck, "Ducking aus / an", "Ctrl+Alt+D", false),
        new(NextProfile, "Nächstes Profil laden", "Ctrl+Alt+P", false),
        new(Marker, "Marker in der Aufnahme setzen", "Ctrl+Alt+K", false),
    ];

    public static Dictionary<string, string> Create() => Actions.ToDictionary(a => a.Id, a => a.DefaultCombo);
}

/// <summary>Tastenkombination aus Modifikatoren und einer Windows-Virtual-Key-Taste.</summary>
public readonly record struct HotkeyCombo(bool Ctrl, bool Alt, bool Shift, bool Win, int Key)
{
    private static readonly Dictionary<int, string> Names = BuildNames();

    private static Dictionary<int, string> BuildNames()
    {
        var d = new Dictionary<int, string>();
        for (int c = 'A'; c <= 'Z'; c++) d[c] = ((char)c).ToString();
        for (int c = '0'; c <= '9'; c++) d[c] = ((char)c).ToString();
        for (int i = 1; i <= 24; i++) d[0x6F + i] = "F" + i;
        for (int i = 0; i <= 9; i++) d[0x60 + i] = "Num" + i;
        d[0x20] = "Space"; d[0x13] = "Pause"; d[0x91] = "ScrollLock"; d[0x2D] = "Insert"; d[0x2E] = "Delete";
        d[0x24] = "Home"; d[0x23] = "End"; d[0x21] = "PageUp"; d[0x22] = "PageDown";
        d[0x25] = "Left"; d[0x26] = "Up"; d[0x27] = "Right"; d[0x28] = "Down";
        d[0x6A] = "NumMultiply"; d[0x6B] = "NumAdd"; d[0x6D] = "NumSubtract"; d[0x6E] = "NumDecimal"; d[0x6F] = "NumDivide";
        return d;
    }

    public static bool IsModifierKey(int vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    /// <summary>Gespeicherte Form („Ctrl+Alt+C“).</summary>
    public override string ToString()
    {
        var parts = new List<string>();
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        if (Win) parts.Add("Win");
        parts.Add(Names.TryGetValue(Key, out var n) ? n : "VK" + Key);
        return string.Join("+", parts);
    }

    /// <summary>Anzeige auf Deutsch („Strg+Alt+C“).</summary>
    public string Display => ToString().Replace("Ctrl", "Strg").Replace("Shift", "Umschalt").Replace("Space", "Leertaste");

    public static bool TryParse(string? text, out HotkeyCombo combo)
    {
        combo = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        bool ctrl = false, alt = false, shift = false, win = false;
        int key = 0;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var p = raw.ToUpperInvariant();
            switch (p)
            {
                case "CTRL" or "STRG": ctrl = true; continue;
                case "ALT": alt = true; continue;
                case "SHIFT" or "UMSCHALT": shift = true; continue;
                case "WIN": win = true; continue;
            }
            if (key != 0) return false;   // nur eine Haupttaste
            var hit = Names.FirstOrDefault(kv => kv.Value.Equals(raw, StringComparison.OrdinalIgnoreCase));
            if (hit.Value is not null) key = hit.Key;
            else if (p.StartsWith("VK", StringComparison.Ordinal) && int.TryParse(p[2..], out var vk) && vk is > 0 and < 256 && !IsModifierKey(vk)) key = vk;
            else return false;
        }
        if (key == 0) return false;
        // Ohne Modifikator nur Tasten, die beim Tippen und Spielen kaum vorkommen (F13–F24, Pause, Rollen, Ziffernblock).
        if (!ctrl && !alt && !shift && !win && !(key is >= 0x7C and <= 0x87 or 0x13 or 0x91 || key is >= 0x60 and <= 0x6F)) return false;
        combo = new HotkeyCombo(ctrl, alt, shift, win, key);
        return true;
    }
}

/// <summary>Anmeldung bei obs-websocket 5: Base64(SHA256(Base64(SHA256(Passwort + Salt)) + Challenge)).</summary>
public static class ObsAuth
{
    public static string Compute(string password, string salt, string challenge)
    {
        var secret = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(password + salt)));
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(secret + challenge)));
    }
}
