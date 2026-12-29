namespace GdlStudio.Core.Session;

/// <summary>
/// GAS-Standardaufbau (Masterplan Kap. 14): 2 Hardware-Eingänge, 11 virtuelle Eingänge, Subgroups,
/// interne AUX/FX-Busse, VCAs und 11 Ausgangsrollen (2 physisch, 9 virtuell inkl. AUX 1–5 OUT).
/// Konservatives Default-Routing: Mikrofon nicht auf Monitor, Musik nicht auf VOD, Voice nicht zurück an
/// Chat Mic, neue Quellen (Stream In, AUX IN) und AUX OUT ohne öffentliche Routen.
/// </summary>
public static class DefaultSession
{
    /// <summary>Interne AUX-Busse (Send/Return, frei auf ein Gerät legbar) – getrennt von AUX IN/OUT.</summary>
    /// <summary>GAS-Standard: AUX 1–5 als Eingänge, Busse und Ausgänge (Masterplan, vom Nutzer so festgelegt).</summary>
    public const int AuxBusCount = 5;

    // Segoe Fluent Icons
    internal const string IconSystem = "\uE7F4", IconGame = "\uE7FC", IconMusic = "\uE8D6", IconChat = "\uE8BD",
        IconBrowser = "\uE774", IconMedia = "\uE714", IconMic = "\uE720", IconBoard = "\uE8A9", IconAux = "\uE8F4",
        IconGroup = "\uE902", IconHeadphones = "\uE7F6", IconSpeaker = "\uE995", IconStream = "\uE93E",
        IconRecord = "\uE7C8", IconVod = "\uE8B2", IconFx = "\uE9E9", IconVca = "\uE9F5";

    /// <summary>Die 11 virtuellen Standard-Eingänge in Anzeige-Reihenfolge (Rolle, Name, Icon).</summary>
    public static readonly IReadOnlyList<(string Role, string Name, string Icon)> VirtualInputLayout =
    [
        (GasRoles.System, "System", IconSystem),
        (GasRoles.Game, "Game", IconGame),
        (GasRoles.Voice, "Voice", IconChat),
        (GasRoles.Media, "Media", IconMusic),
        (GasRoles.Browser, "Browser", IconBrowser),
        (GasRoles.StreamIn, "Stream In", IconStream),
        .. Enumerable.Range(1, GasRoles.AuxCount).Select(i => (GasRoles.AuxIn(i), $"AUX {i} IN", IconAux)),
    ];

    /// <summary>Die 11 Standard-Ausgangsrollen in Anzeige-Reihenfolge.</summary>
    public static readonly IReadOnlyList<(string Role, string Name, string Icon)> OutputLayout =
    [
        (GasRoles.Monitor, "MAIN", IconHeadphones),
        (GasRoles.Speakers, "Speakers", IconSpeaker),
        (GasRoles.Stream, "Stream", IconStream),
        (GasRoles.Recording, "Recording", IconRecord),
        (GasRoles.ChatMic, "Chat Mic", IconMic),
        (GasRoles.Vod, "VOD", IconVod),
        .. Enumerable.Range(1, GasRoles.AuxCount).Select(i => (GasRoles.AuxOut(i), $"AUX {i} OUT", IconAux)),
    ];

    public static string ColorFor(string role) => role switch
    {
        GasRoles.Mic1 => "#FF4F4F",
        GasRoles.Mic2 => "#FF7A59",
        GasRoles.System => "#8FA3BF",
        GasRoles.Game => "#4A90FF",
        GasRoles.Voice => "#3EE0B5",
        GasRoles.Media => "#B07CFF",
        GasRoles.Browser => "#FF8A3D",
        GasRoles.StreamIn => "#FF5C9A",
        GasRoles.Monitor or GasRoles.Speakers => "#E9EEF7",
        GasRoles.Stream => "#FF3D9A",
        GasRoles.Recording => "#FF5A5A",
        GasRoles.ChatMic => "#3EE0B5",
        GasRoles.Vod => "#F3C93B",
        _ when role.StartsWith("auxin", StringComparison.Ordinal) => "#7F8C9F",
        _ when role.StartsWith("auxout", StringComparison.Ordinal) => "#22D3EE",
        _ => "#4A90FF",
    };

