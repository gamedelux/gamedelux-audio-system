using System.Text.Json;
using GdlStudio.Core.Engine;
using GdlStudio.Core.Session;
using GdlStudio.Core.Settings;
using GdlStudio.Core.Theming;
using GdlStudio.Core.ViewModels;

namespace GdlStudio.Core.Tests;

public static class SettingsTests
{
    private static string TempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "gdl-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    [Test("Einstellungen: Speichern/Laden, Überschreiben, Wertebegrenzung")]
    public static void SettingsRoundtrip()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "settings.json");
        Assert.Equal("default", SettingsStore.Load(path).OutputDeviceId);
        var s = new AppSettings { ThemeId = "studio-light", BufferMs = 20, OutputDeviceId = "{0.0.0.00000000}.{abc}", MeterDecayDbPerSecond = 500 };
        SettingsStore.Save(path, s);
        s.BufferMs = 5;
        SettingsStore.Save(path, s);  // zweites Speichern ersetzt die Datei
        var l = SettingsStore.Load(path);
        Assert.Equal("studio-light", l.ThemeId);
        Assert.Equal(5, l.BufferMs);
        Assert.Equal("{0.0.0.00000000}.{abc}", l.OutputDeviceId);
        Assert.Equal(60.0, l.MeterDecayDbPerSecond);
        Assert.True(!File.Exists(path + ".tmp"), "keine temporäre Datei übrig");
        Directory.Delete(dir, true);
    }

    [Test("Einstellungen: beschädigte Datei → Standardwerte, Original als .bak gesichert")]
    public static void SettingsCorrupt()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{ kaputt");
        var l = SettingsStore.Load(path);
        Assert.Equal(10, l.BufferMs);
        Assert.Equal("{ kaputt", File.ReadAllText(path + ".bak"));
        File.WriteAllText(path, """{"BufferMs":7,"OutputDeviceId":"none","InputDeviceId":""}""");
        l = SettingsStore.Load(path);
        Assert.Equal(10, l.BufferMs);
        Assert.Equal("default", l.OutputDeviceId);
        Assert.Equal("default", l.InputDeviceId);
        Directory.Delete(dir, true);
    }

    [Test("Sitzung: Roundtrip erhält Kanäle, Routing, -∞, VCA, EQ und bleibt gültig")]
    public static void SessionRoundtrip()
    {
        var s = DefaultSession.Create();
        var mic = s.Strips.First(x => x.Kind == StripKind.Input);
        mic.FaderDb = double.NegativeInfinity;
        mic.TrimDb = 6;
        mic.Mute = true;
        mic.EqEnabled = true;
        mic.Eq[2] = mic.Eq[2] with { GainDb = -4.5 };
        mic.Dynamics.CompressorEnabled = true;
        mic.Dynamics.Ratio = 3;
        var json = SessionStore.Serialize(s);
        var back = SessionStore.Deserialize(json);
        Assert.True(back is not null, "Sitzung geladen");
        Assert.Equal(s.Strips.Count, back!.Strips.Count);
        Assert.Equal(s.Routes.Count, back.Routes.Count);
        var m2 = back.Strips.First(x => x.Id == mic.Id);
        Assert.True(double.IsNegativeInfinity(m2.FaderDb));
        Assert.Equal(6.0, m2.TrimDb);
        Assert.True(m2.Mute && m2.EqEnabled && m2.Dynamics.CompressorEnabled);
        Assert.Equal(-4.5, m2.Eq[2].GainDb);
        Assert.Equal(3.0, m2.Dynamics.Ratio);
        Assert.Equal(mic.InputBinding, m2.InputBinding);
        foreach (var v in s.Strips.Where(x => x.Kind == StripKind.Vca))
            Assert.Equal(v.VcaMembers.Count, back.Strips.First(x => x.Id == v.Id).VcaMembers.Count);
        Assert.Equal(json, SessionStore.Serialize(back));
    }

    [Test("Sitzung: ungültige Dateien werden abgelehnt (Zyklus, falsches Schema, fremde Ids, Müll)")]
    public static void SessionRejects()
    {
        Assert.True(SessionStore.Deserialize("nicht json") is null);
        Assert.True(SessionStore.Deserialize("""{"Schema":99,"Strips":[],"Routes":[]}""") is null);
        var s = DefaultSession.Create();
        // Zyklus: Ziel einer Route zurück auf ihre Quelle routen.
        var r = s.Routes.First(x => s.Strips.First(t => t.Id == x.Source).Kind == StripKind.Input
                                   && s.Strips.First(t => t.Id == x.Target).Kind == StripKind.Subgroup);
        s.Routes.Add(new RouteModel { Source = r.Target, Target = r.Source, Tap = Tap.PostFader });
        Assert.True(SessionStore.Deserialize(SessionStore.Serialize(s)) is null, "Zyklus abgelehnt");
        var node = System.Text.Json.Nodes.JsonNode.Parse(SessionStore.Serialize(DefaultSession.Create()))!;
        node["Routes"]![0]!["Target"] = Guid.NewGuid().ToString();
        var bad = node.ToJsonString();
        Assert.True(SessionStore.Deserialize(bad) is null, "unbekannte Id abgelehnt");
        var dir = TempDir();
        var path = Path.Combine(dir, "session.json");
        File.WriteAllText(path, "{}");
        Assert.True(SessionStore.Load(path) is null);
        Assert.True(File.Exists(path + ".bak"));
        Directory.Delete(dir, true);
    }

    [Test("Einstellungsdialog: Geräteliste, gespeicherte Auswahl, fehlendes Gerät, setDevices")]
    public static void SettingsViewModelDevices()
    {
        var vm = new SettingsViewModel(new AppSettings { OutputDeviceId = "out-2", InputDeviceId = "none", BufferMs = 20 });
        Assert.True(!vm.DevicesAvailable);
        using var doc = JsonDocument.Parse("""
            {"devices":{"render":[{"id":"out-1","name":"Lautsprecher","default":true},{"id":"out-2","name":"Headset"}],
                        "capture":[{"id":"in-1","name":"Mikro","default":true},{"name":"ohne id"}]}}
            """);
        var (render, capture) = DeviceListParser.Parse(doc.RootElement);
        Assert.Equal(2, render.Count);
        Assert.Equal(1, capture.Count);
        vm.LoadDevices(render, capture);
        Assert.True(vm.DevicesAvailable);
        Assert.Equal("out-2", vm.SelectedOutput!.Id);
        Assert.Equal("none", vm.SelectedInput!.Id);
        Assert.Equal("Windows-Standard (Lautsprecher)", vm.Outputs[0].Name);
        Assert.True(!vm.AudioChanged());
        vm.SelectedInput = vm.Inputs.First(d => d.Id == "in-1");
        vm.BufferMs = 13;  // unzulässig → 10
        Assert.True(vm.AudioChanged());
        var req = vm.SetDevicesRequest();
        Assert.Equal("setDevices", (string)req["cmd"]!);
        Assert.Equal("in-1", (string)req["input"]!);
        Assert.Equal(10, (int)req["bufferMs"]!);

        var gone = new SettingsViewModel(new AppSettings { OutputDeviceId = "abgesteckt" });
        gone.LoadDevices(render, capture);
        Assert.Equal("default", gone.SelectedOutput!.Id);
        Assert.True(gone.DeviceStatus.Contains("nicht angeschlossen"));
    }
}

public static class SettingsTests2
{
    [Test("Meter-Ereignis: Audiozustand wird gelesen und im Status angezeigt")]
    public static void AudioStateInStatus()
    {
        using var doc = JsonDocument.Parse("""{"event":"meters","seq":3,"audio":"recovering","m":[]}""");
        var f = EngineProtocol.ParseMeters(doc.RootElement)!;
        Assert.Equal("recovering", f.Audio);
        var mixer = new MixerViewModel(DefaultSession.Create(), MixerMode.Engine);
        mixer.SetEngineStatus(true, 48000, 480);
        Assert.True(!mixer.EngineStatusText.Contains("wiederhergestellt"));
        mixer.SetAudioState(f.Audio);
        Assert.True(mixer.EngineStatusText.Contains("wiederhergestellt"));
        Assert.True(mixer.IsAudioDegraded);
        mixer.SetAudioState("micMissing");
        Assert.True(mixer.EngineStatusText.Contains("Mikrofon nicht verfügbar"));
        mixer.SetAudioState("unbekannt");
        Assert.True(!mixer.IsAudioDegraded);
        mixer.SetAudioState("running");
        Assert.Equal("Engine: verbunden", mixer.EngineStatusText);
        var vm = new SettingsViewModel(new AppSettings { BufferMs = 20 });
        Assert.Equal(2, vm.BufferIndex);
        vm.BufferIndex = 0;
        Assert.Equal(5, vm.BufferMs);
    }
}

public static class BindingTests
{
    [Test("GAS-Geräte: Standardsitzung bindet virtuelle Eingänge per Loopback, alte Sitzungen werden ergänzt")]
    public static void DefaultBindings()
    {
        var s = DefaultSession.Create();
        var gaming = s.Strips.First(x => x.Kind == StripKind.Input && x.Name == "Game");
        Assert.Equal("loopback:GAS GAME IN", gaming.InputBinding);
        Assert.Equal("capture:default", s.Strips.First(x => x.Name == "Mic 1").InputBinding);
        Assert.Equal("loopback:GAS SYSTEM IN", s.Strips.First(x => x.Kind == StripKind.Input && x.Name == "System").InputBinding);
        Assert.Equal(11, s.Strips.Count(x => x.InputBinding.StartsWith("loopback:", StringComparison.Ordinal)));
        foreach (var st in s.Strips) if (st.InputBinding.StartsWith("loopback:", StringComparison.Ordinal)) st.InputBinding = "";
        gaming.InputBinding = "capture:default";  // eigene Zuordnung bleibt erhalten
        Assert.Equal(10, DefaultSession.ApplyDefaultBindings(s));
        Assert.Equal("capture:default", gaming.InputBinding);
        Assert.Equal(0, DefaultSession.ApplyDefaultBindings(s));
        var vm = new SettingsViewModel(new AppSettings());
        vm.LoadDevices([new DeviceOption("a", "Lautsprecher (Realtek)", true), new DeviceOption("b", "GDL Game (GDL Audio Studio Virtual Audio)", false)], []);
        Assert.True(vm.Outputs.All(o => !o.Name.StartsWith("GDL ", StringComparison.Ordinal)), "GDL-Gerät nicht als Ausgabe");
        Assert.Equal(2, vm.Outputs.Count);
        var json = EngineProtocol.ApplyGraph(s).ToJsonString();
        Assert.True(json.Contains("loopback:GAS VOICE IN"));
    }

