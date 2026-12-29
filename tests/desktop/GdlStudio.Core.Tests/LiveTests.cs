using GdlStudio.Core.Engine;
using GdlStudio.Core.Session;
using GdlStudio.Core.Settings;
using GdlStudio.Core.ViewModels;

namespace GdlStudio.Core.Tests;

public static class LiveTests
{
    private sealed class LiveSink : IEngineSink
    {
        public int Commits;
        public readonly List<bool> CaptureMutes = [];
        public readonly List<(Guid, double)> RouteGains = [];
        public void SetFader(Guid strip, double db) { }
        public void SetMute(Guid strip, bool mute) { }
        public void SetPan(Guid strip, double pan) { }
        public void SetWidth(Guid strip, double width) { }
        public void SetTone(Guid strip, double tone) { }
        public void SetTrim(Guid strip, double db) { }
        public void SetDsp(StripModel strip, SessionModel session) { }
        public void SetRouteGain(Guid route, double db) => RouteGains.Add((route, db));
        public void SetRoutePan(Guid route, double pan) { }
        public void CommitGraph(SessionModel session) => ++Commits;
        public void SetCaptureMute(bool mute) => CaptureMutes.Add(mute);
    }

    /// <summary>Einrichtung wie beim Nutzer: Mic 1 → Microphones → VOD/Recording/OBS Mic, Mic 1 → Stream direkt, Mithören an.</summary>
    private static (SessionModel S, StripModel Mic, StripModel Main, StripModel Stream, StripModel Group, StripModel Chat) Setup()
    {
        var s = DefaultSession.Create();
        var main = s.FindRole(GasRoles.Monitor)!;
        var stream = s.FindRole(GasRoles.Stream)!;
        var chat = s.FindRole(GasRoles.ChatMic)!;
        var mic = s.Strips.First(x => x.Kind == StripKind.Input && GasRoles.IsMic(x.Role));
        var group = s.Strips.First(x => x.Kind == StripKind.Subgroup && s.Routes.Any(r => r.Source == mic.Id && r.Target == x.Id));
        s.Routes.RemoveAll(r => r.Target == main.Id && r.Source == group.Id);
        s.Routes.RemoveAll(r => r.Target == stream.Id && r.Source == group.Id);
        s.Routes.RemoveAll(r => r.Target == chat.Id);
        s.Routes.Add(new RouteModel { Source = mic.Id, Target = stream.Id });
        if (!s.Routes.Any(r => r.Source == group.Id && r.Target == s.FindRole(GasRoles.Vod)!.Id))
            s.Routes.Add(new RouteModel { Source = group.Id, Target = s.FindRole(GasRoles.Vod)!.Id });
        mic.Sidetone.Enabled = true;
        mic.Sidetone.GainDb = -6;
        return (s, mic, main, stream, group, chat);
    }

    [Test("Räuspern: Mic-Routen in Stream/Gruppen stumm (gleiche IDs, −∞), Mithören bleibt, Voice optional, Windows-Mic nur mit Option")]
    public static void Cough()
    {
        var (s, mic, main, stream, group, chat) = Setup();
        var sink = new LiveSink();
        var m = new MixerViewModel(s, MixerMode.Engine, sink);
        var before = EngineProtocol.Compile(s);
        Assert.True(before.Routes.Any(r => r.Source == mic.Id && r.Target == stream.Id && double.IsFinite(r.GainDb)), "COUGH#0");
        m.SetCoughHeld(true);
        Assert.True(m.CoughActive && sink.Commits > 0 && m.LiveMuteText.Contains("RÄUSPERN"), "COUGH#1");
        var c = EngineProtocol.Compile(s);
        var micRoutes = c.Routes.Where(r => r.Source == mic.Id).ToList();
        Assert.True(micRoutes.Where(r => r.Target == stream.Id || r.Target == group.Id).All(r => double.IsNegativeInfinity(r.GainDb)), "COUGH#2");
        Assert.True(micRoutes.Where(r => r.Target == stream.Id || r.Target == group.Id).All(r => before.Routes.Any(b => b.Id == r.Id)), "COUGH#3 gleiche IDs");
        Assert.True(micRoutes.Any(r => r.Target == main.Id && double.IsFinite(r.GainDb)), "COUGH#4 Mithören bleibt");
        Assert.True(sink.CaptureMutes.Count == 0, "COUGH#5 ohne Option kein Windows-Mute");
        // Voice: Mic → Microphones → Chat Mic. Ohne Option bekommt Voice das Mic direkt weiter.
        s.Routes.Add(new RouteModel { Source = group.Id, Target = chat.Id });
        c = EngineProtocol.Compile(s);
        Assert.True(c.Routes.Any(r => r.Source == mic.Id && r.Target == chat.Id && double.IsFinite(r.GainDb)), "COUGH#6");
        m.CoughMutesVoice = true;
        c = EngineProtocol.Compile(s);
        Assert.True(!c.Routes.Any(r => r.Source == mic.Id && r.Target == chat.Id), "COUGH#7");
        Assert.True(sink.CaptureMutes.SequenceEqual([true]), "COUGH#8 Windows-Mic stumm");
        m.SetCoughHeld(false);
        Assert.True(!m.CoughActive && sink.CaptureMutes.SequenceEqual([true, false]), "COUGH#9");
        c = EngineProtocol.Compile(s);
        Assert.True(c.Routes.Where(r => r.Source == mic.Id).All(r => double.IsFinite(r.GainDb)), "COUGH#10");
        // Einrasten, Szene, Halten – erst wenn alles los ist, ist das Mic wieder da
        m.ToggleCough();
        m.SetCoughByScene(true);
        m.ToggleCough();
        Assert.True(m.CoughActive, "COUGH#11");
        m.SetCoughByScene(false);
        Assert.True(!m.CoughActive, "COUGH#12");
        // Pegeländerung an einer Mic-Route während Räuspern öffnet sie nicht
        m.SetCoughHeld(true);
        var r1 = s.Routes.First(r => r.Source == mic.Id && r.Target == stream.Id);
        var commits = sink.Commits;
        m.SetRouteGain(r1, -3);
        Assert.True(sink.Commits == commits + 1 && !sink.RouteGains.Any(g => g.Item1 == r1.Id), "COUGH#13");
        m.SetCoughHeld(false);
    }