    /// <summary>Standard-Ausgangsbindung einer Ausgangsrolle (Monitor → Windows-Standard, virtuell → Einspeisung).</summary>
    public static void BindOutput(StripModel st)
    {
        if (st.Role == GasRoles.Monitor)
        {
            st.OutputBinding = "render:default";
            st.Output = "Windows-Standardgerät";
        }
        else if (GasRoles.VirtualOutputFeeds.TryGetValue(st.Role, out var feed))
        {
            st.OutputBinding = feed;
            st.Output = GasRoles.VirtualOutputDevices[st.Role];
        }
        else
        {
            st.Output = "nicht zugewiesen";
        }
    }

    /// <summary>
    /// Ergänzt interne AUX-Busse bis 10 (AUX 1–10, Ausgang frei wählbar) hinter dem letzten AUX- bzw.
    /// Subgroup-Bus. Vorhandene Busse (auch umbenannte) zählen mit und bleiben unverändert.
    /// </summary>
    public static int EnsureAuxBuses(SessionModel session)
    {
        int added = 0;
        var existing = session.Strips.Count(x => x.Kind == StripKind.Aux);
        for (int n = existing + 1; n <= AuxBusCount; ++n)
        {
            var name = $"AUX {n}";
            while (session.Strips.Any(x => x.Name == name)) name += "'";
            var anchor = session.Strips.FindLastIndex(x => x.Kind == StripKind.Aux);
            if (anchor < 0) anchor = session.Strips.FindLastIndex(x => x.Kind is StripKind.Subgroup or StripKind.Input);
            session.Strips.Insert(anchor + 1, new StripModel { Kind = StripKind.Aux, Name = name, ColorHex = "#22D3EE", Icon = IconAux, Output = "nicht zugewiesen" });
            ++added;
        }
        return added;
    }

    /// <summary>
    /// Bindet Kanäle ohne Zuordnung an ihr Standardgerät: virtuelle Eingänge an "GAS … IN" (nur wenn die
    /// angezeigte Quelle noch das Standardgerät ist – "Keine Quelle" bleibt), virtuelle Ausgänge an ihre
    /// Einspeisung. Bestehende Zuordnungen bleiben.
    /// </summary>
    public static int ApplyDefaultBindings(SessionModel session)
    {
        int changed = 0;
        foreach (var st in session.Strips)
        {
            if (st.Kind == StripKind.Master && st.OutputBinding.Length == 0 && GasRoles.VirtualOutputFeeds.TryGetValue(st.Role, out var feed))
            {
                st.OutputBinding = feed;  // ohne GAS-Treiber läuft der Bus ins Leere – unhörbar, kein Fehler
                ++changed;
                continue;
            }
            if (st.Kind != StripKind.Input || st.InputBinding.Length > 0) continue;
            if (GasRoles.VirtualInputDevices.TryGetValue(st.Role, out var dev) && st.Source == dev)
            {
                st.InputBinding = "loopback:" + dev;
                ++changed;
            }
        }
        return changed;
    }