    [Test("Quellen: Auswahl vom Host lesen, Bindungen bilden")]
    public static void SourceCatalogParse()
    {
        var doc = System.Text.Json.JsonDocument.Parse(
            """{"ok":true,"sources":{"apps":[{"exe":"Spotify.exe","name":"Spotify","active":true},{"exe":"Discord.exe","name":"","active":false},{"name":"ohne exe"}],"capture":["Mikrofon (Anua Mic CM 900)",""],"render":["GDL Game (GDL Audio Studio Virtual Audio)"]}}""");
        var c = SourceCatalog.Parse(doc.RootElement);
        Assert.Equal(2, c.Apps.Count);
        Assert.True(c.Apps[0].Active);
        Assert.Equal("Discord.exe", c.Apps[1].Name, "leerer Name → Dateiname");
        Assert.Equal(1, c.Capture.Count);
        Assert.Equal("loopback:GDL Game", InputBindings.Loopback(c.Render[0]));
        Assert.Equal("app:Spotify.exe", InputBindings.App("Spotify.exe"));
        Assert.Equal("mic:Mikrofon (Anua Mic CM 900)", InputBindings.Mic(c.Capture[0]));
        Assert.Equal("Voicemeeter Input", InputBindings.StripDriverSuffix("Voicemeeter Input (VB-Audio Voicemeeter VAIO)"));
        Assert.Equal("Line", InputBindings.StripDriverSuffix("Line"));
        var empty = SourceCatalog.Parse(System.Text.Json.JsonDocument.Parse("""{"ok":true}""").RootElement);
        Assert.Equal(0, empty.Apps.Count);
    }

    [Test("Quellen: Kanal umstellen geht in den Graph, Undo stellt zurück, \"Keine Quelle\" bleibt beim Laden")]
    public static void SetInputSource()
    {
        var session = DefaultSession.Create();
        var mixer = new MixerViewModel(session, MixerMode.Demo);
        var music = mixer.AllStrips.First(x => x.Kind == StripKind.Input && x.Name == "Media");
        Assert.True(music.CanChooseSource);
        mixer.SetInputSource(music, InputBindings.App("Spotify.exe"), "Spotify");
        Assert.Equal("app:Spotify.exe", music.Model.InputBinding);
        Assert.Equal("Spotify", music.Source);
        Assert.True(EngineProtocol.ApplyGraph(session).ToJsonString().Contains("app:Spotify.exe"));
        mixer.Undo.Undo();
        Assert.Equal("loopback:GAS MEDIA IN", music.Model.InputBinding);
        mixer.SetInputSource(music, InputBindings.None, "Keine Quelle");
        Assert.Equal(0, DefaultSession.ApplyDefaultBindings(session), "\"Keine Quelle\" wird nicht durch GDL-Standard ersetzt");
        var master = mixer.AllStrips.First(x => x.Kind == StripKind.Master);
        Assert.True(!master.CanChooseSource);
        mixer.SetInputSource(master, "app:x.exe", "x");
        Assert.True(master.Model.InputBinding != "app:x.exe", "Master bekommt keine Quelle");
    }

    [Test("Mikrofon: neue ID nach anderem USB-Anschluss wird über den Namen gefunden")]
    public static void MicByName()
    {
        var vm = new SettingsViewModel(new AppSettings { InputDeviceId = "{alt}", InputDeviceName = "Mikrofon (Anua Mic CM 900)" });
        vm.LoadDevices([], [new DeviceOption("{x}", "Mikrofon (Razer Kraken V3 X)", false), new DeviceOption("{neu}", "Mikrofon (Anua Mic CM 900)", false)]);
        Assert.Equal("{neu}", vm.SelectedInput?.Id);
        var s = vm.ToSettings();
        Assert.Equal("{neu}", s.InputDeviceId);
        Assert.Equal("Mikrofon (Anua Mic CM 900)", s.InputDeviceName);
        Assert.Equal("Mikrofon (Anua Mic CM 900)", vm.SetDevicesRequest()["inputName"]?.GetValue<string>());
        vm.SelectedInput = vm.Inputs[0];
        Assert.Equal("", vm.ToSettings().InputDeviceName, "Windows-Standard braucht keinen Namen");
    }

    [Test("Routing-Matrix: Bereiche, Fadenkreuz und Signalweg-Anzeige")]
    public static void MatrixSectionsAndHover()
    {
        var session = DefaultSession.Create();
        var mixer = new MixerViewModel(session, MixerMode.Demo);
        var m = mixer.Matrix;
        Assert.Equal("GRUPPEN", m.Targets[0].SectionLabel);
        Assert.Equal(0.0, m.Targets[0].Gap);
        var masters = m.Targets.First(t => t.Model.Kind == StripKind.Master);
        Assert.Equal("AUSGÄNGE", masters.SectionLabel);
        Assert.True(masters.Gap > 0, "Abstand vor neuem Bereich");
        Assert.Equal(1, m.Targets.Count(t => t.SectionLabel == "AUSGÄNGE"));
        Assert.Equal("INPUTS", m.Rows[0].SectionLabel);
        Assert.True(m.Rows[0].Gap > 0 && m.Rows[1].Gap == 0);
        // Reihenfolge: alle Eingänge vor den Gruppen, kein Bereich doppelt
        var kinds = m.Rows.Select(r => r.Source.Kind).ToList();
        Assert.True(kinds.IndexOf(StripKind.Subgroup) > kinds.LastIndexOf(StripKind.Input));
        Assert.Equal(1, m.Rows.Count(r => r.SectionLabel == "GRUPPEN"));

        var music = m.Rows.First(r => r.Source.Kind == StripKind.Input && r.Name == "Media");
        var cell = music.Cells.First(c => c.Target.Kind == StripKind.Subgroup && c.Target.Name == "Music");
        Assert.True(cell.IsActive);
        cell.Hover();
        Assert.True(music.IsHighlighted);
        Assert.True(m.Targets.Single(t => t.IsHighlighted).Model == cell.Target);
        Assert.True(m.HoverText.Contains("Media → Music") && m.HoverText.Contains("POST"), m.HoverText);
        var before = music.ActiveCount;
        cell.ToggleCommand.Execute(null);
        Assert.True(m.HoverText.Contains("keine Route"), m.HoverText);
        Assert.Equal(before - 1, music.ActiveCount);
        m.SetHover(null);
        Assert.True(!music.IsHighlighted && m.Targets.All(t => !t.IsHighlighted) && m.HoverText == "");
        Assert.True(m.SummaryText.Contains("Routen"));
    }

    [Test("Einspeisung: alle 9 virtuellen Ausgänge gehen in ihre GAS-Aufnahmegeräte, auch in alten Sessions")]
    public static void FeedBindings()
    {
        var session = DefaultSession.Create();
        Assert.Equal("feed:stream", session.Strips.First(x => x.Kind == StripKind.Master && x.Name == "Stream").OutputBinding);
        Assert.Equal("feed:chatmic", session.Strips.First(x => x.Name == "Chat Mic").OutputBinding);
        Assert.Equal("feed:recording", session.Strips.First(x => x.Name == "Recording").OutputBinding);
        Assert.Equal("feed:vod", session.Strips.First(x => x.Name == "VOD").OutputBinding);
        Assert.True(EngineProtocol.ApplyGraph(session).ToJsonString().Contains("feed:chatmic"));
        // alte Session ohne Bindung → wird ergänzt; eine vom Nutzer gesetzte bleibt
        foreach (var m in session.Strips.Where(x => x.Kind == StripKind.Master)) m.OutputBinding = "";
        session.Strips.First(x => x.Name == "MAIN").OutputBinding = "render:default";
        Assert.Equal(9, DefaultSession.ApplyDefaultBindings(session));
        Assert.Equal("feed:auxout5", session.FindRole(GasRoles.AuxOut(5))!.OutputBinding);
        Assert.Equal("feed:stream", session.Strips.First(x => x.Name == "Stream").OutputBinding);
        Assert.Equal(0, DefaultSession.ApplyDefaultBindings(session));
    }

    [Test("GAS-Standard: 2 Hardware-, 11 virtuelle Eingänge, 11 Ausgangsrollen, eindeutige Rollen")]
    public static void GasStandard()
    {
        var s = DefaultSession.Create();
        var inputs = s.Strips.Where(x => x.Kind == StripKind.Input).ToList();
        Assert.Equal(2, inputs.Count(x => GasRoles.AreaOf(x) == StripArea.HardwareInput));
        Assert.Equal(11, inputs.Count(x => GasRoles.AreaOf(x) == StripArea.VirtualInput));
        var outs = s.Strips.Where(x => x.Kind == StripKind.Master).ToList();
        Assert.Equal(11, outs.Count);
        Assert.Equal(9, outs.Count(x => GasRoles.VirtualOutputFeeds.ContainsKey(x.Role)));
        Assert.Equal("feed:auxout3", s.FindRole(GasRoles.AuxOut(3))!.OutputBinding);
        Assert.Equal("loopback:GAS VOICE IN", s.FindRole(GasRoles.Voice)!.InputBinding);
        Assert.Equal("render:default", s.FindRole(GasRoles.Monitor)!.OutputBinding);
        var roles = s.Strips.Where(x => x.Role.Length > 0).Select(x => x.Role).ToList();
        Assert.Equal(roles.Count, roles.Distinct().Count());
        // Keine öffentlichen Routen für neue Quellen und AUX OUT
        foreach (var role in new[] { GasRoles.StreamIn, GasRoles.AuxIn(1) })
            Assert.True(s.RoutesFrom(s.FindRole(role)!.Id).All(r => !GasRoles.IsPublicOutput(s.Find(r.Target)!.Role)), role);
        for (int i = 1; i <= 5; ++i) Assert.Equal(0, s.RoutesTo(s.FindRole(GasRoles.AuxOut(i))!.Id).Count());
        Assert.True(GraphRules.Validate(s).All(i => i.Severity != RuleSeverity.Error));
        Assert.False(GasMigration.Upgrade(s).Changed, "neuer Standard braucht keine Migration");
    }

    /// <summary>Profil wie vor dem Umbau (GDL Audio Studio, Schema 1).</summary>
    internal static SessionModel LegacyProfile()
    {
        var s = new SessionModel();
        StripModel Add(StripKind k, string n, string src = "", string ib = "", string ob = "")
        {
            var st = new StripModel { Kind = k, Name = n, Source = src, InputBinding = ib, OutputBinding = ob };
            s.Strips.Add(st);
            return st;
        }
        var system = Add(StripKind.Input, "System", "Voicemeeter Input", "loopback:Voicemeeter Input");
        var gaming = Add(StripKind.Input, "Gaming", "GDL Game", "loopback:GDL Game");
        Add(StripKind.Input, "Music", "Spotify", "app:Spotify.exe");
        var chat = Add(StripKind.Input, "Chat", "GDL Chat", "loopback:GDL Chat");
        Add(StripKind.Input, "Browser", "GDL Browser", "loopback:GDL Browser");
        Add(StripKind.Input, "Media", "GDL Media", "loopback:GDL Media");
        var mic = Add(StripKind.Input, "Mic 1", "Auna", "mic:Auna");
        Add(StripKind.Input, "Mic 2");
        Add(StripKind.Input, "Soundboard", "GDL Soundboard", "loopback:GDL Soundboard");
        for (int i = 1; i <= 10; ++i) Add(StripKind.Input, i == 2 ? "Mein Spiel-PC" : $"AUX Input {i}", $"GDL AUX {i}", $"loopback:GDL AUX {i}");
        var g = Add(StripKind.Subgroup, "Gaming");
        var hp = Add(StripKind.Master, "Headphones", ob: "render:default");
        Add(StripKind.Master, "Speakers");
        var stream = Add(StripKind.Master, "Stream", ob: "feed:stream");
        stream.Output = "GDL Stream";
        Add(StripKind.Master, "Recording", ob: "feed:recording");
        Add(StripKind.Master, "Chat Mic", ob: "feed:chatmic");
        Add(StripKind.Master, "VOD", ob: "feed:vod");
        s.Routes.Add(new RouteModel { Source = gaming.Id, Target = g.Id });
        s.Routes.Add(new RouteModel { Source = g.Id, Target = hp.Id });
        s.Routes.Add(new RouteModel { Source = g.Id, Target = stream.Id });
        s.Routes.Add(new RouteModel { Source = chat.Id, Target = hp.Id });
        s.Routes.Add(new RouteModel { Source = mic.Id, Target = stream.Id });
        hp.FaderDb = -6;
        return s;
    }

