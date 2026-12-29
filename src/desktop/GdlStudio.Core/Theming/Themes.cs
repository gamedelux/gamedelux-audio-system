using System.Globalization;

namespace GdlStudio.Core.Theming;

/// <summary>Alle Farb-Tokens, die die Oberfläche verwendet. Keine hartcodierten Farben in Views.</summary>
public enum ThemeToken
{
    Background, Surface, SurfaceRaised, StripBody, Border, BrushedMetal,
    TextPrimary, TextSecondary, Accent, AccentText,
    MeterLow, MeterMid, MeterHigh, MeterOff,
    FaderTrack, FaderCap, FaderCapLine,
    MuteActive, SoloActive, ArmActive, SendsOnFader, DemoBanner, Warning,
    /// <summary>Bereichsfarben der CONSOLE-V2-Abschnitte (Hardware-Eingänge, Gruppen, virtuelle Eingänge).</summary>
    Hardware, Group, Virtual
}

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb Parse(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length != 6) throw new FormatException($"Ungültige Farbe: {hex}");
        return new Rgb(byte.Parse(h[..2], NumberStyles.HexNumber), byte.Parse(h[2..4], NumberStyles.HexNumber), byte.Parse(h[4..], NumberStyles.HexNumber));
    }

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>Relative Leuchtdichte nach WCAG 2.x.</summary>
    public double Luminance()
    {
        static double Lin(byte c)
        {
            var s = c / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin(R) + 0.7152 * Lin(G) + 0.0722 * Lin(B);
    }

    public static double Contrast(Rgb a, Rgb b)
    {
        var (l1, l2) = (a.Luminance(), b.Luminance());
        if (l1 < l2) (l1, l2) = (l2, l1);
        return (l1 + 0.05) / (l2 + 0.05);
    }
}

public sealed class Theme
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public required bool IsLight { get; init; }
    public required IReadOnlyDictionary<ThemeToken, Rgb> Colors { get; init; }
    public Rgb this[ThemeToken token] => Colors[token];
}

public static class ThemeCatalog
{
    private static Theme Make(string id, string name, bool light, params (ThemeToken, string)[] colors) => new()
    {
        Id = id,
        DisplayName = name,
        IsLight = light,
        Colors = WithSections(colors.ToDictionary(c => c.Item1, c => Rgb.Parse(c.Item2))),
    };

    /// <summary>Ältere Themes ohne eigene Bereichsfarben: aus Warnung/Senden/Akzent ableiten.</summary>
    private static Dictionary<ThemeToken, Rgb> WithSections(Dictionary<ThemeToken, Rgb> c)
    {
        c.TryAdd(ThemeToken.Hardware, c[ThemeToken.Warning]);
        c.TryAdd(ThemeToken.Group, c[ThemeToken.SendsOnFader]);
        c.TryAdd(ThemeToken.Virtual, c[ThemeToken.Accent]);
        return c;
    }

    /// <summary>GAS CONSOLE V2 (Standard): Werte aus design/theme-tokens.json, Thema "console".</summary>
    public static Theme ConsoleV2 { get; } = Make("console-v2", "CONSOLE V2", false,
        (ThemeToken.Background, "#1B1D18"), (ThemeToken.Surface, "#20221D"), (ThemeToken.SurfaceRaised, "#282B23"),
        (ThemeToken.StripBody, "#282B23"), (ThemeToken.Border, "#575A4B"), (ThemeToken.BrushedMetal, "#2A2D25"),
        (ThemeToken.TextPrimary, "#F2EFDE"), (ThemeToken.TextSecondary, "#A5A897"),
        // kräftige Aktiv-Farben (aktiv = sattes Grün, Mute rot, Solo gelb)
        (ThemeToken.Accent, "#9CFF1E"), (ThemeToken.AccentText, "#10130C"),
        (ThemeToken.MeterLow, "#8CFF1A"), (ThemeToken.MeterMid, "#FFD400"), (ThemeToken.MeterHigh, "#FF3B30"), (ThemeToken.MeterOff, "#191C16"),
        (ThemeToken.FaderTrack, "#0E100C"), (ThemeToken.FaderCap, "#ECE7C7"), (ThemeToken.FaderCapLine, "#1B1D18"),
        (ThemeToken.MuteActive, "#FF3B30"), (ThemeToken.SoloActive, "#FFD000"), (ThemeToken.ArmActive, "#FF3B30"),
        (ThemeToken.SendsOnFader, "#DEA765"), (ThemeToken.DemoBanner, "#FFD000"), (ThemeToken.Warning, "#FFD000"),
        (ThemeToken.Hardware, "#E59A68"), (ThemeToken.Group, "#DEA765"), (ThemeToken.Virtual, "#C2EE63"));