    public static SessionModel Create()
    {
        var s = new SessionModel();
        StripModel Add(StripKind kind, string name, string role, string icon, bool stereo = true, string? color = null)
        {
            var strip = new StripModel { Kind = kind, Name = name, Role = role, ColorHex = color ?? ColorFor(role), Icon = icon, Stereo = stereo };
            s.Strips.Add(strip);
            return strip;
        }
        void Route(StripModel src, StripModel dst) => s.Routes.Add(new RouteModel { Source = src.Id, Target = dst.Id });

        // Hardware-Eingänge
        var mic1 = Add(StripKind.Input, "Mic 1", GasRoles.Mic1, IconMic, stereo: false);
        mic1.Source = "Windows-Standardmikrofon";
        mic1.InputBinding = "capture:default";
        var mic2 = Add(StripKind.Input, "Mic 2", GasRoles.Mic2, IconMic, stereo: false);
        mic2.Source = "Mikrofon (nicht zugewiesen)";

        // 11 virtuelle Eingänge
        var inputs = new Dictionary<string, StripModel>();
        foreach (var (role, name, icon) in VirtualInputLayout)
        {
            var st = Add(StripKind.Input, name, role, icon);
            st.Source = GasRoles.VirtualInputDevices[role];
            inputs[role] = st;
        }
        ApplyDefaultBindings(s);

        // Subgroups (echte Audiosummen)
        var gGaming = Add(StripKind.Subgroup, "Gaming", "", IconGroup, color: "#4A90FF");
        var gVoice = Add(StripKind.Subgroup, "Voice Group", "", IconGroup, color: "#3EE0B5");
        var gMusic = Add(StripKind.Subgroup, "Music", "", IconGroup, color: "#B07CFF");
        var gMedia = Add(StripKind.Subgroup, "Media", "", IconGroup, color: "#FF5C9A");
        var gMics = Add(StripKind.Subgroup, "Microphones", "", IconGroup, color: "#FF4F4F");
        var gSystem = Add(StripKind.Subgroup, "System", "", IconGroup, color: "#8FA3BF");

        // Interne AUX-Busse und FX (standardmäßig ungeroutet)
        for (int i = 1; i <= AuxBusCount; ++i) Add(StripKind.Aux, $"AUX {i}", "", IconAux, color: "#22D3EE").Output = "nicht zugewiesen";
        Add(StripKind.Fx, "FX 1", "", IconFx, color: "#9D8CFF");

        // 11 Ausgangsrollen
        var outs = new Dictionary<string, StripModel>();
        foreach (var (role, name, icon) in OutputLayout)
        {
            var st = Add(StripKind.Master, name, role, icon);
            BindOutput(st);
            outs[role] = st;
        }
        var monitor = outs[GasRoles.Monitor];
        var stream = outs[GasRoles.Stream];
        var recording = outs[GasRoles.Recording];
        var chatMic = outs[GasRoles.ChatMic];
        var vod = outs[GasRoles.Vod];

        // VCA
        var vcaGame = Add(StripKind.Vca, "VCA Game+Voice", "", IconVca, color: "#FFB020");
        vcaGame.VcaMembers.AddRange([inputs[GasRoles.Game].Id, inputs[GasRoles.Voice].Id]);
        var vcaMics = Add(StripKind.Vca, "VCA Mics", "", IconVca, color: "#FFB020");
        vcaMics.VcaMembers.AddRange([mic1.Id, mic2.Id]);

        // Eingänge → Subgroups
        Route(inputs[GasRoles.System], gSystem);
        Route(inputs[GasRoles.Game], gGaming);
        Route(inputs[GasRoles.Voice], gVoice);
        Route(inputs[GasRoles.Media], gMusic);
        Route(inputs[GasRoles.Browser], gMedia);
        Route(mic1, gMics);
        Route(mic2, gMics);
        // Stream In (Wiedergabe einer Streaming-App) nur privat abhören – nie automatisch in den Stream.
        Route(inputs[GasRoles.StreamIn], monitor);

        // Subgroups → Ausgänge (konservativ)
        foreach (var m in new[] { monitor, stream, recording, vod }) Route(gGaming, m);
        foreach (var m in new[] { monitor, stream, recording, vod }) Route(gVoice, m);    // nie Chat Mic (Mix-minus)
        foreach (var m in new[] { monitor, stream, recording }) Route(gMusic, m);         // nie VOD
        foreach (var m in new[] { monitor, stream, recording, vod }) Route(gMedia, m);
        foreach (var m in new[] { stream, recording, vod, chatMic }) Route(gMics, m);     // nie Monitor (Sidetone separat)
        Route(gSystem, monitor);                                                          // Systemklänge nur lokal

        return s;
    }
}
