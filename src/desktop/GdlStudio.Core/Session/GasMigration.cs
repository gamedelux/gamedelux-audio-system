namespace GdlStudio.Core.Session;

/// <summary>Ergebnis einer Profil-Migration (für Protokoll und Hinweis an den Benutzer).</summary>
public sealed record MigrationReport(IReadOnlyList<string> Changes)
{
    public bool Changed => Changes.Count > 0;
}

/// <summary>
/// Hebt ältere Profile auf den GAS-Standard (Masterplan Kap. 2, 14). Idempotent: ein zweiter Lauf
/// ändert nichts. Regeln:
///  - Rollen werden anhand der bisherigen Standardnamen vergeben; IDs, Routing, Pegel bleiben.
///  - Standardnamen werden umbenannt (Chat → Voice, Headphones → Monitor …), eigene Namen nie.
///  - Bindungen an alte GDL-Geräte werden auf die GAS-Nachfolger umgestellt; andere Bindungen
///    (Voicemeeter, Programme, Mikrofone) bleiben unverändert.
///  - Fehlende Standardkanäle werden ergänzt, ohne neue öffentliche Routen anzulegen.
///  - Nichts wird gelöscht: ältere Kanäle wie Music, Soundboard, AUX Input 6–10 bleiben.
/// </summary>
public static class GasMigration
{
    public static MigrationReport Upgrade(SessionModel s)
    {
        var log = new List<string>();

        // 1) Rollen für bekannte Standardkanäle (nur Kanäle ohne Rolle, je Rolle höchstens einer).
        void Assign(StripKind kind, string name, string role, string? newName = null)
        {
            if (s.FindRole(role) is not null) return;
            var st = s.Strips.FirstOrDefault(x => x.Kind == kind && x.Role.Length == 0 && x.Name == name);
            if (st is null) return;
            st.Role = role;
            if (newName is not null && st.Name != newName)
            {
                log.Add($"\"{st.Name}\" heißt jetzt \"{newName}\"");
                st.Name = newName;
            }
        }
        Assign(StripKind.Input, "Mic 1", GasRoles.Mic1);
        Assign(StripKind.Input, "Mic 2", GasRoles.Mic2);
        Assign(StripKind.Input, "System", GasRoles.System);
        Assign(StripKind.Input, "Chat", GasRoles.Voice, "Voice");
        Assign(StripKind.Input, "Voice", GasRoles.Voice);
        Assign(StripKind.Input, "Gaming", GasRoles.Game, "Game");
        Assign(StripKind.Input, "Game", GasRoles.Game);
        Assign(StripKind.Input, "Media", GasRoles.Media);
        Assign(StripKind.Input, "Browser", GasRoles.Browser);
        Assign(StripKind.Input, "Stream In", GasRoles.StreamIn);
        Assign(StripKind.Input, "Music", GasRoles.LegacyMusic);
        Assign(StripKind.Input, "Soundboard", GasRoles.LegacySoundboard);
        for (int i = 1; i <= GasRoles.AuxCount; ++i)
        {
            Assign(StripKind.Input, $"AUX Input {i}", GasRoles.AuxIn(i), $"AUX {i} IN");
            Assign(StripKind.Input, $"AUX {i} IN", GasRoles.AuxIn(i));
        }
        Assign(StripKind.Master, "Headphones", GasRoles.Monitor, "MAIN");
        Assign(StripKind.Master, "Monitor", GasRoles.Monitor, "MAIN");
        Assign(StripKind.Master, "MAIN", GasRoles.Monitor);
        Assign(StripKind.Master, "Main", GasRoles.Monitor);
        Assign(StripKind.Master, "Speakers", GasRoles.Speakers);
        Assign(StripKind.Master, "Stream", GasRoles.Stream);
        Assign(StripKind.Master, "Recording", GasRoles.Recording);
        Assign(StripKind.Master, "Chat Mic", GasRoles.ChatMic);
        Assign(StripKind.Master, "VOD", GasRoles.Vod);
        for (int i = 1; i <= GasRoles.AuxCount; ++i) Assign(StripKind.Master, $"AUX {i} OUT", GasRoles.AuxOut(i));

        // 2) Bindungen an alte GDL-Geräte → GAS-Geräte (nur exakt bekannte Namen).
        foreach (var st in s.Strips.Where(x => x.Kind == StripKind.Input))
        {
            if (!st.InputBinding.StartsWith("loopback:", StringComparison.Ordinal)) continue;
            var dev = st.InputBinding["loopback:".Length..];
            if (!GasRoles.LegacyDeviceMap.TryGetValue(dev, out var gas)) continue;
            st.InputBinding = "loopback:" + gas;
            if (st.Source == dev) st.Source = gas;
            log.Add($"\"{st.Name}\": Gerät \"{dev}\" → \"{gas}\"");
        }

        // 3) Fehlende Standard-Eingänge ergänzen (hinter dem letzten Eingang, ohne Routen).
        foreach (var (role, name, icon) in DefaultSession.VirtualInputLayout)
        {
            if (s.FindRole(role) is not null) continue;
            var st = new StripModel
            {
                Kind = StripKind.Input, Name = name, Role = role, Icon = icon, ColorHex = DefaultSession.ColorFor(role),
                Source = GasRoles.VirtualInputDevices[role], InputBinding = "loopback:" + GasRoles.VirtualInputDevices[role],
            };
            s.Strips.Insert(s.Strips.FindLastIndex(x => x.Kind == StripKind.Input) + 1, st);
            log.Add($"Eingang \"{name}\" ergänzt");
        }

        // 4) Fehlende Standard-Ausgänge ergänzen (ans Ende, ohne Routen – keine neue öffentliche Route).
        foreach (var (role, name, icon) in DefaultSession.OutputLayout)
        {
            if (s.FindRole(role) is not null) continue;
            var st = new StripModel { Kind = StripKind.Master, Name = name, Role = role, Icon = icon, ColorHex = DefaultSession.ColorFor(role) };
            DefaultSession.BindOutput(st);
            s.Strips.Add(st);
            log.Add($"Ausgang \"{name}\" ergänzt");
        }

        // 5) Virtuelle Ausgänge ohne Bindung an ihre Einspeisung binden.
        foreach (var st in s.Strips.Where(x => x.Kind == StripKind.Master && x.OutputBinding.Length == 0))
        {
            if (GasRoles.VirtualOutputFeeds.TryGetValue(st.Role, out var feed))
            {
                st.OutputBinding = feed;
                st.Output = GasRoles.VirtualOutputDevices[st.Role];
            }
        }
        // Ausgangsbeschriftung alter Profile ("GDL Stream" …) auf den GAS-Gerätenamen.
        foreach (var st in s.Strips.Where(x => x.Kind == StripKind.Master && x.Output.StartsWith("GDL ", StringComparison.Ordinal)))
            if (GasRoles.VirtualOutputDevices.TryGetValue(st.Role, out var dev)) st.Output = dev;

        // 6) Nur noch AUX 1–5: alte AUX-Eingänge 6–10 und AUX-Busse ab dem sechsten entfallen samt Routen.
        //    Die vorherige Sitzung liegt als Sicherung daneben (SessionStore, Schemawechsel).
        static int AuxNumber(string text, string prefix) =>
            text.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(text[prefix.Length..].Trim(), out var n) ? n : 0;
        foreach (var st in s.Strips.Where(x => x.Kind == StripKind.Input && x.Role.Length == 0 &&
                     (AuxNumber(x.Name, "AUX Input ") > GasRoles.AuxCount || AuxNumber(x.InputBinding, "loopback:GDL AUX ") > GasRoles.AuxCount)).ToList())
        {
            s.Remove(st.Id);
            log.Add($"„{st.Name}“ entfernt (nur noch AUX 1–5)");
        }
        foreach (var st in s.Strips.Where(x => x.Kind == StripKind.Aux).Skip(GasRoles.AuxCount).ToList())
        {
            s.Remove(st.Id);
            log.Add($"AUX-Bus „{st.Name}“ entfernt (nur noch AUX 1–5)");
        }

        return new MigrationReport(log);
    }
}