    /// <summary>GAS RELAY: Werte aus design/theme-tokens.json, Thema "relay".</summary>
    public static Theme Relay { get; } = Make("relay", "RELAY", false,
        (ThemeToken.Background, "#121C27"), (ThemeToken.Surface, "#1A2631"), (ThemeToken.SurfaceRaised, "#24313B"),
        (ThemeToken.StripBody, "#24313B"), (ThemeToken.Border, "#3D4F5C"), (ThemeToken.BrushedMetal, "#22303B"),
        (ThemeToken.TextPrimary, "#E7EEF4"), (ThemeToken.TextSecondary, "#9AAEBD"),
        (ThemeToken.Accent, "#54D6E4"), (ThemeToken.AccentText, "#0E151D"),
        (ThemeToken.MeterLow, "#54D6E4"), (ThemeToken.MeterMid, "#E9A15E"), (ThemeToken.MeterHigh, "#EF6A6A"), (ThemeToken.MeterOff, "#121C27"),
        (ThemeToken.FaderTrack, "#0E151D"), (ThemeToken.FaderCap, "#C8DCE2"), (ThemeToken.FaderCapLine, "#0E151D"),
        (ThemeToken.MuteActive, "#EF6A6A"), (ThemeToken.SoloActive, "#E9A15E"), (ThemeToken.ArmActive, "#EF6A6A"),
        (ThemeToken.SendsOnFader, "#C5A3ED"), (ThemeToken.DemoBanner, "#E9A15E"), (ThemeToken.Warning, "#E9A15E"),
        (ThemeToken.Hardware, "#E9A15E"), (ThemeToken.Group, "#C5A3ED"), (ThemeToken.Virtual, "#54D6E4"));

    public static Theme MidnightBlue { get; } = Make("midnight-blue", "Midnight Blue", false,
        (ThemeToken.Background, "#0A101C"), (ThemeToken.Surface, "#111A2B"), (ThemeToken.SurfaceRaised, "#18233A"),
        (ThemeToken.StripBody, "#141E31"), (ThemeToken.Border, "#2A3858"), (ThemeToken.BrushedMetal, "#2B3447"),
        (ThemeToken.TextPrimary, "#E9EEF7"), (ThemeToken.TextSecondary, "#9DAECB"),
        (ThemeToken.Accent, "#4A90FF"), (ThemeToken.AccentText, "#07101F"),
        (ThemeToken.MeterLow, "#2FD47A"), (ThemeToken.MeterMid, "#F3C93B"), (ThemeToken.MeterHigh, "#FF4F4F"), (ThemeToken.MeterOff, "#1B2538"),
        (ThemeToken.FaderTrack, "#060A12"), (ThemeToken.FaderCap, "#C9D2E0"), (ThemeToken.FaderCapLine, "#0A101C"),
        (ThemeToken.MuteActive, "#FF5A5A"), (ThemeToken.SoloActive, "#FFD23F"), (ThemeToken.ArmActive, "#FF3B6B"),
        (ThemeToken.SendsOnFader, "#B07CFF"), (ThemeToken.DemoBanner, "#FFB020"), (ThemeToken.Warning, "#FFB020"));

    public static Theme ObsidianBlack { get; } = Make("obsidian-black", "Obsidian Black", false,
        (ThemeToken.Background, "#08090B"), (ThemeToken.Surface, "#111215"), (ThemeToken.SurfaceRaised, "#1A1C20"),
        (ThemeToken.StripBody, "#15171A"), (ThemeToken.Border, "#2C2F36"), (ThemeToken.BrushedMetal, "#2E3035"),
        (ThemeToken.TextPrimary, "#F2F2F3"), (ThemeToken.TextSecondary, "#A9ADB5"),
        (ThemeToken.Accent, "#E3A436"), (ThemeToken.AccentText, "#120C02"),
        (ThemeToken.MeterLow, "#35D07F"), (ThemeToken.MeterMid, "#F4C542"), (ThemeToken.MeterHigh, "#FF5252"), (ThemeToken.MeterOff, "#1D1F23"),
        (ThemeToken.FaderTrack, "#040405"), (ThemeToken.FaderCap, "#D4D6DA"), (ThemeToken.FaderCapLine, "#08090B"),
        (ThemeToken.MuteActive, "#FF5A5A"), (ThemeToken.SoloActive, "#FFD23F"), (ThemeToken.ArmActive, "#FF3B6B"),
        (ThemeToken.SendsOnFader, "#B07CFF"), (ThemeToken.DemoBanner, "#FFB020"), (ThemeToken.Warning, "#FFB020"));