    [Test("Piep: Tongenerator immer im Graph, Ton nur aktiv; ersetzt die Stimme auf denselben Zielen, nicht auf MAIN")]
    public static void Bleep()
    {
        var (s, mic, main, stream, group, _) = Setup();
        var m = new MixerViewModel(s, MixerMode.Engine, new LiveSink());
        var g = EngineProtocol.ApplyGraph(s);
        var node = g["nodes"]!.AsArray().First(n => n!["id"]!.GetValue<string>() == EngineProtocol.BleepNodeId.ToString())!;
        Assert.True(node["dsp"]!["toneOn"]!.GetValue<bool>() == false, "BLEEP#1");
        m.SetBleep(true);
        g = EngineProtocol.ApplyGraph(s);
        node = g["nodes"]!.AsArray().First(n => n!["id"]!.GetValue<string>() == EngineProtocol.BleepNodeId.ToString())!;
        Assert.True(node["dsp"]!["toneOn"]!.GetValue<bool>(), "BLEEP#2");
        var c = EngineProtocol.Compile(s);
        var bleep = c.Routes.Where(r => r.Source == EngineProtocol.BleepNodeId).Select(r => r.Target).ToHashSet();
        Assert.True(bleep.SetEquals([stream.Id, group.Id]), "BLEEP#3");
        Assert.True(c.Routes.Where(r => r.Source == mic.Id && r.Target != main.Id).All(r => double.IsNegativeInfinity(r.GainDb)), "BLEEP#4");
        Assert.True(m.LiveMuteText.Contains("PIEP"), "BLEEP#5");
        m.SetBleep(false);
        Assert.True(!EngineProtocol.Compile(s).Routes.Any(r => r.Source == EngineProtocol.BleepNodeId), "BLEEP#6");
    }

    [Test("Live im Stream: LIVE nur mit Pegel und Weg in den Stream, Warnung wenn STR aus aber über Gruppe drin")]
    public static void LiveInStream()
    {
        var (s, mic, _, stream, group, _) = Setup();
        var m = new MixerViewModel(s, MixerMode.Engine, new LiveSink());
        var micVm = m.Find(mic.Id)!;
        var peaks = new Dictionary<Guid, (double, double)> { [mic.Id] = (0.3, 0.3) };
        m.ApplyMeters(peaks, 0.03);
        Assert.True(micVm.IsLiveInStream && !micVm.IsLiveWarning && !m.HasLiveWarning, "LIVE#1");
        // still → nach Nachlauf aus
        for (int i = 0; i < 100; i++) m.ApplyMeters(new Dictionary<Guid, (double, double)>(), 0.05);
        Assert.True(!micVm.IsLiveInStream, "LIVE#2");
        // STR aus, aber Gruppe geht in den Stream → Warnung
        s.Routes.RemoveAll(r => r.Source == mic.Id && r.Target == stream.Id);
        s.Routes.Add(new RouteModel { Source = group.Id, Target = stream.Id });
        m.RecommitGraph();
        m.RebuildStreamReach();
        m.ApplyMeters(peaks, 0.03);
        Assert.True(micVm.IsLiveInStream && micVm.IsLiveWarning && m.HasLiveWarning && m.LiveWarningText.Contains(mic.Name), "LIVE#3");
        Assert.True(micVm.LiveToolTip.Contains(group.Name), "LIVE#4");
        // Räuspern: Mic gilt nicht als live
        m.SetCoughHeld(true);
        for (int i = 0; i < 40; i++) m.ApplyMeters(peaks, 0.05);
        Assert.True(!micVm.IsLiveInStream, "LIVE#5");
    }

    [Test("Meter: Pegel kommen ohne PropertyChanged an (Anzeige holt sie im Takt), Clip wird weiter gemeldet")]
    public static void MetersWithoutNotifications()
    {
        var (s, mic, _, _, _, _) = Setup();
        var m = new MixerViewModel(s, MixerMode.Engine, new LiveSink());
        var micVm = m.Find(mic.Id)!;
        var names = new List<string>();
        micVm.PropertyChanged += (_, e) => names.Add(e.PropertyName ?? "");
        for (int i = 0; i < 30; i++)
            m.ApplyMeters(new Dictionary<Guid, (double, double)> { [mic.Id] = (0.1 + i * 0.01, 0.1) }, 0.033);
        Assert.True(micVm.MeterFractionL > 0.3, "METER#1 Wert liegt an");
        Assert.True(!names.Any(n => n.StartsWith("MeterFraction") || n.StartsWith("PeakHold")), "METER#2 keine Pegel-Meldungen");
        m.ApplyMeters(new Dictionary<Guid, (double, double)> { [mic.Id] = (1.5, 1.5) }, 0.033);
        Assert.True(micVm.ClipLatched && names.Contains(nameof(StripViewModel.ClipLatched)), "METER#3 Clip gemeldet");
    }

    [Test("Meter folgt dem Fader auch auf der Faderebene Personal/Stream (Send-Pegel), Kanal-Fader-Ebene = Kanalpegel")]
    public static void MeterFollowsSendFader()
    {
        var s = DefaultSession.Create();
        var main = s.FindRole(GasRoles.Monitor)!;
        var music = s.Strips.First(x => x.Kind == StripKind.Input && s.Routes.Any(r => r.Source == x.Id && r.Target == main.Id));
        var m = new MixerViewModel(s, MixerMode.Engine, new LiveSink());
        m.SelectListen(false);
        var vm = m.Find(music.Id)!;
        Assert.True(vm.IsShowingSend, "SEND#0 Personal zeigt den MAIN-Send");
        var peaks = new Dictionary<Guid, (double, double)> { [music.Id] = (0.5, 0.5) };
        m.ApplyMeters(peaks, 0.03);
        var at0 = vm.MeterFractionL;
        vm.FaderDb = -20;
        m.ApplyMeters(peaks, 0.03);
        Assert.True(vm.MeterFractionL < at0 - 0.2, $"SEND#1 leiser gezogen → Meter fällt ({at0:0.00} → {vm.MeterFractionL:0.00})");
        vm.FaderDb = 0;
        m.ApplyMeters(peaks, 0.03);
        Assert.Near(at0, vm.MeterFractionL, 0.01);
        m.IsChannelFaderLayer = true;
        Assert.True(!vm.IsShowingSend && Math.Abs(vm.MeterFractionL - at0) < 0.01, "SEND#2 Kanal-Fader-Ebene: Kanalpegel");
        // Limiter −29 dB: Send +12 dB bleibt auf dem Meter und im Graphen an der Grenze
        m.IsChannelFaderLayer = false;
        m.SelectListen(false);
        vm.FaderDb = 12;
        vm.SetLimiter(-29);
        vm.EndGesture();
        m.ApplyMeters(peaks, 0.03);
        Assert.Near((-29 + 60) / 66.0, vm.MeterFractionL, 0.01);
        var g = GdlStudio.Core.Engine.EngineProtocol.ApplyGraph(s);
        var toMain = g["routes"]!.AsArray().First(r => (string)r!["source"]! == music.Id.ToString() && (string)r!["target"]! == main.Id.ToString())!;
        Assert.True(toMain["limitDb"] is not null && (double)toMain["limitDb"]! == -29, "SEND#3 Route trägt die Limiter-Grenze");
        vm.LimiterOff();
        g = GdlStudio.Core.Engine.EngineProtocol.ApplyGraph(s);
        toMain = g["routes"]!.AsArray().First(r => (string)r!["source"]! == music.Id.ToString() && (string)r!["target"]! == main.Id.ToString())!;
        Assert.True(toMain["limitDb"] is null, "SEND#4 Limiter aus: keine Grenze an der Route");
    }