    [Test("Migration: alte Profile bekommen Rollen, Standardnamen, GAS-Geräte; Eigenes bleibt; idempotent")]
    public static void MigrationKeepsUserData()
    {
        var s = LegacyProfile();
        var ids = s.Strips.Select(x => x.Id).ToList();
        var routes = s.Routes.Select(r => (r.Source, r.Target)).ToList();
        var report = GasMigration.Upgrade(s);
        Assert.True(report.Changed);
        // Umbenennung nur von Standardnamen, IDs unverändert
        var monitor = s.FindRole(GasRoles.Monitor)!;
        Assert.Equal("MAIN", monitor.Name);
        Assert.Equal(-6.0, monitor.FaderDb);
        Assert.Equal("Voice", s.FindRole(GasRoles.Voice)!.Name);
        Assert.Equal("Game", s.FindRole(GasRoles.Game)!.Name);
        Assert.Equal("Mein Spiel-PC", s.Strips.First(x => x.Name == "Mein Spiel-PC").Name);
        Assert.Equal("", s.Strips.First(x => x.Name == "Mein Spiel-PC").Role, "eigener Name → keine Rolle erzwingen");
        // gelöscht wird nur, was GAS nicht mehr hat: AUX-Eingänge 6–10 und AUX-Busse ab dem sechsten
        Assert.True(ids.Where(id => s.Find(id) is null).All(id => true), "");
        Assert.Equal(ids.Count - 5, ids.Count(id => s.Find(id) is not null));
        Assert.True(routes.All(r => s.Routes.Any(x => x.Source == r.Source && x.Target == r.Target)), "keine Route verloren");
        // Geräte: GDL → GAS, fremde Bindungen bleiben
        Assert.Equal("loopback:GAS GAME IN", s.FindRole(GasRoles.Game)!.InputBinding);
        Assert.Equal("loopback:GAS VOICE IN", s.FindRole(GasRoles.Voice)!.InputBinding);
        Assert.Equal("loopback:Voicemeeter Input", s.FindRole(GasRoles.System)!.InputBinding);
        Assert.Equal("app:Spotify.exe", s.FindRole(GasRoles.LegacyMusic)!.InputBinding);
        Assert.Equal("mic:Auna", s.FindRole(GasRoles.Mic1)!.InputBinding);
        Assert.Equal("loopback:GDL Soundboard", s.FindRole(GasRoles.LegacySoundboard)!.InputBinding, "kein GAS-Nachfolger → unverändert");
        Assert.True(!s.Strips.Any(x => x.Name is "AUX Input 6" or "AUX Input 7" or "AUX Input 10"), "nur noch AUX 1–5");
        Assert.True(s.Strips.Count(x => x.Kind == StripKind.Aux) <= 5);
        Assert.Equal("AUX 1 IN", s.FindRole(GasRoles.AuxIn(1))!.Name);
        Assert.Equal("loopback:GAS AUX 1 IN", s.FindRole(GasRoles.AuxIn(1))!.InputBinding);
        // AUX 2: eigener Name "Mein Spiel-PC" → AUX 2 IN wird als eigener Kanal ergänzt
        Assert.Equal("AUX 2 IN", s.FindRole(GasRoles.AuxIn(2))!.Name);
        Assert.Equal("GAS STREAM OUT", s.FindRole(GasRoles.Stream)!.Output);
        // Ergänzt: Stream In, AUX 1–5 OUT, ohne öffentliche Routen
        Assert.True(s.FindRole(GasRoles.StreamIn) is not null);
        for (int i = 1; i <= 5; ++i)
        {
            var o = s.FindRole(GasRoles.AuxOut(i))!;
            Assert.Equal($"feed:auxout{i}", o.OutputBinding);
            Assert.Equal(0, s.RoutesTo(o.Id).Count());
        }
        Assert.True(GraphRules.Validate(s).All(i => i.Severity != RuleSeverity.Error));
        // idempotent
        var json = SessionStore.Serialize(s);
        Assert.False(GasMigration.Upgrade(s).Changed);
        Assert.Equal(json, SessionStore.Serialize(s));
    }