    public static Theme AuroraGlass { get; } = Make("aurora-glass", "Aurora Glass", false,
        (ThemeToken.Background, "#0B1315"), (ThemeToken.Surface, "#12201F"), (ThemeToken.SurfaceRaised, "#1A2D2C"),
        (ThemeToken.StripBody, "#152625"), (ThemeToken.Border, "#2D4A48"), (ThemeToken.BrushedMetal, "#2A3B3A"),
        (ThemeToken.TextPrimary, "#E8F7F4"), (ThemeToken.TextSecondary, "#9CC4BD"),
        (ThemeToken.Accent, "#3EE0B5"), (ThemeToken.AccentText, "#04130F"),
        (ThemeToken.MeterLow, "#3EE0B5"), (ThemeToken.MeterMid, "#E8D44D"), (ThemeToken.MeterHigh, "#FF5C7A"), (ThemeToken.MeterOff, "#1A2B2A"),
        (ThemeToken.FaderTrack, "#050B0B"), (ThemeToken.FaderCap, "#CFE3DF"), (ThemeToken.FaderCapLine, "#0B1315"),
        (ThemeToken.MuteActive, "#FF5C7A"), (ThemeToken.SoloActive, "#FFE066"), (ThemeToken.ArmActive, "#FF3B6B"),
        (ThemeToken.SendsOnFader, "#9D8CFF"), (ThemeToken.DemoBanner, "#FFB020"), (ThemeToken.Warning, "#FFB020"));

    public static Theme CrystalLight { get; } = Make("crystal-light", "Crystal Light", true,
        (ThemeToken.Background, "#E6E9EE"), (ThemeToken.Surface, "#F5F6F8"), (ThemeToken.SurfaceRaised, "#FFFFFF"),
        (ThemeToken.StripBody, "#EEF0F3"), (ThemeToken.Border, "#B9C0CB"), (ThemeToken.BrushedMetal, "#D3D7DE"),
        (ThemeToken.TextPrimary, "#10141A"), (ThemeToken.TextSecondary, "#465061"),
        (ThemeToken.Accent, "#1C64D8"), (ThemeToken.AccentText, "#FFFFFF"),
        (ThemeToken.MeterLow, "#18A058"), (ThemeToken.MeterMid, "#D9A400"), (ThemeToken.MeterHigh, "#D92D2D"), (ThemeToken.MeterOff, "#D5DAE2"),
        (ThemeToken.FaderTrack, "#2A2F38"), (ThemeToken.FaderCap, "#FAFBFC"), (ThemeToken.FaderCapLine, "#10141A"),
        (ThemeToken.MuteActive, "#D92D2D"), (ThemeToken.SoloActive, "#C99200"), (ThemeToken.ArmActive, "#C2185B"),
        (ThemeToken.SendsOnFader, "#7A3FD1"), (ThemeToken.DemoBanner, "#B86E00"), (ThemeToken.Warning, "#B86E00"));

    public static Theme CyberPulse { get; } = Make("cyber-pulse", "Cyber Pulse", false,
        (ThemeToken.Background, "#0B0714"), (ThemeToken.Surface, "#140E22"), (ThemeToken.SurfaceRaised, "#1E1631"),
        (ThemeToken.StripBody, "#18112A"), (ThemeToken.Border, "#3A2A5E"), (ThemeToken.BrushedMetal, "#2C2440"),
        (ThemeToken.TextPrimary, "#F3EEFF"), (ThemeToken.TextSecondary, "#B6A8DA"),
        (ThemeToken.Accent, "#FF3D9A"), (ThemeToken.AccentText, "#16020B"),
        (ThemeToken.MeterLow, "#22D3EE"), (ThemeToken.MeterMid, "#F7E04B"), (ThemeToken.MeterHigh, "#FF3D6E"), (ThemeToken.MeterOff, "#1E1631"),
        (ThemeToken.FaderTrack, "#05030A"), (ThemeToken.FaderCap, "#E4DDF5"), (ThemeToken.FaderCapLine, "#0B0714"),
        (ThemeToken.MuteActive, "#FF4F6D"), (ThemeToken.SoloActive, "#FFE14D"), (ThemeToken.ArmActive, "#FF3D9A"),
        (ThemeToken.SendsOnFader, "#8B7BFF"), (ThemeToken.DemoBanner, "#FFB020"), (ThemeToken.Warning, "#FFB020"));

    public static IReadOnlyList<Theme> All { get; } = [ConsoleV2, Relay, MidnightBlue, ObsidianBlack, AuroraGlass, CrystalLight, CyberPulse];

    public static Theme Find(string? id) => All.FirstOrDefault(t => t.Id == id) ?? ConsoleV2;
}