    [Test("Aufnahme: Format in den Einstellungen, im startRecording-Befehl und Rettungsmeldung im Meter-Ereignis")]
    public static void RecordFormatAndRecovery()
    {
        var st = new GdlStudio.Core.Settings.AppSettings { RecordFormat = "ogg" }.Normalize();
        Assert.True(st.RecordFormat == "wav32f", "FMT#1 unbekanntes Format → WAV 32");
        st.RecordFormat = "flac";
        Assert.True(st.Clone().Normalize().RecordFormat == "flac", "FMT#2 FLAC bleibt");
        var vm = new SettingsViewModel(st);
        Assert.True(vm.RecordFormatIndex == 3 && vm.RecordFormatHint.Contains("Absturzsicher"), "FMT#3 Auswahl + Hinweis");
        vm.RecordFormatIndex = 4;
        Assert.True(vm.RecordFormatHint.Contains("WAV"), "FMT#4 MP3-Hinweis");
        var s = DefaultSession.Create();
        var req = GdlStudio.Core.Engine.EngineProtocol.StartRecording("C:/x", "S", false, s.Strips.Take(1), "mp3");
        Assert.True((string)req["format"]! == "mp3", "FMT#5 Befehl trägt das Format");
        var json = System.Text.Json.JsonDocument.Parse("""{"event":"meters","m":[],"rec":-1,"conv":2,"recovered":{"dir":"C:/a","files":3,"seconds":61.5,"error":""}}""");
        var f = GdlStudio.Core.Engine.EngineProtocol.ParseMeters(json.RootElement)!;
        Assert.True(f.Converting == 2 && f.Recovered is { Files: 3, Directory: "C:/a" }, "FMT#6 Umwandlung + Rettung gelesen");
        var json2 = System.Text.Json.JsonDocument.Parse("""{"event":"meters","m":[]}""");
        Assert.True(GdlStudio.Core.Engine.EngineProtocol.ParseMeters(json2.RootElement)!.Recovered is null, "FMT#7 ohne Rettung null");
    }