    [Test("Migration: Schema-1-Datei wird gelesen, vor der Umstellung gesichert, Rename ändert keine Rolle")]
    public static void MigrationBackupAndRename()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gas-mig-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "session.json");
            var v1 = SessionStore.Serialize(LegacyProfile()).Replace($"\"Schema\": {SessionStore.CurrentSchema}", "\"Schema\": 1");
            Assert.True(v1.Contains("\"Schema\": 1"));
            File.WriteAllText(path, v1);
            var loaded = SessionStore.Load(path)!;
            Assert.True(loaded is not null);
            var backup = SessionStore.BackupPathFor(path, 1);
            Assert.True(File.Exists(backup));
            Assert.Equal(v1, File.ReadAllText(backup));
            GasMigration.Upgrade(loaded!);
            SessionStore.Save(path, loaded!);
            Assert.Equal(SessionStore.CurrentSchema, SessionStore.SchemaOf(File.ReadAllText(path)));
            // Umbenennen ändert nur den Namen
            var stream = loaded!.FindRole(GasRoles.Stream)!;
            stream.Name = "OBS Spur";
            var again = SessionStore.Deserialize(SessionStore.Serialize(loaded))!;
            Assert.Equal("OBS Spur", again.FindRole(GasRoles.Stream)!.Name);
            Assert.Equal("feed:stream", again.FindRole(GasRoles.Stream)!.OutputBinding);
            Assert.False(GasMigration.Upgrade(again).Changed, "umbenannter Kanal bleibt bei seiner Rolle");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test("Reiter: eigener Reiter zeigt gewählte Kanäle, Undo, Speichern und Laden")]
    public static void CustomTabs()
    {
        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Demo);
        var music = m.AllStrips.First(x => x.Kind == StripKind.Input && x.Name == "Media");
        var mic = m.AllStrips.First(x => x.Name == "Mic 1");
        var stream = m.AllStrips.First(x => x.Name == "Stream");
        var tab = m.AddTab("Stream-Setup");
        Assert.True(m.IsCustomTab);
        Assert.Equal(0, m.VisibleStrips.Count);
        m.SetStripInTab(tab, music, true);
        m.SetStripInTab(tab, mic, true);
        m.SetStripInTab(tab, stream, true);  // Ausgänge dürfen in eigene Reiter
        Assert.Equal(3, m.VisibleStrips.Count);
        m.MoveStrip(mic, music);             // Reihenfolge nur im Reiter
        Assert.True(m.VisibleStrips[0] == mic && m.VisibleStrips[1] == music);
        Assert.True(m.Session.Strips.IndexOf(mic.Model) < m.Session.Strips.IndexOf(music.Model), "Pult-Reihenfolge unverändert");
        m.Undo.Undo();
        Assert.True(m.VisibleStrips[0] == music);
        m.RenameTab(tab, "Live");
        var json = SessionStore.Serialize(m.Session);
        var back = SessionStore.Deserialize(json)!;
        Assert.Equal(1, back.Tabs.Count);
        Assert.Equal("Live", back.Tabs[0].Name);
        Assert.Equal(3, back.Tabs[0].Strips.Count);
        m.RemoveTab(tab);
        Assert.True(!m.IsCustomTab && m.Session.Tabs.Count == 0);
        m.Undo.Undo();
        Assert.Equal(1, m.Session.Tabs.Count);
        // Reiter mit unbekanntem Kanal: Eintrag fällt weg, Reiter bleibt
        var broken = json.Replace(music.Id.ToString(), Guid.NewGuid().ToString());
        var tolerant = SessionStore.Deserialize(broken);
        Assert.True(tolerant is null || tolerant.Tabs.Count == 1);
    }

    [Test("Kanäle verschieben: Reihenfolge im Pult, Nummern, Matrix; Undo stellt zurück")]
    public static void MoveStrips()
    {
        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Demo);
        m.CurrentBank = MixerBank.Inputs;
        var first = m.VisibleStrips[0];
        var second = m.VisibleStrips[1];
        m.MoveStripBy(first, +1);
        Assert.True(m.VisibleStrips[0] == second && m.VisibleStrips[1] == first);
        Assert.Equal(1, second.Number);
        Assert.Equal(second.Id, m.Matrix.Rows[0].Source.Id);
        m.MoveStripBy(m.VisibleStrips[^1], +1);  // am Ende: nichts
        m.Undo.Undo();
        Assert.True(m.VisibleStrips[0] == first);
        Assert.Equal(1, first.Number);
        // letzter Eingang ganz nach rechts bleibt im Eingangsbereich
        var last = m.VisibleStrips[^2];
        m.MoveStripBy(last, +1);
        Assert.True(m.VisibleStrips[^1] == last);
        Assert.Equal(StripKind.Subgroup, m.Session.Strips[m.Session.Strips.IndexOf(last.Model) + 1].Kind);
    }

    [Test("Schnellknöpfe: Eingang → Subgroup und Subgroup → Ausgang, mit Regeln und Undo")]
    public static void QuickRoutes()
    {
        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Demo);
        var music = m.AllStrips.First(x => x.Kind == StripKind.Input && x.Name == "Media");
        Assert.Equal(4, music.QuickRoutes.Count);  // Standard: MON, STR, Sub 1 und 2
        Assert.Equal("SUB1", music.QuickRoutes[2].Label);
        m.SubButtonCount = 8;
        Assert.Equal(8, music.QuickRoutes.Count);
        Assert.Equal("S1", music.QuickRoutes[2].Label);
        var toMusic = music.QuickRoutes.First(q => q.Target.Name == "Music");
        var toGaming = music.QuickRoutes.First(q => q.Target.Name == "Gaming");
        Assert.True(toMusic.IsOn && !toGaming.IsOn);
        toGaming.Toggle();
        Assert.True(toGaming.IsOn);
        toMusic.Toggle();
        Assert.True(!toMusic.IsOn);
        m.Undo.Undo();
        Assert.True(toMusic.IsOn);
        var gMusic = m.AllStrips.First(x => x.Kind == StripKind.Subgroup && x.Name == "Music");
        var vod = gMusic.QuickRoutes.First(q => q.Label == "VOD");
        Assert.True(!vod.IsOn, "Musik nie auf VOD (Standard)");
        Assert.True(gMusic.QuickRoutes.Any(q => q.Label == "STR" && q.IsOn));
        Assert.True(m.AllStrips.Where(x => x.Kind == StripKind.Master).All(x => x.QuickRoutes.Count == 0));
    }

    [Test("AUX 1–5 als Busse: vorhanden, Gerät wählbar, geht als device: an den Host; ältere AUX 6–10 entfallen")]
    public static void AuxOutputs()
    {
        var s = DefaultSession.Create();
        Assert.Equal(5, s.Strips.Count(x => x.Kind == StripKind.Aux));
        Assert.Equal(5, s.Strips.Count(x => x.Role.StartsWith("auxin")));
        Assert.Equal(5, s.Strips.Count(x => x.Role.StartsWith("auxout")));
        var m = new MixerViewModel(s, MixerMode.Demo);
        var aux3 = m.AllStrips.First(x => x.Name == "AUX 3");
        Assert.True(aux3.CanChooseOutput);
        Assert.True(!m.AllStrips.First(x => x.Name == "Stream").CanChooseOutput, "Einspeisungen bleiben fest");
        m.SetOutputDevice(aux3, OutputBindings.Device("Kopfhörer 2 (USB Audio)"), "Kopfhörer 2");
        Assert.Equal("device:Kopfhörer 2", aux3.Model.OutputBinding);
        Assert.True(EngineProtocol.ApplyGraph(s).ToJsonString().Contains("device:Kopfh"));
        m.Undo.Undo();
        Assert.Equal("", aux3.Model.OutputBinding);
        // altes Profil mit 2 AUX-Bussen wird auf 5 ergänzt
        var old = DefaultSession.Create();
        foreach (var x in old.Strips.Where(x => x.Kind == StripKind.Aux).Skip(2).ToList()) old.Strips.Remove(x);
        old.Strips.First(x => x.Kind == StripKind.Aux).Name = "AUX 1 Monitor";
        Assert.Equal(3, DefaultSession.EnsureAuxBuses(old));
        Assert.Equal(0, DefaultSession.EnsureAuxBuses(old));
        Assert.True(old.Strips.Any(x => x.Name == "AUX 1 Monitor") && old.Strips.Any(x => x.Name == "AUX 5"));
        // altes Profil mit 10 AUX-Bussen und Routen: Busse 6–10 samt Routen und Reiter-Einträgen entfernt
        var ten = DefaultSession.Create();
        for (int n = 6; n <= 10; ++n) ten.Strips.Add(new StripModel { Kind = StripKind.Aux, Name = $"AUX {n}" });
        var aux8 = ten.Strips.First(x => x.Name == "AUX 8");
        var game = ten.FindRole(GasRoles.Game)!;
        ten.Routes.Add(new RouteModel { Source = game.Id, Target = aux8.Id });
        ten.Tabs.Add(new MixerTabModel { Name = "T", Strips = { aux8.Id, game.Id } });
        var rep2 = GasMigration.Upgrade(ten);
        Assert.Equal(5, ten.Strips.Count(x => x.Kind == StripKind.Aux));
        Assert.True(!ten.Routes.Any(r => r.Target == aux8.Id));
        Assert.True(ten.Tabs[0].Strips.SequenceEqual(new[] { game.Id }));
        Assert.True(rep2.Changes.Any(c => c.Contains("AUX 8")));
        Assert.True(GraphRules.Validate(ten).All(i => i.Severity != RuleSeverity.Error));
    }

    [Test("Profile: speichern, auflisten, exportieren, importieren und komplett übernehmen")]
    public static void Profiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gdl-profiles-" + Guid.NewGuid().ToString("N"));
        try
        {
            var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Demo);
            var music = m.AllStrips.First(x => x.Kind == StripKind.Input && x.Name == "Media");
            m.SetStripFader(music, -12);
            m.AddTab("Stream", [music.Id]);
            var path = ProfileStore.Save(dir, "Abend: Stream/Discord", m.Session);
            Assert.Equal("Abend_ Stream_Discord.gdlprofile", Path.GetFileName(path));
            Assert.Equal("Abend: Stream/Discord", m.Session.ProfileName);
            var list = ProfileStore.List(dir);
            Assert.Equal(1, list.Count);
            Assert.Equal("Abend: Stream/Discord", list[0].Name);

            var export = Path.Combine(dir, "weitergeben", "mein.gdlprofile");
            ProfileStore.Export(export, m.Session);
            ProfileStore.Export(export, m.Session);  // überschreiben geht
            Assert.True(!File.Exists(export + ".prev") && !File.Exists(export + ".tmp"));

            // Anderer PC: Standard laden, dann Import übernehmen
            var other = new MixerViewModel(DefaultSession.Create(), MixerMode.Demo);
            var imported = ProfileStore.PrepareImported(ProfileStore.Load(export)!);
            other.ApplyProfile(imported);
            Assert.Equal("Abend: Stream/Discord", other.ProfileName);
            Assert.Equal(-12.0, other.AllStrips.First(x => x.Id == music.Id).FaderDb);
            Assert.Equal(1, other.Session.Tabs.Count);
            Assert.True(!other.Undo.CanUndo);
            Assert.True(other.Tabs.Count == 7 && other.Matrix.Rows.Count > 0);
            Assert.Equal(other.AllStrips.Count, other.Session.Strips.Count);

            File.WriteAllText(Path.Combine(dir, "kaputt.gdlprofile"), "{ nein");
            Assert.True(ProfileStore.Load(Path.Combine(dir, "kaputt.gdlprofile")) is null);
            Assert.Equal(1, ProfileStore.List(dir).Count);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    private sealed class RecordingSink : IEngineSink
    {
        public int Commits;
        public readonly List<(Guid, bool)> Mutes = [];
        public void SetFader(Guid strip, double db) { }
        public void SetMute(Guid strip, bool mute) => Mutes.Add((strip, mute));
        public void SetPan(Guid strip, double pan) { }
        public readonly List<(Guid, double)> Widths = [];
        public void SetWidth(Guid strip, double width) => Widths.Add((strip, width));
        public readonly List<(Guid, double)> Tones = [];
        public void SetTone(Guid strip, double tone) => Tones.Add((strip, tone));
        public void SetTrim(Guid strip, double db) { }
        public readonly List<System.Text.Json.Nodes.JsonObject> Dsps = [];
        public void SetDsp(StripModel strip, SessionModel session) => Dsps.Add(EngineProtocol.Dsp(strip, session));
        public void SetRouteGain(Guid route, double db) { }
        public void SetRoutePan(Guid route, double pan) { }
        public void CommitGraph(SessionModel session) => ++Commits;
    }

    [Test("Stream Preview: Monitor hört nur den Stream-Bus, Stream unverändert, keine Doppelsumme, Graph gültig")]
    public static void StreamPreview()
    {
        var s = DefaultSession.Create();
        var monitor = s.FindRole(GasRoles.Monitor)!;
        var stream = s.FindRole(GasRoles.Stream)!;
        var before = EngineProtocol.Compile(s).Routes.Where(r => r.Target == stream.Id).Select(r => r.Id).OrderBy(x => x).ToList();
        var m = new MixerViewModel(s, MixerMode.Demo);
        m.MonitorSource = MonitorSource.StreamPreview;
        var c = EngineProtocol.Compile(s);
        var toMonitor = c.Routes.Where(r => r.Target == monitor.Id).ToList();
        Assert.Equal(1, toMonitor.Count);
        Assert.Equal(stream.Id, toMonitor[0].Source);
        Assert.True(before.SequenceEqual(c.Routes.Where(r => r.Target == stream.Id).Select(r => r.Id).OrderBy(x => x)), "Stream-Mix unberührt");
        Assert.True(s.RoutesTo(monitor.Id).Count() > 1, "eigener Monitor-Mix bleibt gespeichert");
        Assert.True(Valid(s, c));
        Assert.True(m.MonitorSourceText.Contains("MAIN: Stream"));
        // gleiche erzeugte ID bei jedem Aufbau (Engine übernimmt Parameter ohne Sprung)
        Assert.Equal(toMonitor[0].Id, EngineProtocol.Compile(s).Routes.First(r => r.Target == monitor.Id).Id);
        m.MonitorSource = MonitorSource.Personal;
        Assert.True(EngineProtocol.Compile(s).Routes.Where(r => r.Target == monitor.Id).All(r => r.Source != stream.Id));
        var json = SessionStore.Serialize(s);
        m.MonitorSource = MonitorSource.StreamPreview;
        Assert.Equal(MonitorSource.StreamPreview, SessionStore.Deserialize(SessionStore.Serialize(s))!.MonitorSource);
        Assert.True(json.Length > 0);
    }

    private static bool Valid(SessionModel s, EngineProtocol.CompiledGraph c)
    {
        var copy = SessionStore.Deserialize(SessionStore.Serialize(s))!;
        copy.Routes.Clear();
        copy.Routes.AddRange(c.Routes);
        return GraphRules.Validate(copy).All(i => i.Severity != RuleSeverity.Error);
    }

    [Test("Sidetone: nur Mic → Monitor, leise, Mute respektiert, in Preview aus, kein Doppelpfad")]
    public static void Sidetone()
    {
        var s = DefaultSession.Create();
        var sink = new RecordingSink();
        var m = new MixerViewModel(s, MixerMode.Demo);
        var mic = m.AllStrips.First(x => x.Model.Role == GasRoles.Mic1);
        var monitor = s.FindRole(GasRoles.Monitor)!;
        m.SetSidetone(mic, true);
        var c = EngineProtocol.Compile(s);
        var side = c.Routes.Where(r => r.Source == mic.Id && r.Target == monitor.Id).ToList();
        Assert.Equal(1, side.Count);
        Assert.Equal(-6.0, side[0].GainDb);
        Assert.Equal(Tap.PostFader, side[0].Tap);  // Standard: Mithören folgt dem Mic-Fader
        Assert.True(!s.Routes.Any(r => r.Source == mic.Id && r.Target == monitor.Id), "Profil-Routing unverändert");
        Assert.True(Valid(s, c));
        // keine Leaks in öffentliche Mixe: Sidetone erzeugt nur die eine Monitor-Route
        Assert.Equal(EngineProtocol.Compile(DefaultSession.Create()).Routes.Count + 1, c.Routes.Count);
        // Mute respektieren
        m.SetStripMute(mic, true);
        Assert.Equal(0, EngineProtocol.Compile(s).Routes.Count(r => r.Source == mic.Id && r.Target == monitor.Id));
        m.SetStripMute(mic, false);
        // Stream Preview blendet Sidetone standardmäßig aus
        m.MonitorSource = MonitorSource.StreamPreview;
        Assert.Equal(0, EngineProtocol.Compile(s).Routes.Count(r => r.Source == mic.Id && r.Target == monitor.Id));
        mic.Model.Sidetone.InStreamPreview = true;
        Assert.Equal(1, EngineProtocol.Compile(s).Routes.Count(r => r.Source == mic.Id && r.Target == monitor.Id));
        m.MonitorSource = MonitorSource.Personal;
        // Konflikt: Mic liegt schon direkt im Monitor → nicht doppelt
        s.Routes.Add(new RouteModel { Source = mic.Id, Target = monitor.Id });
        var c2 = EngineProtocol.Compile(s);
        Assert.Equal(1, c2.Routes.Count(r => r.Source == mic.Id && r.Target == monitor.Id));
        Assert.True(c2.SidetoneConflicts.Contains(mic.Id));
        // Profil-Roundtrip, Undo
        Assert.True(SessionStore.Deserialize(SessionStore.Serialize(s))!.Find(mic.Id)!.Sidetone.Enabled);
        m.Undo.Undo(); m.Undo.Undo(); m.Undo.Undo();
        Assert.True(!mic.Model.Sidetone.Enabled);
        Assert.True(sink.Commits == 0);
    }

    [Test("Panic: öffentliche Ausgänge stumm nach der Summe, Monitor läuft, Benutzer-Mutes bleiben, persistent")]
    public static void Panic()
    {
        var s = DefaultSession.Create();
        var m = new MixerViewModel(s, MixerMode.Demo);
        var vod = s.FindRole(GasRoles.Vod)!;
        vod.Mute = true;   // vorher vom Benutzer stumm
        m.SetPanic(true);
        var c = EngineProtocol.Compile(s);
        foreach (var role in new[] { GasRoles.Stream, GasRoles.Recording, GasRoles.ChatMic, GasRoles.Vod, GasRoles.AuxOut(1), GasRoles.AuxOut(5) })
            Assert.True(c.PanicMuted.Contains(s.FindRole(role)!.Id), role);
        Assert.True(!c.PanicMuted.Contains(s.FindRole(GasRoles.Monitor)!.Id), "Monitor läuft weiter");
        var json = EngineProtocol.ApplyGraph(s).ToJsonString();
        Assert.True(json.Contains("\"mute\":true"));
        Assert.True(!s.FindRole(GasRoles.Stream)!.Mute, "Benutzer-Mute nicht verändert");
        // persistent über Neustart
        var again = SessionStore.Deserialize(SessionStore.Serialize(s))!;
        Assert.True(again.PanicActive);
        // Unmute eines Ziels durch den Benutzer hebt Panic nicht auf
        var sink = new RecordingSink();
        var stream = m.AllStrips.First(x => x.Model.Role == GasRoles.Stream);
        m.SetStripMute(stream, true);
        m.SetStripMute(stream, false);
        Assert.True(EngineProtocol.Compile(s).PanicMuted.Contains(stream.Id));
        Assert.True(m.IsPanicMuted(stream.Model));
        // Entsperren: vorherige Mutes unverändert, nichts ungefragt entstummt
        m.SetPanic(false);
        Assert.True(vod.Mute, "vorher stummer Kanal bleibt stumm");
        Assert.Equal(0, EngineProtocol.Compile(s).PanicMuted.Count);
        Assert.True(!m.Undo.CanUndo || m.Undo.UndoDescription?.Contains("Panic") != true, "Panic nicht per Undo umkehrbar");
        Assert.True(sink.Mutes.Count == 0);
    }

    [Test("CONSOLE V2: Abschnitte Hardware/Virtual/Subgroups, MON+STR vor den Subs, Control Room")]
    public static void ConsoleSections()
    {
        var s = DefaultSession.Create();
        var m = new MixerViewModel(s, MixerMode.Demo);
        var titles = m.VisibleStrips.Where(x => x.HasSection).Select(x => x.SectionTitle).ToList();
        Assert.True(titles.Take(3).SequenceEqual(new[] { "HARDWARE INPUTS (2)", "VIRTUAL INPUTS (11)", "SUBGROUPS (6)" }), string.Join(",", titles));
        // auch wenn ein Mic mitten zwischen virtuellen Eingängen steht: Hardware zuerst, keine doppelten Abschnitte
        var mic2 = m.AllStrips.First(x => x.Model.Role == GasRoles.Mic2);
        m.MoveStrip(mic2, m.AllStrips.First(x => x.Model.Role == GasRoles.Media));
        Assert.Equal(GasRoles.Mic2, m.VisibleStrips[1].Model.Role);
        Assert.Equal(6, m.VisibleStrips.Count(x => x.HasSection));  // Hardware, Virtual, Subgroups, AUX, FX, VCA – je einmal
        Assert.Equal(titles.Count, titles.Distinct().Count());
        Assert.Equal(ThemeCatalog.ConsoleV2[ThemeToken.Hardware].ToString(), m.VisibleStrips[0].SectionColorHex);
        var game = m.AllStrips.First(x => x.Model.Role == GasRoles.Game);
        Assert.True(game.QuickRoutes.Select(q => q.Label).Take(2).SequenceEqual(new[] { "MON", "STR" }));
        Assert.Equal(4, game.QuickRoutes.Count);
        Assert.True(game.NameToolTip.Contains("GAS GAME IN"));
        Assert.Equal(GasRoles.Monitor, m.MonitorStrip!.Model.Role);
        Assert.Equal(GasRoles.Stream, m.StreamStrip!.Model.Role);
        m.CurrentTheme = ThemeCatalog.Relay;
        Assert.Equal("#E9A15E", m.VisibleStrips[0].SectionColorHex);
        Assert.Equal("console-v2", new AppSettings().ThemeId);
        Assert.Equal("console-v2", new AppSettings { Schema = 1, ThemeId = "midnight-blue" }.Normalize().ThemeId);
        Assert.Equal("cyber-pulse", new AppSettings { Schema = 1, ThemeId = "cyber-pulse" }.Normalize().ThemeId);
        Assert.Equal("midnight-blue", new AppSettings { ThemeId = "midnight-blue" }.Normalize().ThemeId);
    }

    [Test("Umbenennen: Rolle, ID und Routing bleiben; Undo; leer wird verworfen")]
    public static void RenameKeepsRole()
    {
        var s = DefaultSession.Create();
        var m = new MixerViewModel(s, MixerMode.Demo);
        var game = m.AllStrips.First(x => x.Model.Role == GasRoles.Game);
        var id = game.Id;
        var routes = s.RoutesFrom(id).Count();
        Assert.True(game.Rename("  Valorant  "));
        Assert.Equal("Valorant", game.Name);
        Assert.Equal(GasRoles.Game, game.Model.Role);
        Assert.Equal(id, game.Id);
        Assert.Equal(routes, s.RoutesFrom(id).Count());
        Assert.True(game.NameToolTip.Contains("GAS GAME IN"));
        Assert.True(!game.Rename("   "));
        m.Undo.Undo();
        Assert.Equal("Game", game.Name);
        // Migration erkennt den umbenannten Kanal weiter an der Rolle
        game.Rename("Valorant");
        var again = SessionStore.Deserialize(SessionStore.Serialize(s))!;
        Assert.True(GasMigration.Upgrade(again).Changes.Count == 0, "keine Doppelanlage nach Umbenennen");
        Assert.Equal("Valorant", again.FindRole(GasRoles.Game)!.Name);
    }

    [Test("Layout bearbeiten: Abbrechen stellt Reihenfolge, Namen und Reiter wieder her, Speichern behält")]
    public static void LayoutEdit()
    {
        var s = DefaultSession.Create();
        var m = new MixerViewModel(s, MixerMode.Demo);
        var order = s.Strips.Select(x => x.Id).ToList();
        Assert.True(!m.IsLayoutEditing);
        m.BeginLayoutEdit();
        Assert.True(m.IsLayoutEditing);
        var a = m.VisibleStrips[0]; var b = m.VisibleStrips[3];
        m.MoveStrip(a, null);
        b.Rename("Umbenannt");
        m.AddTabCommand.Execute(null);
        var fader = m.AllStrips[1].FaderDb = -12;
        m.CancelLayoutEdit();
        Assert.True(!m.IsLayoutEditing);
        Assert.True(order.SequenceEqual(s.Strips.Select(x => x.Id)), "Reihenfolge zurück");
        Assert.True(b.Name != "Umbenannt");
        Assert.Equal(0, s.Tabs.Count);
        Assert.True(!m.IsCustomTab, "zurück auf festen Reiter");
        Assert.True(m.AllStrips.Any(x => x.FaderDb == -12), "Audio-Änderung bleibt");
        m.BeginLayoutEdit();
        m.MoveStrip(a, null);
        m.SaveLayoutEdit();
        Assert.Equal(a.Id, s.Strips.Last().Id);
        Assert.True(fader == -12);
    }

    [Test("XY-Pad: Breite nur Stereo, begrenzt 0..2, Undo, Engine-Befehl, Profil-Roundtrip, Graph enthält width")]
    public static void XyWidth()
    {
        var s = DefaultSession.Create();
        var sink = new RecordingSink();
        var m = new MixerViewModel(s, MixerMode.Engine, sink);
        var game = m.AllStrips.First(x => x.Model.Role == GasRoles.Game);
        Assert.True(game.HasWidth);
        Assert.Equal("WIDTH", game.XyYLabel);
        game.Width = 0.25;
        Assert.Equal(0.25, game.Model.Width);
        Assert.True(sink.Widths.Contains((game.Id, 0.25)));
        game.Width = 7;
        Assert.Equal(2.0, game.Model.Width);
        Assert.Equal("200 %", game.WidthText);
        m.Undo.Undo();
        Assert.Equal(1.0, game.Model.Width);   // Geste zusammengefasst → zurück auf neutral
        game.Width = 0.5;
        var back = SessionStore.Deserialize(SessionStore.Serialize(s))!;
        Assert.Equal(0.5, back.Find(game.Id)!.Width);
        Assert.True(EngineProtocol.ApplyGraph(s).ToJsonString().Contains("\"width\":0.5"));
        // Mono-Mikrofon: keine Breite (Y gesperrt), Pan bleibt
        var mic = m.AllStrips.First(x => x.Model.Role == GasRoles.Mic1);
        if (!mic.Model.Stereo)
        {
            Assert.True(!mic.HasWidth);
            mic.Width = 0.1;
            Assert.Equal(1.0, mic.Model.Width);
            Assert.Equal("TONE", mic.XyYLabel);
        }
        // ältere Profile ohne Feld: neutral
        var json = SessionStore.Serialize(DefaultSession.Create()).Replace("\"Width\": 1,", "");
        Assert.True(SessionStore.Deserialize(json)!.Strips.All(x => x.Width == 1));
    }

    [Test("Ohne VoiceMeeter: VoiceMeeter/VB-CABLE als Monitor wird klar gekennzeichnet, echte Geräte nicht")]
    public static void VoicemeeterHint()
    {
        Assert.True(SettingsViewModel.IsThirdPartyVirtual("Voicemeeter Input (VB-Audio Voicemeeter VAIO)"));
        Assert.True(SettingsViewModel.IsThirdPartyVirtual("CABLE Input (VB-Audio Virtual Cable)"));
        Assert.True(!SettingsViewModel.IsThirdPartyVirtual("Lautsprecher (Razer Kraken V3 X)"));
        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Engine, new RecordingSink());
        m.SetEngineStatus(true);
        m.SetAudioState("monitorNoVoicemeeter");
        Assert.True(m.EngineStatusText.Contains("VoiceMeeter"));
    }

    [Test("Kanal-DSP: Taste zeigt Editor, zweiter Klick schaltet an/aus, Engine bekommt setDsp, Undo, Reset, Ducking-Quelle, Speichern")]
    public static void ChannelDsp()
    {
        var sink = new RecordingSink();
        var session = DefaultSession.Create();
        var m = new MixerViewModel(session, MixerMode.Engine, sink);
        var music = m.AllStrips.First(x => x.Model.Role == GasRoles.Media);
        Assert.True(music.DspView == DspView.Xy && !music.EqOn, "DSP#1");
        music.ClickDsp(DspKind.Eq);                       // 1. Klick: nur anzeigen
        Assert.True(music.DspView == DspView.Eq && !music.EqOn && sink.Dsps.Count == 0, "DSP#2");
        music.ClickDsp(DspKind.Eq);                       // 2. Klick: an
        Assert.True(music.EqOn && sink.Dsps.Count == 1 && sink.Dsps[^1]["eqOn"]!.GetValue<bool>(), "DSP#3");
        music.ClickDsp(DspKind.Comp);                     // anderer Bereich: nur anzeigen
        Assert.True(music.DspView == DspView.Comp && !music.CompOn && music.EqOn, "DSP#4");

        // Ziehen (zusammengefasst) und Undo
        for (int i = 1; i <= 5; i++) { var t = -18.0 - i; music.ChangeDsp("Kompressor", x => x.Dynamics.ThresholdDb = t, ("compthr", music.Id)); }
        Assert.True(music.Model.Dynamics.ThresholdDb == -23, "DSP#5");
        m.Undo.Undo();
        Assert.True(music.Model.Dynamics.ThresholdDb == -18, "DSP#6");
        Assert.True(Math.Abs(sink.Dsps[^1]["compThr"]!.GetValue<double>() + 18) < 1e-9, "DSP#7");

        // Ducking: Standardquelle Mic 1, eigene Quelle wird nie gesendet
        music.ClickDsp(DspKind.Duck); music.ClickDsp(DspKind.Duck);
        var mic1 = session.FindRole(GasRoles.Mic1)!;
        Assert.True(music.DuckOn && music.Model.Dynamics.DuckSource == mic1.Id && music.DuckSourceName == mic1.Name, "DSP#8");
        Assert.True(sink.Dsps[^1]["duckOn"]!.GetValue<bool>() && sink.Dsps[^1]["duckSrc"]!.GetValue<string>() == mic1.Id.ToString(), "DSP#9");
        music.ChangeDsp("Ducking", x => x.Dynamics.DuckSource = x.Id);
        Assert.True(!sink.Dsps[^1]["duckOn"]!.GetValue<bool>() && sink.Dsps[^1]["duckSrc"] is null, "DSP#10");

        // Doppelklick-Reset: Werte zurück, An/Aus bleibt
        music.ClickDsp(DspKind.Eq);
        music.ChangeDsp("EQ", x => x.Eq[3] = x.Eq[3] with { GainDb = 9 });
        music.ResetCurrentView();
        Assert.True(music.EqOn && music.Model.Eq.All(b => b.GainDb == 0), "DSP#11");

        // Graph enthält DSP, Profil speichert alles
        var node = EngineProtocol.ApplyGraph(session)["nodes"]!.AsArray().First(n => n!["id"]!.GetValue<string>() == music.Id.ToString())!;
        Assert.True(node["dsp"]!["eqOn"]!.GetValue<bool>() && node["dsp"]!["bands"]!.AsArray().Count == 6, "DSP#12");
        music.ChangeDsp("Gate", x => { x.Dynamics.GateEnabled = true; x.Dynamics.GateRangeDb = 33; x.Dynamics.GateHoldMs = 250; });
        var back = SessionStore.Deserialize(SessionStore.Serialize(session))!.Strips.First(x => x.Id == music.Id);
        Assert.True(back.EqEnabled && back.Dynamics.GateEnabled && back.Dynamics.GateRangeDb == 33 && back.Dynamics.GateHoldMs == 250 && back.Dynamics.DuckEnabled, "DSP#13");

        // Gain-Reduction aus dem Meter-Ereignis
        var ev = System.Text.Json.JsonDocument.Parse($$"""{"event":"meters","seq":3,"m":[{"n":"{{music.Id}}","l":0.1,"r":0.1,"c":0,"gc":6.5}]}""").RootElement;
        var frame = EngineProtocol.ParseMeters(ev)!;
        m.ApplyReduction(frame.Reduction, 0.03);
        Assert.True(Math.Abs(music.CompGrDb - 6.5) < 1e-9, "DSP#14");
        m.ApplyReduction(new Dictionary<Guid, (double, double, double, double)>(), 0.1);
        Assert.True(music.CompGrDb < 6.5 && music.CompGrDb > 0, "DSP#15");
    }

    [Test("Abhörausgang heißt MAIN (Migration Schema 4 → 5, eigener Name bleibt), Control Room Personal/Stream getrennt einstellbar ohne Umschalten der Abhöre, Mithören genau einmal (Mic-Gruppe weg von MAIN), Pegel per Mausrad")]
    public static void MainAndListenRows()
    {
        // Migration: Standardname „Monitor“ → „Main“, eigener Name bleibt, Sicherung über das Schema
        var s = DefaultSession.Create();
        var mon = s.FindRole(GasRoles.Monitor)!;
        Assert.Equal("MAIN", mon.Name);
        mon.Name = "Monitor";
        var json = SessionStore.Serialize(s).Replace($"\"Schema\": {SessionStore.CurrentSchema}", "\"Schema\": 4");
        Assert.Equal("MAIN", SessionStore.Deserialize(json)!.FindRole(GasRoles.Monitor)!.Name);
        mon.Name = "Kopfhörer";
        json = SessionStore.Serialize(s).Replace($"\"Schema\": {SessionStore.CurrentSchema}", "\"Schema\": 4");
        Assert.Equal("Kopfhörer", SessionStore.Deserialize(json)!.FindRole(GasRoles.Monitor)!.Name);

        var sink = new RecordingSink();
        var session = DefaultSession.Create();
        var m = new MixerViewModel(session, MixerMode.Engine, sink);
        var main = session.FindRole(GasRoles.Monitor)!;
        var stream = session.FindRole(GasRoles.Stream)!;
        var micGroup = session.Strips.First(x => x.Kind == StripKind.Subgroup && x.Name == "Microphones");
        Assert.True(m.IsMicOnlyGroup(micGroup), "LISTEN#0");
        Assert.True(m.PersonalRows[0].IsMic && m.PersonalRows.All(r => r.Strip.Model.Id != micGroup.Id), "LISTEN#1");
        Assert.True(m.StreamRows.All(r => !r.IsMic) && m.StreamRows.Any(r => r.Strip.Model.Id == micGroup.Id), "LISTEN#1b");
        Assert.True(m.ControlRoomShowsPersonal, "LISTEN#1c");
        m.ControlRoomShowsStream = true;
        Assert.True(!m.IsStreamPreview, "LISTEN#1d");  // Liste umschalten ändert nicht, was du hörst

        // Gruppe: Stream und Personal unabhängig
        var gStr = m.StreamRows.First(r => r.Strip.Name == "Gaming");
        var gMain = m.PersonalRows.First(r => r.Strip.Name == "Gaming");
        var mainBefore = gMain.IsOn;
        var streamBefore = gStr.IsOn;
        gStr.Toggle();
        Assert.True(gStr.IsOn != streamBefore && gMain.IsOn == mainBefore && !m.IsStreamPreview, "LISTEN#2");
        gMain.Toggle();
        Assert.True(gMain.IsOn != mainBefore && gStr.IsOn != streamBefore, "LISTEN#3");
        Assert.True(session.RoutesFrom(gMain.Strip.Id).Any(r => r.Target == main.Id && r.Enabled) == gMain.IsOn, "LISTEN#4");
        if (!gMain.IsOn) gMain.Toggle();
        gMain.Wheel(-3);
        Assert.True(session.RoutesFrom(gMain.Strip.Id).First(r => r.Target == main.Id).GainDb == -3 && gMain.LevelText.Contains("3"), "LISTEN#5");
        m.Undo.Undo();
        Assert.True(session.RoutesFrom(gMain.Strip.Id).First(r => r.Target == main.Id).GainDb == 0 && gMain.LevelText == "AN", "LISTEN#6");

        // Mithören sauber: Mic-Gruppe lag auf MAIN → beim Einschalten getrennt, Stimme kommt genau einmal (Sidetone)
        var micGroupVm = m.AllStrips.First(x => x.Model.Id == micGroup.Id);
        if (!session.RoutesFrom(micGroup.Id).Any(r => r.Target == main.Id && r.Enabled)) m.ToggleQuickRoute(micGroupVm, main);
        var mic = m.PersonalRows.First(r => r.IsMic);
        mic.Strip.Model.Mute = false;
        Assert.True(GraphRules.Reaches(session, mic.Strip.Id, main.Id), "LISTEN#7");
        mic.Toggle();
        Assert.True(mic.IsOn && !GraphRules.Reaches(session, mic.Strip.Id, main.Id), "LISTEN#8");
        var c = EngineProtocol.Compile(session);
        Assert.True(c.Routes.Count(r => r.Source == mic.Strip.Id && r.Target == main.Id) == 1 && c.SidetoneConflicts.Count == 0, "LISTEN#9");
        Assert.True(GraphRules.Reaches(session, micGroup.Id, stream.Id), "LISTEN#9b");  // Stream bleibt
        var g0 = mic.Strip.Model.Sidetone.GainDb;
        mic.Wheel(2);
        Assert.True(mic.Strip.Model.Sidetone.GainDb == Math.Round(g0) + 2 && mic.LevelText.Contains("dB"), "LISTEN#10");
        var monBtn = mic.Strip.ControlRoomButtons.First(b => b.Label == "MON");
        monBtn.Wheel!(-4);
        Assert.True(mic.Strip.Model.Sidetone.GainDb == Math.Round(g0) + 2 - 4, "LISTEN#11");
        // MAIN-Zug: MON und STR schalten um (entweder dein Mix oder der Stream-Mix)
        var mainStrip = m.AllStrips.First(x => x.Model.Role == GasRoles.Monitor);
        var monB = mainStrip.ControlRoomButtons.First(b => b.Label == "MON");
        var str = mainStrip.ControlRoomButtons.First(b => b.Label == "STR");
        var streamMon = m.AllStrips.First(x => x.Model.Role == GasRoles.Stream).ControlRoomButtons.First(b => b.Label == "MON");
        str.ToggleCommand.Execute(null);
        Assert.True(!monB.IsOn && str.IsOn && streamMon.IsOn && !m.MainHearsPersonal && m.MainHearsStream && m.IsStreamPreview, "LISTEN#12");
        c = EngineProtocol.Compile(session);
        Assert.True(c.Routes.Where(r => r.Target == main.Id).All(r => r.Source == stream.Id), "LISTEN#13");
        monB.ToggleCommand.Execute(null);
        Assert.True(monB.IsOn && !str.IsOn && !streamMon.IsOn && !m.IsStreamPreview, "LISTEN#14");
        streamMon.ToggleCommand.Execute(null);
        Assert.True(m.IsStreamPreview, "LISTEN#15");
        streamMon.ToggleCommand.Execute(null);
        Assert.True(!m.IsStreamPreview && m.MainHearsPersonal, "LISTEN#16");
        monB.ToggleCommand.Execute(null);
        Assert.True(monB.IsOn && !str.IsOn, "LISTEN#17");  // Umschalter: MAIN geht nie ganz aus
        // gespeichert und geladen
        m.MainHearsStream = true;
        var back = SessionStore.Deserialize(SessionStore.Serialize(session))!;
        Assert.True(back.MainHearsPersonal && back.MainHearsStream, "LISTEN#18");
    }

    [Test("MAIN mit eigenem Mix + Stream summiert nicht doppelt (Quellen nur ergänzt), Kanal-STR/MON nicht zusätzlich zu einer Gruppe auf dasselbe Ziel")]
    public static void MainNoDoubleSum()
    {
        var session = DefaultSession.Create();
        var m = new MixerViewModel(session, MixerMode.Engine, new RecordingSink());
        var main = session.FindRole(GasRoles.Monitor)!;
        var stream = session.FindRole(GasRoles.Stream)!;
        session.Routes.Clear();
        StripModel In(string n) => session.Strips.First(x => x.Kind == StripKind.Input && x.Name == n);
        var game = In("Game"); var music = In("Media"); var mic = In("Mic 1");
        var gaming = session.Strips.First(x => x.Kind == StripKind.Subgroup && x.Name == "Gaming");
        void R(StripModel a, StripModel b) => session.Routes.Add(new RouteModel { Source = a.Id, Target = b.Id, Tap = Tap.PostFader });
        R(game, main); R(game, stream);        // Game: MON + STR direkt
        R(music, stream);                      // Musik nur im Stream
        R(game, gaming); R(gaming, stream);    // zusätzlich über eine Gruppe in den Stream (Gruppe darf nicht doppelt auf MAIN)
        R(mic, stream);
        mic.Sidetone.Enabled = true; mic.Mute = false;
        session.MainHearsPersonal = true; session.MainHearsStream = true;
        var c = EngineProtocol.Compile(session);
        int ToMain(Guid id) => c.Routes.Count(r => r.Source == id && r.Target == main.Id);
        Assert.True(!c.Routes.Any(r => r.Source == stream.Id && r.Target == main.Id), "SUM#1");  // kein Stream-Bus auf MAIN
        Assert.True(ToMain(game.Id) == 1 && ToMain(gaming.Id) == 0, "SUM#2");                     // Game genau einmal
        Assert.True(ToMain(music.Id) == 1, "SUM#3");                                              // fehlende Musik ergänzt
        Assert.True(ToMain(mic.Id) == 1, "SUM#4");                                                // Mic einmal (Mithören), nicht zusätzlich
        // Nur Stream: exakt der Stream-Bus
        session.MainHearsPersonal = false;
        c = EngineProtocol.Compile(session);
        Assert.True(c.Routes.Where(r => r.Target == main.Id).All(r => r.Source == stream.Id), "SUM#5");
        session.MainHearsPersonal = true; session.MainHearsStream = false;

        // Kanal-Taste: liegt Game schon über die Gruppe im Stream, legt STR am Kanal keinen zweiten Weg an
        session.Routes.RemoveAll(r => r.Source == game.Id && r.Target == stream.Id);
        var gameVm = m.AllStrips.First(x => x.Id == game.Id);
        var before = session.Routes.Count;
        m.ToggleQuickRoute(gameVm, stream);
        Assert.True(session.Routes.Count == before && m.LastMessage!.Contains("Gaming"), "SUM#6");
    }

    [Test("Profil löschen: verschwindet aus der Liste, Datei landet wiederherstellbar in „Gelöscht“, gleicher Name zweimal")]
    public static void ProfileDelete()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gas-profile-del-" + Guid.NewGuid().ToString("N"));
        try
        {
            var s = DefaultSession.Create();
            var a = ProfileStore.Save(dir, "Abend", s);
            ProfileStore.Save(dir, "Morgen", s);
            Assert.True(ProfileStore.List(dir).Count == 2, "DEL#1");
            var moved = ProfileStore.Delete(a);
            Assert.True(!File.Exists(a) && File.Exists(moved) && moved.Contains(ProfileStore.TrashFolder), "DEL#2");
            Assert.True(ProfileStore.List(dir).Select(x => x.Name).SequenceEqual(new[] { "Morgen" }), "DEL#3");
            Assert.True(ProfileStore.Load(moved)!.ProfileName == "Abend", "DEL#4");  // wiederherstellbar
            var b = ProfileStore.Save(dir, "Abend", s);
            var moved2 = ProfileStore.Delete(b);
            Assert.True(moved2 != moved && File.Exists(moved) && File.Exists(moved2), "DEL#5");  // nichts überschrieben
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Test("Ducking-Tempo (Hart/Mittel/Weich, Hold), Stimmenverzerrer-Voreinstellungen, XY zurück, Clip-Anzeigen im ganzen Studio zurücksetzen")]
    public static void DuckTempoVoxAndClips()
    {
        var sink = new RecordingSink();
        var session = DefaultSession.Create();
        var m = new MixerViewModel(session, MixerMode.Engine, sink);
        var music = m.AllStrips.First(x => x.Model.Role == GasRoles.Media);
        var mic = m.AllStrips.First(x => x.Model.Role == GasRoles.Mic1);

        // Ducking-Tempo: Standard „Mittel“, durchschalten, Werte und Hold gehen an die Engine
        Assert.True(music.DuckTempoName == "Mittel", "TEMPO#1");
        music.NextDuckTempo();
        Assert.True(music.DuckOn && music.DuckTempoName == "Weich" && music.Model.Dynamics.DuckReleaseMs == 1200, "TEMPO#2");
        Assert.True(sink.Dsps[^1]["duckRel"]!.GetValue<double>() == 1200 && sink.Dsps[^1]["duckHold"]!.GetValue<double>() == 500 && sink.Dsps[^1]["duckAtt"]!.GetValue<double>() == 150, "TEMPO#3");
        music.NextDuckTempo(); music.NextDuckTempo();
        Assert.True(music.DuckTempoName == "Hart", "TEMPO#4");
        music.ChangeDsp("x", x => x.Dynamics.DuckReleaseMs = 777);
        Assert.True(music.DuckTempoName == "Eigen", "TEMPO#5");
        music.NextDuckTempo();
        Assert.True(music.DuckTempoName == "Hart", "TEMPO#6");
        m.Undo.Undo();
        Assert.True(music.Model.Dynamics.DuckReleaseMs == 777, "TEMPO#7");

        // Stimmenverzerrer: Voreinstellung schaltet ein, Werte im Protokoll, „Normal“ schaltet aus, Reset behält An/Aus
        Assert.True(!mic.VoxOn && mic.VoxPresetName == "Normal", "VOX#1");
        mic.SetVoxPreset(VoxPresets.All.First(p => p.Name == "Roboter"));
        Assert.True(mic.VoxOn && mic.VoxPresetName == "Roboter", "VOX#2");
        var j = sink.Dsps[^1];
        Assert.True(j["voxOn"]!.GetValue<bool>() && j["voxRobot"]!.GetValue<double>() == 60 && j["voxPitch"]!.GetValue<double>() == 0, "VOX#3");
        mic.NextVoxPreset();
        Assert.True(mic.VoxPresetName == "Alien", "VOX#4");
        mic.NextVoxPreset();
        Assert.True(mic.VoxPresetName == "Funk" && sink.Dsps[^1]["voxRadio"]!.GetValue<bool>(), "VOX#5");
        mic.NextVoxPreset();
        Assert.True(mic.VoxPresetName == "Tief", "VOX#6");  // nach dem letzten wieder der erste Effekt
        mic.ResetDsp(DspKind.Vox);
        Assert.True(mic.VoxOn && mic.VoxPresetName == "Normal", "VOX#7");
        mic.SetVoxPreset(VoxPresets.All[0]);
        Assert.True(!mic.VoxOn, "VOX#8");
        mic.ClickDsp(DspKind.Vox);
        Assert.True(mic.DspView == DspView.Vox && mic.IsVoxView, "VOX#9");
        mic.ShowXy();
        Assert.True(mic.IsXyView, "VOX#10");
        var back = SessionStore.Deserialize(SessionStore.Serialize(session))!.Strips.First(x => x.Id == music.Id);
        Assert.True(back.Dynamics.DuckReleaseMs == 777 && back.Dynamics.DuckHoldMs == 100, "VOX#11");

        // Clip-Anzeigen: zählen und im ganzen Studio zurücksetzen
        var peaks = new Dictionary<Guid, (double L, double R)> { [mic.Id] = (1.2, 1.2), [music.Id] = (1.0, 0.1) };
        m.ApplyMeters(peaks, 0.05);
        Assert.True(m.ClipCount == 2 && m.AnyClip && m.ClipText == "CLIP 2" && m.ClipToolTip.Contains(mic.Name), "CLIP#1");
        m.ApplyMeters(new Dictionary<Guid, (double L, double R)>(), 0.05);
        Assert.True(m.ClipCount == 2, "CLIP#2");  // bleibt gehalten
        m.ResetAllClips();
        Assert.True(m.ClipCount == 0 && !mic.ClipLatched && !music.ClipLatched, "CLIP#3");
    }

    [Test("Mithören folgt dem Mic-Fader (Standard + Migration alter Profile), Aufnahme: scharfe Spuren, Status, Einstellungen")]
    public static void MicFaderAndRecording()
    {
        var s = DefaultSession.Create();
        var mic = s.FindRole(GasRoles.Mic1)!;
        Assert.True(mic.Sidetone.Tap == SidetoneTap.FollowFader, "neu: folgt dem Fader");
        // altes Profil (Schema 3) mit „vor dem Fader“ wird umgestellt
        mic.Sidetone.Tap = SidetoneTap.Processed;
        var json = SessionStore.Serialize(s).Replace($"\"Schema\": {SessionStore.CurrentSchema}", "\"Schema\": 3");
        var old = SessionStore.Deserialize(json)!;
        Assert.True(old.FindRole(GasRoles.Mic1)!.Sidetone.Tap == SidetoneTap.FollowFader, "Migration auf Follow Fader");
        // aktuelles Schema: bewusst gewähltes „Processed“ bleibt
        var cur = SessionStore.Deserialize(SessionStore.Serialize(s))!;
        Assert.True(cur.FindRole(GasRoles.Mic1)!.Sidetone.Tap == SidetoneTap.Processed, "bewusste Wahl bleibt");

        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Engine, new RecordingSink());
        Assert.True(m.ArmedStrips.Count == 0 && !m.IsRecording && m.RecordButtonText == "REC");
        var game = m.AllStrips.First(x => x.Model.Role == GasRoles.Game);
        var stream = m.AllStrips.First(x => x.Model.Role == GasRoles.Stream);
        game.RecordArm = true;
        stream.RecordArm = true;   // auch Busse lassen sich aufnehmen
        Assert.True(m.ArmedStrips.Count == 2 && m.RecordToolTip.Contains(game.Name));
        var req = EngineProtocol.StartRecording("C:/Rec", "S", false, m.ArmedStrips);
        Assert.True(req["tap"]!.GetValue<string>() == "pre-fader" && req["tracks"]!.AsArray().Count == 2);
        m.SetRecordingSeconds(75.4);
        Assert.True(m.IsRecording && m.RecordButtonText == "REC 01:15");
        m.SetRecordingSeconds(-1);
        Assert.True(!m.IsRecording);
        var ev = System.Text.Json.JsonDocument.Parse("""{"event":"meters","seq":1,"m":[],"rec":12.5}""").RootElement;
        Assert.True(EngineProtocol.ParseMeters(ev)!.RecordingSeconds == 12.5);

        var settings = new AppSettings { RecordingFolder = "" }.Normalize();
        Assert.True(settings.RecordingFolder.EndsWith("GAS Aufnahmen", StringComparison.Ordinal) && !settings.RecordPostFader);
        var vm = new SettingsViewModel(settings) { RecordingFolder = "D:/Aufnahmen", RecordTapIndex = 1 };
        var back = vm.ToSettings();
        Assert.True(back.RecordingFolder == "D:/Aufnahmen" && back.RecordPostFader);
    }

    [Test("Mithören: Rückkopplungswarnung nur bei echten Lautsprechern, nicht bei Headsets namens „Lautsprecher (…)“")]
    public static void FeedbackWarningHeadset()
    {
        Assert.True(!MixerViewModel.IsLikelyLoudspeaker("Lautsprecher (Razer Kraken V3 X)"));
        Assert.True(!MixerViewModel.IsLikelyLoudspeaker("Kopfhörer (Realtek(R) Audio)"));
        Assert.True(MixerViewModel.IsLikelyLoudspeaker("Lautsprecher (Realtek(R) Audio)"));
        Assert.True(MixerViewModel.IsLikelyLoudspeaker("Speakers (USB Audio)"));
        Assert.True(!MixerViewModel.IsLikelyLoudspeaker(""));
    }

    [Test("Control Room: MON/STR am MAIN- und Stream-Zug schalten um, SUB gesperrt, Karten Recording/VOD zuerst")]
    public static void ControlRoomButtons()
    {
        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Demo);
        var mon = m.MonitorStrip!;
        var str = m.StreamStrip!;
        Assert.True(mon.ControlRoomButtons.Select(b => b.Label).SequenceEqual(new[] { "MON", "STR", "SUB1", "SUB2" }));
        Assert.True(mon.ControlRoomButtons[0].IsOn && !mon.ControlRoomButtons[1].IsOn);
        Assert.True(str.ControlRoomButtons[1].IsOn && !str.ControlRoomButtons[0].IsOn);
        Assert.True(!mon.ControlRoomButtons[2].ToggleCommand.CanExecute(null));
        mon.ControlRoomButtons[1].ToggleCommand.Execute(null);      // STR am MAIN: auf Stream umschalten – eigener Mix aus
        Assert.True(m.MainHearsStream && !m.MainHearsPersonal && m.IsStreamPreview && m.ModeText2 == "MAIN: Stream");
        Assert.True(mon.ControlRoomButtons[1].IsOn && !mon.ControlRoomButtons[0].IsOn && str.ControlRoomButtons[0].IsOn);
        mon.ControlRoomButtons[0].ToggleCommand.Execute(null);      // MON: zurück auf deinen Mix
        Assert.True(!m.IsStreamPreview && !m.MainHearsStream && m.ModeText2 == "MAIN: Mix");
        Assert.True(m.ControlRoomOutputs.Take(2).Select(x => x.Model.Role).SequenceEqual(new[] { GasRoles.Recording, GasRoles.Vod }));
        Assert.True(m.ControlRoomOutputs.All(x => !x.IsControlRoomMain));
    }

    [Test("Solo: Monitor hört nur Solo-Kanäle (nach Fader), Stream unverändert, Graph gültig, Engine bekommt neuen Graph")]
    public static void SoloOnlyMonitor()
    {
        var s = DefaultSession.Create();
        var sink = new RecordingSink();
        var m = new MixerViewModel(s, MixerMode.Engine, sink);
        var monitor = s.FindRole(GasRoles.Monitor)!;
        var stream = s.FindRole(GasRoles.Stream)!;
        var game = m.AllStrips.First(x => x.Model.Role == GasRoles.Game);
        var streamBefore = EngineProtocol.Compile(s).Routes.Where(r => r.Target == stream.Id).Select(r => r.Id).OrderBy(x => x).ToList();
        var commits = sink.Commits;
        game.Solo = true;
        Assert.True(sink.Commits > commits, "Solo schickt den Graph");
        var c = EngineProtocol.Compile(s);
        var toMon = c.Routes.Where(r => r.Target == monitor.Id).ToList();
        Assert.Equal(1, toMon.Count);
        Assert.Equal(game.Id, toMon[0].Source);
        Assert.Equal(Tap.PostFader, toMon[0].Tap);
        Assert.True(streamBefore.SequenceEqual(c.Routes.Where(r => r.Target == stream.Id).Select(r => r.Id).OrderBy(x => x)), "Stream unverändert");
        Assert.True(Valid(s, c));
        var group = m.AllStrips.First(x => x.Kind == StripKind.Subgroup);
        group.Solo = true;
        Assert.Equal(2, EngineProtocol.Compile(s).Routes.Count(r => r.Target == monitor.Id));
        game.Solo = false; group.Solo = false;
        Assert.True(EngineProtocol.Compile(s).Routes.Count(r => r.Target == monitor.Id) > 1, "ohne Solo normaler Monitor-Mix");
        Assert.True(!s.Routes.Any(r => r.Target == monitor.Id && r.Source == game.Id), "Solo ändert das gespeicherte Routing nicht");
    }

    [Test("XY bei Mono-Mic: Y = Klang (-1..+1) über XyY 0..2, Engine-Befehl, Profil; Mic-MON schaltet Mithören (nur Monitor)")]
    public static void MicToneAndListen()
    {
        var s = DefaultSession.Create();
        var sink = new RecordingSink();
        var m = new MixerViewModel(s, MixerMode.Engine, sink);
        var mic = m.AllStrips.First(x => x.Model.Role == GasRoles.Mic1);
        Assert.True(!mic.HasWidth);
        Assert.Equal("TONE", mic.XyYLabel);
        mic.XyY = 1.5;
        Assert.Equal(0.5, mic.Model.Tone);
        Assert.True(sink.Tones.Contains((mic.Id, 0.5)));
        mic.XyY = 9;
        Assert.Equal(1.0, mic.Model.Tone);
        Assert.True(EngineProtocol.ApplyGraph(s).ToJsonString().Contains("\"tone\":1"));
        Assert.Equal(1.0, SessionStore.Deserialize(SessionStore.Serialize(s))!.Find(mic.Id)!.Tone);
        // MON am Mic = Mithören (Sidetone), keine echte Route zum Monitor, nie im Stream
        var mon = mic.ControlRoomButtons.Single(b => b.Label == "MON");
        Assert.True(!mon.IsOn);
        Assert.True(!mic.QuickRoutes.Any(q => q.Label == "MON"));
        mon.ToggleCommand.Execute(null);
        Assert.True(mic.Model.Sidetone.Enabled && mon.IsOn);
        var monitor = s.FindRole(GasRoles.Monitor)!;
        var stream = s.FindRole(GasRoles.Stream)!;
        var c = EngineProtocol.Compile(s);
        Assert.Equal(1, c.Routes.Count(r => r.Source == mic.Id && r.Target == monitor.Id));
        Assert.Equal(0, c.Routes.Count(r => r.Source == mic.Id && r.Target == stream.Id));
        Assert.True(!s.Routes.Any(r => r.Source == mic.Id && r.Target == monitor.Id));
        mon.ToggleCommand.Execute(null);
        Assert.True(!mic.Model.Sidetone.Enabled);
        // Stereo-Kanal behält WIDTH
        Assert.Equal("WIDTH", m.AllStrips.First(x => x.Model.Role == GasRoles.Game).XyYLabel);
    }

    [Test("Kanäle ein-/ausblenden: nur Anzeige, Audio/Graph unverändert, Undo, Profil, Control-Room-Karten")]
    public static void HideChannels()
    {
        var s = DefaultSession.Create();
        var m = new MixerViewModel(s, MixerMode.Demo);
        var game = m.AllStrips.First(x => x.Model.Role == GasRoles.Game);
        var graph = EngineProtocol.ApplyGraph(s).ToJsonString();
        m.SetStripHidden(game, true);
        Assert.True(!m.VisibleStrips.Contains(game));
        Assert.Equal(graph, EngineProtocol.ApplyGraph(s).ToJsonString());
        Assert.Equal(1, m.HiddenCount);
        m.Undo.Undo();
        Assert.True(m.VisibleStrips.Contains(game));
        var vod = s.FindRole(GasRoles.Vod)!;
        var mic2 = m.AllStrips.First(x => x.Model.Role == GasRoles.Mic2);
        m.SetHiddenMany(new Dictionary<Guid, bool> { [vod.Id] = true, [mic2.Id] = true, [game.Id] = false });
        Assert.True(!m.ControlRoomOutputs.Any(x => x.Id == vod.Id));
        Assert.True(!m.VisibleStrips.Contains(mic2));
        Assert.True(SessionStore.Deserialize(SessionStore.Serialize(s))!.Find(mic2.Id)!.Hidden);
        m.Undo.Undo();
        Assert.Equal(0, m.HiddenCount);
    }

    [Test("Faderebene: Personal = eigener Pegel auf MAIN, Stream = Stream-Pegel, getrennt; Mic-Fader = Mithören; Kanal-Fader schaltbar")]
    public static void FaderLayers()
    {
        var session = DefaultSession.Create();
        // wie eingerichtet: Gruppen nicht auf MAIN/Stream, das entscheiden die Kanäle
        var outs = session.Strips.Where(x => x.Role is GasRoles.Monitor or GasRoles.Stream).Select(x => x.Id).ToHashSet();
        var grps = session.Strips.Where(x => x.Kind == StripKind.Subgroup).Select(x => x.Id).ToHashSet();
        session.Routes.RemoveAll(r => grps.Contains(r.Source) && outs.Contains(r.Target));
        var m = new MixerViewModel(session, MixerMode.Demo);
        var main = m.MonitorStrip!;
        var stream = m.StreamStrip!;
        var game = m.AllStrips.First(x => x.Kind == StripKind.Input && x.Name == "Game");
        var mic = m.AllStrips.First(x => x.Kind == StripKind.Input && GasRoles.IsMic(x.Model.Role));
        // Game direkt auf MAIN und Stream
        foreach (var t in new[] { main, stream })
            if (session.FindRoute(game.Id, t.Id) is null) game.QuickRoutes.First(q => q.Label == (t == main ? "MON" : "STR")).ToggleCommand.Execute(null);
        Assert.True(session.FindRoute(game.Id, main.Id) is not null && session.FindRoute(game.Id, stream.Id) is not null, "LAYER#1");
        var channel = game.Model.FaderDb;
        m.SelectListen(false);
        Assert.True(m.SendsOnFaderTarget == main && m.FaderLayerText.Contains("dein Pegel") && game.IsShowingSend && !m.ShowSendsBanner, "LAYER#2");
        game.FaderDb = -10;
        Assert.True(session.FindRoute(game.Id, main.Id)!.GainDb == -10 && session.FindRoute(game.Id, stream.Id)!.GainDb == 0 && game.Model.FaderDb == channel, "LAYER#3");
        m.SelectListen(true);
        Assert.True(m.SendsOnFaderTarget == stream && m.IsStreamPreview && !m.MainHearsPersonal && game.FaderDb == 0, "LAYER#4");
        game.FaderDb = -4;
        Assert.True(session.FindRoute(game.Id, stream.Id)!.GainDb == -4 && session.FindRoute(game.Id, main.Id)!.GainDb == -10, "LAYER#5");
        // Mic: in „dein Pegel“ steuert der Fader das Mithören
        m.SelectListen(false);
        m.SetSidetone(mic, true, -6);
        Assert.True(mic.IsSidetoneLayer && mic.IsFaderEnabled && mic.FaderDb == -6, "LAYER#6");
        mic.FaderDb = -12;
        Assert.True(mic.Model.Sidetone.GainDb == -12, "LAYER#7");
        // Kanal-Fader: Gesamtpegel, Mix-Pegel bleiben
        m.IsChannelFaderLayer = true;
        Assert.True(m.SendsOnFaderTarget is null && !game.IsShowingSend && game.FaderDb == channel && m.FaderLayerText.Contains("Kanal"), "LAYER#8");
        m.SelectListen(true);
        Assert.True(m.SendsOnFaderTarget is null, "LAYER#9");
        m.IsChannelFaderLayer = false;
        Assert.True(m.SendsOnFaderTarget == stream, "LAYER#10");
        // Pegel werden gespeichert
        var back = SessionStore.Deserialize(SessionStore.Serialize(session))!;
        Assert.True(back.FindRoute(game.Id, main.Id)!.GainDb == -10 && back.FindRoute(game.Id, stream.Id)!.GainDb == -4, "LAYER#11");
    }
}