    [Test("Aufnahme: Marker-Befehl, Restplatz-Anzeige, Auto-Stopp-Meldung und Marker-Hotkey")]
    public static void RecordMarkerAndDisk()
    {
        var req = GdlStudio.Core.Engine.EngineProtocol.AddMarker("Intro");
        Assert.True((string)req["cmd"]! == "addMarker" && (string)req["label"]! == "Intro", "MK#1");
        Assert.True(!GdlStudio.Core.Engine.EngineProtocol.AddMarker().ContainsKey("label"), "MK#2 ohne Name");
        var j = System.Text.Json.JsonDocument.Parse("""{"event":"meters","m":[],"rec":12.5,"recLeft":420,"recStop":{"reason":"disk","dir":"E:/x","seconds":12.5,"files":["E:/x/01 Mic.wav"]}}""");
        var f = GdlStudio.Core.Engine.EngineProtocol.ParseMeters(j.RootElement)!;
        Assert.True(f.RecordSecondsLeft == 420 && f.RecordStopped is { } st && st.GetProperty("reason").GetString() == "disk", "MK#3 recLeft + recStop");
        var j2 = System.Text.Json.JsonDocument.Parse("""{"event":"meters","m":[],"rec":-1}""");
        var f2 = GdlStudio.Core.Engine.EngineProtocol.ParseMeters(j2.RootElement)!;
        Assert.True(f2.RecordSecondsLeft < 0 && f2.RecordStopped is null, "MK#4 Standardwerte");
        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Demo);
        m.SetRecordingSeconds(10, 3600);
        Assert.True(m.IsRecording && !m.DiskLow, "MK#5 genug Platz");
        m.SetRecordingSeconds(11, 420);
        Assert.True(m.DiskLow && m.DiskLeftText.Contains("07:00") && m.RecordToolTip.Contains("knapp"), "MK#6 knapp: " + m.DiskLeftText);
        m.SetRecordingSeconds(-1, 420);
        Assert.True(!m.DiskLow, "MK#7 ohne Aufnahme keine Warnung");
        var st2 = new GdlStudio.Core.Settings.AppSettings().Normalize();
        Assert.True(st2.Hotkeys[GdlStudio.Core.Settings.HotkeyDefaults.Marker] == "Ctrl+Alt+K", "MK#8 Hotkey-Standard");
    }

    [Test("Routing-Matrix: Suche filtert Quellen und Ziele, „Nur belegte“, Neuaufbau behält den Filter")]
    public static void MatrixFilter()
    {
        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Demo);
        var mx = new RoutingMatrixViewModel(m);
        int rows = mx.Rows.Count, cols = mx.Targets.Count;
        Assert.True(rows > 5 && cols > 3 && mx.FilterInfo == "", "MF#1 ungefiltert");
        var music = m.Session.Strips.First(x => x.Name == "Music");
        var musicTargets = m.Session.Routes.Where(r => r.Enabled && r.Source == music.Id).Select(r => r.Target).ToHashSet();
        mx.FilterText = "music";
        Assert.True(mx.Rows.Any(r => r.Source.Id == music.Id) && mx.Rows.Count < rows, $"MF#2 Music-Zeile da, weniger Zeilen ({mx.Rows.Count}/{rows})");
        Assert.True(musicTargets.All(t => mx.Targets.Any(c => c.Model.Id == t)), "MF#3 alle Ziele von Music sichtbar");
        var stream = m.StreamStrip!;
        mx.FilterText = "Stream";
        Assert.True(mx.Targets.Any(t => t.Model.Id == stream.Id) && mx.Targets.Count < cols, "MF#3b Stream-Spalte, weniger Spalten");
        Assert.True(m.Session.Routes.Where(r => r.Enabled && r.Target == stream.Id).All(r => mx.Rows.Any(x => x.Source.Id == r.Source) || !mx.Rows.Any()),
            "MF#3c alles, was Stream speist, ist sichtbar");
        mx.FilterText = "xyz-gibtsnicht";
        Assert.True(mx.Rows.Count == 0 && mx.FilterInfo == "Nichts gefunden", "MF#4 nichts");
        mx.FilterText = "";
        mx.OnlyActive = true;
        var active = m.Session.Routes.Where(r => r.Enabled).ToList();
        Assert.True(mx.Rows.All(r => active.Any(a => a.Source == r.Source.Id)) && mx.Rows.Count <= rows, "MF#5 nur belegte Quellen");
        Assert.True(mx.Targets.All(t => active.Any(a => a.Target == t.Model.Id)), "MF#6 nur belegte Ziele");
        mx.Rebuild();
        Assert.True(mx.OnlyActive && mx.FilterInfo.Contains("von"), "MF#7 Filter bleibt nach Neuaufbau");
    }

    [Test("Solo: AFL nach dem Fader, PFL vor dem Fader, nur Monitor, gespeichert, Undo, alle aus")]
    public static void SoloPflAfl()
    {
        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Demo);
        var music = m.AllStrips.First(x => x.Name == "Music");
        var monitor = m.MonitorStrip!;
        Assert.True(m.SoloMode == SoloMode.Afl && m.SoloModeText == "AFL", "SO#1 Standard AFL");
        music.Solo = true;
        var g = GdlStudio.Core.Engine.EngineProtocol.Compile(m.Session);
        var solo = g.Routes.Where(r => r.Target == monitor.Id).ToList();
        Assert.True(solo.Count == 1 && solo[0].Source == music.Id && solo[0].Tap == Tap.PostFader, "SO#2 AFL = post-fader");
        m.ToggleSoloMode();
        g = GdlStudio.Core.Engine.EngineProtocol.Compile(m.Session);
        Assert.True(g.Routes.Single(r => r.Target == monitor.Id).Tap == Tap.PreFader && m.SoloModeText == "PFL", "SO#3 PFL = pre-fader");
        var stream = m.StreamStrip!;
        Assert.True(g.Routes.Any(r => r.Target == stream.Id), "SO#4 Stream bleibt unverändert");
        var back = GdlStudio.Core.Settings.SessionStore.Deserialize(GdlStudio.Core.Settings.SessionStore.Serialize(m.Session))!;
        Assert.True(back.SoloMode == SoloMode.Pfl, "SO#5 gespeichert");
        m.Undo.Undo();
        Assert.True(m.SoloMode == SoloMode.Afl, "SO#6 Undo");
        var mic = m.AllStrips.First(x => x.Name == "Mic 1");
        mic.Solo = true;
        m.ClearSolo();
        Assert.True(!m.AnySolo && !music.Solo && !mic.Solo, "SO#7 alle aus");
        m.Undo.Undo();
        Assert.True(music.Solo && mic.Solo, "SO#8 Undo stellt beide wieder her");
    }

    [Test("Soundboard: Pads belegen, Befehle an den Host, Spielstand, Kanal einrichten, Hotkeys, Einstellungen")]
    public static void Soundboard()
    {
        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Demo);
        var sent = new List<System.Text.Json.Nodes.JsonObject>();
        var okReply = new GdlStudio.Core.Engine.EngineReply(true, System.Text.Json.JsonDocument.Parse("{\"ok\":true,\"playing\":true}").RootElement, null, null);
        var settings = new GdlStudio.Core.Soundboard.SoundboardSettings();
        var sb = new SoundboardViewModel(m, settings, req => { sent.Add(req); return Task.FromResult(okReply); });
        Assert.True(sb.Pads.Count == 16 && sb.Pads.All(p => p.IsEmpty) && sb.Columns == 4, "SB#1 16 leere Pads");
        var id = sb.Pads[0].Id;
        int saved = 0;
        sb.SettingsChanged += (_, _) => saved++;
        Assert.True(!sb.AssignFileAsync(id, "C:/x/notiz.txt").Result && sb.Status.Contains("Keine Audiodatei"), "SB#2 keine Audiodatei");
        Assert.True(sb.AssignFileAsync(id, "C:/Sounds/Airhorn.mp3").Result, "SB#3 belegt");
        Assert.True(sb.Pads[0].Name == "Airhorn" && sb.Pads[0].Model.GainDb == -6 && saved == 1, "SB#4 Name aus Datei, Standardpegel, gespeichert");
        Assert.True((string)sent[^1]["cmd"]! == "sbLoad" && (string)sent[^1]["path"]! == "C:/Sounds/Airhorn.mp3", "SB#5 vorgeladen");
        sb.PressAsync(id).Wait();
        var press = sent[^1];
        Assert.True((string)press["cmd"]! == "sbPress" && (string)press["mode"]! == "once" && (double)press["gainDb"]! == -6, "SB#6 sbPress");
        Assert.True(sb.Status.Contains("Kein Kanal"), "SB#7 Hinweis ohne Kanal");
        var ch = sb.EnsureChannel();
        Assert.True(ch is not null && ch.Model.InputBinding == SoundboardViewModel.PlayerBinding && sb.HasChannel, "SB#8 Kanal eingerichtet: " + ch?.Name);
        sb.Update(id, p => p with { Mode = "hold", Hotkey = "Ctrl+Alt+Num1", Exclusive = true });
        sb.ReleaseAsync(id).Wait();
        Assert.True((string)sent[^1]["cmd"]! == "sbRelease", "SB#9 Halten: Loslassen gesendet");
        var count = sent.Count;
        sb.Update(id, p => p with { Mode = "once" });
        sb.ReleaseAsync(id).Wait();
        Assert.True(sent.Count == count, "SB#10 Einmal: kein Release");
        var hk = sb.Hotkeys().ToList();
        Assert.True(hk.Count == 1 && SoundboardViewModel.TryPadAction(hk[0].Action, out var hid) && hid == id, "SB#11 Pad-Hotkey");
        sb.ApplyState(new Dictionary<Guid, (double, double)> { [id] = (1.0, 4.0) });
        Assert.True(sb.Pads[0].IsPlaying && Math.Abs(sb.Pads[0].Progress - 0.25) < 1e-9 && sb.Pads[0].RemainingText == "-0:03", "SB#12 Spielstand " + sb.Pads[0].RemainingText);
        sb.ApplyState(new Dictionary<Guid, (double, double)>());
        Assert.True(!sb.Pads[0].IsPlaying && sb.Pads[0].Progress == 0, "SB#13 gestoppt");
        sb.Swap(id, sb.Pads[5].Id);
        Assert.True(sb.Pads[5].Name == "Airhorn" && sb.Pads[0].IsEmpty && sb.Pads[5].Id == id, "SB#14 getauscht (ID wandert mit – geladener Klang bleibt gültig)");
        sb.AddRow();
        Assert.True(sb.Pads.Count == 20, "SB#15 Reihe hinzu");
        sb.ClearAsync(sb.Pads[5].Id).Wait();
        Assert.True(sb.Pads[5].IsEmpty && (string)sent[^1]["cmd"]! == "sbUnload", "SB#16 geleert");
        // Einstellungen: Pads überleben Speichern/Laden, ungültige Werte werden korrigiert
        var st = new GdlStudio.Core.Settings.AppSettings();
        st.Soundboard.Pads.Add(new GdlStudio.Core.Soundboard.SoundPad { Path = "a.wav", Mode = "quatsch", GainDb = 99, ColorHex = "rot" });
        st.Normalize();
        var p0 = st.Soundboard.Pads[0];
        Assert.True(p0.Mode == "once" && p0.GainDb == 12 && p0.ColorHex.StartsWith('#') && st.Soundboard.Pads.Count == 16, "SB#17 Normalisieren");
        var json = System.Text.Json.JsonSerializer.Serialize(st);
        var back = System.Text.Json.JsonSerializer.Deserialize<GdlStudio.Core.Settings.AppSettings>(json)!.Normalize();
        Assert.True(back.Soundboard.Pads[0].Path == "a.wav" && back.Soundboard.Pads[0].Id == p0.Id, "SB#18 Speichern/Laden");
        var mf = GdlStudio.Core.Engine.EngineProtocol.ParseMeters(System.Text.Json.JsonDocument.Parse($$"""{"event":"meters","m":[],"sb":[{"p":"{{id}}","t":0.5,"d":2}]}""").RootElement)!;
        Assert.True(mf.Soundboard.TryGetValue(id, out var ps) && ps.Length == 2, "SB#19 sb im Meter-Ereignis");
    }

    [Test("MIDI: Lernen, Noten/CC auf Ziele, Pickup ohne Sprung, Rückmeldung nur bei Änderung, Ziele-Liste")]
    public static void Midi()
    {
        using var _ = new System.Threading.CancellationTokenSource();
        var st = new GdlStudio.Core.Midi.MidiSettings();
        var r = new GdlStudio.Core.Midi.MidiRouter(st);
        GdlStudio.Core.Midi.MidiBinding? learned = null;
        r.Learned += b => learned = b;
        r.BeginLearn("mute:abc");
        Assert.True(r.Handle(new("X-Touch", 0x80, 36, 0)).Count == 0 && learned is null, "MI#1 Note-Off lernt nicht");
        r.Handle(new("X-Touch", 0x91, 36, 100));  // Note On, Kanal 2
        Assert.True(learned is { Kind: GdlStudio.Core.Midi.MidiKind.Note, Channel: 2, Number: 36, Device: "X-Touch", Target: "mute:abc" } && r.LearnTarget is null, "MI#2 gelernt");
        var c = r.Handle(new("X-Touch", 0x91, 36, 127));
        Assert.True(c.Count == 1 && c[0].Target == "mute:abc" && c[0].Phase == GdlStudio.Core.Midi.MidiPhase.Press, "MI#3 Druck");
        c = r.Handle(new("X-Touch", 0x91, 36, 0));
        Assert.True(c.Count == 1 && c[0].Phase == GdlStudio.Core.Midi.MidiPhase.Release, "MI#4 Note On mit 0 = Loslassen");
        Assert.True(r.Handle(new("Anderes", 0x91, 36, 127)).Count == 0, "MI#5 anderes Gerät");
        Assert.True(r.Handle(new("X-Touch", 0x90, 36, 127)).Count == 0, "MI#6 anderer Kanal");
        // Fader mit Pickup: GAS steht bei 0,5 → Regler bei 0,1 bewirkt nichts, erst beim Erreichen
        r.BeginLearn("fader:f1");
        r.Handle(new("X-Touch", 0xB0, 7, 10));
        double cur = 0.5;
        r.CurrentValue = t => t == "fader:f1" ? cur : null;
        Assert.True(r.Handle(new("X-Touch", 0xB0, 7, 13)).Count == 0, "MI#7 Pickup: noch weit weg");
        Assert.True(r.Handle(new("X-Touch", 0xB0, 7, 40)).Count == 0, "MI#8 Pickup: näher, aber noch nicht da");
        var f = r.Handle(new("X-Touch", 0xB0, 7, 70));  // überquert 0,5
        Assert.True(f.Count == 1 && Math.Abs(f[0].Value - 70 / 127.0) < 1e-9, "MI#9 übernommen beim Überqueren");
        cur = 70 / 127.0;
        Assert.True(r.Handle(new("X-Touch", 0xB0, 7, 72)).Count == 1, "MI#10 folgt danach direkt");
        cur = 0.1;  // in GAS mit der Maus verstellt
        r.ResetPickup("fader:f1");
        Assert.True(r.Handle(new("X-Touch", 0xB0, 7, 90)).Count == 0, "MI#11 nach Mausänderung wieder Pickup");
        st.Pickup = false;
        Assert.True(r.Handle(new("X-Touch", 0xB0, 7, 90)).Count == 1, "MI#12 ohne Pickup sofort");
        // CC auf Schaltziel (Taster sendet CC 127/0)
        r.BeginLearn("action:cough");
        r.Handle(new("Deck", 0xB0, 20, 127));
        c = r.Handle(new("Deck", 0xB0, 20, 127));
        Assert.True(c.Count == 1 && c[0].Phase == GdlStudio.Core.Midi.MidiPhase.Press, "MI#13 CC-Taster drückt");
        // Rückmeldung
        var outp = r.Feedback("mute:abc", 1, b => b.Device);
        Assert.True(outp.Count == 1 && outp[0].Packed == (0x91u | (36u << 8) | (127u << 16)), "MI#14 LED an");
        Assert.True(r.Feedback("mute:abc", 1, b => b.Device).Count == 0, "MI#15 keine Wiederholung");
        Assert.True(r.Feedback("mute:abc", 0, b => b.Device)[0].Packed == (0x91u | (36u << 8)), "MI#16 LED aus");
        Assert.True(r.Feedback("fader:f1", 0.5, b => b.Device)[0].Packed == (0xB0u | (7u << 8) | (64u << 16)), "MI#17 Motorfader-Wert");
        st.Enabled = false;
        Assert.True(r.Handle(new("X-Touch", 0x91, 36, 127)).Count == 0, "MI#18 aus = nichts");
        // Einstellungen: doppelte Tasten zusammengefasst, Bereiche begrenzt, speichern/laden
        var s2 = new GdlStudio.Core.Settings.AppSettings();
        s2.Midi.Bindings.Add(new() { Kind = GdlStudio.Core.Midi.MidiKind.Note, Number = 200, Channel = 0, Target = "a" });
        s2.Midi.Bindings.Add(new() { Kind = GdlStudio.Core.Midi.MidiKind.Note, Number = 127, Channel = 1, Target = "b" });
        s2.Midi.Bindings.Add(new() { Target = "" });
        s2.Normalize();
        Assert.True(s2.Midi.Bindings.Count == 1 && s2.Midi.Bindings[0].Target == "b", "MI#19 Normalisieren");
        var back = System.Text.Json.JsonSerializer.Deserialize<GdlStudio.Core.Settings.AppSettings>(System.Text.Json.JsonSerializer.Serialize(s2))!.Normalize();
        Assert.True(back.Midi.Bindings.Count == 1 && back.Midi.Pickup, "MI#20 Speichern/Laden");
        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Demo);
        var targets = GdlStudio.Core.Midi.MidiTargets.All(m, null);
        var mic = m.AllStrips.First(x => x.Name == "Mic 1");
        Assert.True(targets.Any(t => t.Id == $"fader:{mic.Id:N}") && targets.Any(t => t.Id == "action:marker") && targets.Any(t => t.Id == "record"), "MI#21 Ziele");
        Assert.True(GdlStudio.Core.Midi.MidiTargets.Parse($"fader:{mic.Id:N}") is ("fader", var id, _) && id == mic.Id, "MI#22 Ziel zerlegen");
        var msg = GdlStudio.Core.Midi.MidiMessage.FromPacked("d", 0x007F2491u);
        Assert.True(msg.IsNoteOn && msg.Channel == 2 && msg.Data1 == 0x24 && msg.Data2 == 0x7F, "MI#23 Packen");
    }

    [Test("Updater: Signatur, Manipulation, fremder Schlüssel, Ordner-Quelle, nur neuere Stände, Download mit Prüfsumme")]
    public static void Updater()
    {
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        using var other = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var pub = key.ExportSubjectPublicKeyInfo();
        var dir = Path.Combine(Path.GetTempPath(), "gas-upd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var setup = Enumerable.Range(0, 100_000).Select(i => (byte)(i * 7)).ToArray();
        File.WriteAllBytes(Path.Combine(dir, "GAS-Setup.exe"), setup);
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(setup)).ToLowerInvariant();
        var m = new GdlStudio.Core.Update.UpdateManifest { Build = "202612291530", Version = "2.0.0", File = "GAS-Setup.exe", Size = setup.Length, Sha256 = sha, Notes = "MIDI und Soundboard" }.Sign(key);
        Assert.True(m.Verify(pub) && m.Problem() is null, "UP#1 gültig");
        Assert.True(!(m with { Notes = "anders" }).Verify(pub), "UP#2 verändert = ungültig");
        Assert.True(!m.Sign(other).Verify(pub), "UP#3 fremder Schlüssel = ungültig");
        Assert.True((m with { File = "..\\evil.exe" }).Problem() is not null && (m with { Build = "2026" }).Problem() is not null, "UP#4 Unsinn erkannt");
        File.WriteAllText(Path.Combine(dir, "gas-update.json"), m.ToJson());
        var svc = new GdlStudio.Core.Update.UpdateService(pub);
        var r = svc.CheckAsync(dir, "202612281200").Result;
        Assert.True(r.Available && r.Manifest!.Build == "202612291530" && r.Message.Contains("Update verfügbar"), "UP#5 neuer Stand gefunden: " + r.Message);
        Assert.True(!svc.CheckAsync(dir, "202612291530").Result.Available, "UP#6 gleicher Stand = aktuell");
        Assert.True(!svc.CheckAsync(dir, "202701010000").Result.Available, "UP#7 neuerer installiert = aktuell");
        Assert.True(svc.CheckAsync("http://example.com/x", "1").Result.Message.Contains("HTTPS"), "UP#8 http abgelehnt");
        Assert.True(!new GdlStudio.Core.Update.UpdateService([]).CheckAsync(dir, "1").Result.Available, "UP#9 ohne Schlüssel aus");
        File.WriteAllText(Path.Combine(dir, "gas-update.json"), m.Sign(other).ToJson());
        Assert.True(svc.CheckAsync(dir, "1").Result.Message.Contains("Signatur ungültig"), "UP#10 gefälschtes Manifest");
        var file = svc.DownloadAsync(dir, m).Result;
        Assert.True(File.ReadAllBytes(file).SequenceEqual(setup), "UP#11 heruntergeladen und geprüft");
        File.WriteAllBytes(Path.Combine(dir, "GAS-Setup.exe"), [.. setup.Take(setup.Length - 1), (byte)1]);
        Exception? bad = null;
        try { svc.DownloadAsync(dir, m).Wait(); } catch (AggregateException ex) { bad = ex.InnerException; }
        Assert.True(bad is InvalidDataException ide && ide.Message.Contains("Prüfsumme") && !File.Exists(file), "UP#12 falsche Prüfsumme verworfen: " + bad?.Message);
        Assert.True(GdlStudio.Core.Update.UpdateService.ManifestLocation("https://x.de/gas") == "https://x.de/gas/gas-update.json"
                    && GdlStudio.Core.Update.UpdateService.SetupLocation("https://x.de/gas/gas-update.json", "Setup 1.exe") == "https://x.de/gas/Setup%201.exe", "UP#13 Adressen");
        Assert.True(GdlStudio.Core.Update.UpdateManifest.BuildText("202612291530").StartsWith("29.12.2026"), "UP#14 Stand lesbar");
        Directory.Delete(dir, true);
    }

    [Test("VST3: Plugins einfügen, Reihenfolge, Überbrücken, Zustände übernehmen, Absturz melden, Sitzung speichern")]
    public static void Vst()
    {
        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Demo);
        var sent = new List<System.Text.Json.Nodes.JsonObject>();
        string reply = "{\"ok\":true}";
        var vm = new PluginsViewModel(m, req => { sent.Add(req); return Task.FromResult(new GdlStudio.Core.Engine.EngineReply(true, System.Text.Json.JsonDocument.Parse(reply).RootElement, null, null)); });
        reply = "{\"ok\":true,\"plugins\":[{\"path\":\"C:/VST3/Comp.vst3\",\"uid\":\"0123456789ABCDEF0123456789ABCDEF\",\"name\":\"Comp\",\"vendor\":\"X\",\"version\":\"1\",\"category\":\"Fx|Dynamics\"},{\"path\":\"C:/VST3/Rev.vst3\",\"uid\":\"FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF\",\"name\":\"Rev\",\"vendor\":\"\",\"version\":\"1\",\"category\":\"Fx|Reverb\"}],\"errors\":[]}";
        var list = vm.ScanAsync(true).Result;
        Assert.True(list.Count == 2 && list[0].Title == "Comp (X)" && (bool)sent[^1]["rescan"]!, "VS#1 Suche");
        reply = "{\"ok\":true}";
        var mic = m.Session.Strips.First(x => x.Name == "Mic 1");
        Assert.True(vm.AddAsync(mic, list[0]).Result && vm.AddAsync(mic, list[1]).Result, "VS#2 eingefügt");
        Assert.True(mic.Inserts.Count == 2 && (string)sent[^1]["cmd"]! == "vstAdd" && (string)sent[^1]["uid"]! == list[1].Uid, "VS#3 vstAdd");
        vm.MoveAsync(mic, mic.Inserts[1], -1).Wait();
        Assert.True(mic.Inserts[0].Name == "Rev" && (int)sent[^1]["index"]! == 0, "VS#4 verschoben");
        vm.SetBypassAsync(mic, mic.Inserts[0], true).Wait();
        Assert.True(mic.Inserts[0].Bypass && (bool)sent[^1]["bypass"]!, "VS#5 überbrückt");
        reply = $$"""{"ok":true,"states":[{"node":"{{mic.Id}}","slot":"{{mic.Inserts[1].Slot}}","state":"QUJD"}]}""";
        Assert.True(vm.RefreshStatesAsync().Result && mic.Inserts[1].State == "QUJD", "VS#6 Zustand übernommen");
        Assert.True(!vm.RefreshStatesAsync().Result, "VS#7 unverändert = keine Änderung");
        // Speichern/Laden der Sitzung samt Plugins
        var json = GdlStudio.Core.Settings.SessionStore.Serialize(m.Session);
        var back = GdlStudio.Core.Settings.SessionStore.Deserialize(json)!;
        var mic2 = back.Strips.First(x => x.Id == mic.Id);
        Assert.True(mic2.Inserts.Count == 2 && mic2.Inserts[0].Bypass && mic2.Inserts[1].State == "QUJD" && mic2.Inserts[0].Slot == mic.Inserts[0].Slot, "VS#8 gespeichert");
        // Neu laden nach Verbindung: erst leeren, dann alle in Reihenfolge
        sent.Clear();
        reply = "{\"ok\":true}";
        vm.SyncAllAsync().Wait();
        Assert.True((string)sent[0]["cmd"]! == "vstClear" && sent.Count == 3 && (string)sent[1]["slot"]! == mic.Inserts[0].Slot && (string)sent[2]["state"]! == "QUJD", "VS#9 Abgleich");
        vm.ApplyFaults([(mic.Id, mic.Inserts[1].Slot)]);
        Assert.True(vm.IsFaulted(mic.Inserts[1]) && vm.Status.Contains("abgestürzt"), "VS#10 Absturz gemeldet");
        vm.RemoveAsync(mic, mic.Inserts[0]).Wait();
        Assert.True(mic.Inserts.Count == 1 && (string)sent[^1]["cmd"]! == "vstRemove", "VS#11 entfernt");
        var mf = GdlStudio.Core.Engine.EngineProtocol.ParseMeters(System.Text.Json.JsonDocument.Parse($$"""{"event":"meters","m":[],"vstFault":[{"node":"{{mic.Id}}","slot":"s9"}]}""").RootElement)!;
        Assert.True(mf.VstFaults.Count == 1 && mf.VstFaults[0].Slot == "s9", "VS#12 Absturz im Meter-Ereignis");
    }

    [Test("Lautheit: 3-s-Kurzzeit und 0,4-s-Momentan aus den Meterfenstern, Bewertung zu leise/gut/zu laut")]
    public static void Loudness()
    {
        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Demo);
        var st = m.StreamStrip!;
        Assert.True(m.StreamLufsVerdict == "still", "LUFS#1");
        for (int i = 0; i < 100; i++) m.ApplyLoudness(new Dictionary<Guid, double> { [st.Id] = -14 }, 0.033);
        Assert.Near(-14, m.StreamLufsShort, 0.05, "LUFS#2");
        Assert.True(m.StreamLufsVerdict == "gut" && m.StreamLufsText.Contains("14,0") || m.StreamLufsText.Contains("14.0"), "LUFS#3");
        // halbe Zeit still, halbe −14 → Mittel der Energie = −17 LUFS
        for (int i = 0; i < 45; i++) m.ApplyLoudness(new Dictionary<Guid, double> { [st.Id] = -14 }, 0.0333);
        for (int i = 0; i < 45; i++) m.ApplyLoudness(new Dictionary<Guid, double>(), 0.0333);
        Assert.Near(-14 - 3.01, m.StreamLufsShort, 0.6, "LUFS#4");
        Assert.True(double.IsNegativeInfinity(m.StreamLufsMomentary), "LUFS#5");
        for (int i = 0; i < 100; i++) m.ApplyLoudness(new Dictionary<Guid, double> { [st.Id] = -6 }, 0.033);
        Assert.True(m.StreamLufsVerdict == "zu laut", "LUFS#6");
        for (int i = 0; i < 100; i++) m.ApplyLoudness(new Dictionary<Guid, double> { [st.Id] = -30 }, 0.033);
        Assert.True(m.StreamLufsVerdict == "zu leise", "LUFS#7");
        // Meter-Ereignis mit k wird gelesen
        var doc = System.Text.Json.JsonDocument.Parse($$"""{"event":"meters","m":[{"n":"{{st.Id}}","l":0.1,"r":0.1,"k":-15.5}]}""");
        var f = EngineProtocol.ParseMeters(doc.RootElement)!;
        Assert.Near(-15.5, f.Loudness[st.Id], 1e-9, "LUFS#8");
    }

    [Test("Schnellaktionen: Mics stumm/an, Ducking aus/wieder an, Personal↔Stream")]
    public static void QuickActions()
    {
        var s = DefaultSession.Create();
        var m = new MixerViewModel(s, MixerMode.Demo);
        var mics = m.AllStrips.Where(x => x.Kind == StripKind.Input && GasRoles.IsMic(x.Model.Role)).ToList();
        m.ToggleMicMute();
        Assert.True(mics.All(x => x.Model.Mute), "QA#1");
        m.ToggleMicMute();
        Assert.True(mics.All(x => !x.Model.Mute), "QA#2");
        var music = m.AllStrips.First(x => x.Kind == StripKind.Input && !GasRoles.IsMic(x.Model.Role));
        music.Model.Dynamics.DuckSource = mics[0].Id;
        m.SetDspEnabled(music, DspKind.Duck, true);
        m.ToggleDucking();
        Assert.True(!music.Model.Dynamics.DuckEnabled, "QA#3");
        m.ToggleDucking();
        Assert.True(music.Model.Dynamics.DuckEnabled, "QA#4");
        m.ToggleListen();
        Assert.True(m.IsStreamPreview, "QA#5");
        m.ToggleListen();
        Assert.True(!m.IsStreamPreview && m.MainHearsPersonal, "QA#6");
    }

    [Test("Kanal-Editor: ausgeblendete Kanäle gedimmt sichtbar mit Auge, Auge blendet um, Alle einblenden, Züge werden nicht neu gebaut")]
    public static void ChannelEditor()
    {
        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Demo);
        var a = m.VisibleStrips[1];
        var b = m.VisibleStrips[2];
        m.SetStripHidden(a, true);
        Assert.True(!m.VisibleStrips.Contains(a) && !a.ShowEye, "EDIT#1");
        var changes = 0;
        m.VisibleStrips.CollectionChanged += (_, e) => changes++;
        m.BeginLayoutEdit();
        Assert.True(m.VisibleStrips.Contains(a) && a.ShowEye && a.EditOpacity < 1 && b.EditOpacity == 1, "EDIT#2");
        Assert.True(changes == 1, $"EDIT#3 nur eingefügt ({changes})");
        a.ToggleHidden();
        Assert.True(!a.IsHidden && a.EditOpacity == 1 && m.VisibleStrips.Contains(a), "EDIT#4");
        b.ToggleHidden();
        Assert.True(b.IsHidden && m.VisibleStrips.Contains(b), "EDIT#5 bleibt im Editor sichtbar");
        m.SaveLayoutEdit();
        Assert.True(!m.VisibleStrips.Contains(b) && !b.ShowEye, "EDIT#6");
        Assert.True(m.HiddenCount == 1, "EDIT#7");
        m.ShowAllHidden();
        Assert.True(m.HiddenCount == 0 && m.VisibleStrips.Contains(b), "EDIT#8");
        // Verschieben verschiebt nur einen Zug
        var first = m.VisibleStrips[0];
        changes = 0;
        m.MoveStripBy(first, 1);
        Assert.True(m.VisibleStrips[1] == first && changes <= 2, $"EDIT#9 ({changes})");
    }

    [Test("Hotkeys: Kombination lesen/schreiben, Standardbelegung, Unsinn wird verworfen; OBS-Anmeldung nach Protokoll")]
    public static void HotkeysAndObs()
    {
        Assert.True(HotkeyCombo.TryParse("Ctrl+Alt+C", out var c) && c.Ctrl && c.Alt && c.Key == 'C' && c.ToString() == "Ctrl+Alt+C", "HK#1");
        Assert.True(c.Display == "Strg+Alt+C", "HK#2");
        Assert.True(HotkeyCombo.TryParse("strg+umschalt+F5", out var f) && f.Shift && f.Key == 0x74, "HK#3");
        Assert.True(!HotkeyCombo.TryParse("C", out _), "HK#4 ohne Modifikator keine Buchstaben");
        Assert.True(HotkeyCombo.TryParse("F13", out _) && HotkeyCombo.TryParse("Pause", out _), "HK#5");
        Assert.True(!HotkeyCombo.TryParse("Ctrl+A+B", out _) && !HotkeyCombo.TryParse("Ctrl+Alt", out _), "HK#6");
        var st = new AppSettings { Hotkeys = new() { [HotkeyDefaults.Cough] = "Ctrl+Quatsch", [HotkeyDefaults.Bleep] = "" } }.Normalize();
        Assert.True(st.Hotkeys[HotkeyDefaults.Cough] == "" && st.Hotkeys[HotkeyDefaults.Bleep] == "" && st.Hotkeys[HotkeyDefaults.MicMute] == "Ctrl+Alt+M", "HK#7");
        var json = System.Text.Json.JsonSerializer.Serialize(new AppSettings { ObsRules = [new() { Scene = "BRB", MuteMic = true, Profile = "Pause" }] });
        Assert.True(json.Contains("BRB"), "HK#8");
        var clone = st.Clone();
        clone.Hotkeys[HotkeyDefaults.Duck] = "F14";
        Assert.True(st.Hotkeys[HotkeyDefaults.Duck] == "Ctrl+Alt+D", "HK#9 Klon unabhängig");
        // Beispiel aus der obs-websocket-Dokumentation
        Assert.Equal("1Ct943GAT+6YQUUX47Ia/ncufilbe6+oD6lY+5kaCu4=",
            ObsAuth.Compute("supersecretpassword", "lM1GncleQOaCu9lT1yeUZhFYnqhsLLP1G5lAGo3ixaI=", "+IxH4CnCiqpX1rM9scsNynZzbOe4KhDeYcTNS3PDaeY="), "OBS#1");
        var rules = new List<ObsSceneRule> { new() { Scene = "BRB", MuteMic = true } };
        Assert.True(ObsClient.RuleFor(rules, " brb")?.MuteMic == true && ObsClient.RuleFor(rules, "LIVE") is null, "OBS#2");
    }
}
