using GdlStudio.Core.Audio;
using GdlStudio.Core.Session;
using GdlStudio.Core.Theming;
using GdlStudio.Core.ViewModels;

namespace GdlStudio.Core.Tests;

public static class AudioMathTests
{
    [Test("Faderkennlinie: Unity bei 75 %, Grenzen, Monotonie, Roundtrip")]
    public static void FaderScaleBehaves()
    {
        Assert.Near(0.75, FaderScale.ToPosition(0), 1e-12);
        Assert.Near(0, FaderScale.ToDb(0.75), 1e-12);
        Assert.Equal(1.0, FaderScale.ToPosition(40));
        Assert.True(double.IsNegativeInfinity(FaderScale.ToDb(0)));
        Assert.Equal(0.0, FaderScale.ToPosition(double.NegativeInfinity));
        double prev = -1;
        for (int i = 1; i <= 1000; i++)
        {
            var p = i / 1000.0;
            var db = FaderScale.ToDb(p);
            Assert.True(db > prev || i == 1, $"monoton bei {p}");
            prev = db;
            Assert.Near(p, FaderScale.ToPosition(db), 1e-9, $"Roundtrip bei {p}");
        }
    }

    [Test("Fader-Eingabe: Text-Parsing und Formatierung")]
    public static void FaderParse()
    {
        Assert.True(FaderScale.TryParse("-6", out var a) && a == -6);
        Assert.True(FaderScale.TryParse("+3,5 dB", out var b) && b == 3.5);
        Assert.True(FaderScale.TryParse("-inf", out var c) && double.IsNegativeInfinity(c));
        Assert.True(FaderScale.TryParse("40", out var d) && d == 12);
        Assert.True(!FaderScale.TryParse("abc", out _));
        Assert.Equal("-∞", FaderScale.Format(double.NegativeInfinity));
        Assert.Equal("+3.5", FaderScale.Format(3.5));
        Assert.Equal("0.0", FaderScale.Format(0));
    }

    [Test("Meter-Ballistik: Anstieg sofort, Abfall 20 dB/s, Peak-Hold, Clip-Latch")]
    public static void MeterBallisticsBehave()
    {
        var m = new MeterBallistics();
        m.Update(0.5, 0.02);
        Assert.Near(-6.0206, m.DisplayDb, 1e-3);
        m.Update(0, 0.5);
        Assert.Near(-16.0206, m.DisplayDb, 1e-3);
        Assert.Near(-6.0206, m.PeakHoldDb, 1e-3, "Peak-Hold hält");
        m.Update(0, 1.1);
        Assert.True(m.PeakHoldDb < -30, "Peak-Hold fällt nach Haltezeit");
        Assert.True(!m.ClipLatched);
        m.Update(1.2, 0.02);
        m.Update(0, 5);
        Assert.True(m.ClipLatched, "Clip bleibt bis zum Zurücksetzen");
        m.ResetClip();
        Assert.True(!m.ClipLatched);
        m.Update(0, 10);
        Assert.True(double.IsNegativeInfinity(m.DisplayDb), "fällt bis -inf");
    }

    [Test("EQ: Bell-Gain im Zentrum, HPF -3 dB, Shelf-Asymptoten, neutral = 0 dB")]
    public static void EqResponse()
    {
        var bell = Biquad.Design(new EqBand(EqBandType.Bell, 1000, 6, 1), 48000);
        Assert.Near(6, bell.MagnitudeDb(1000, 48000), 0.01);
        Assert.Near(0, bell.MagnitudeDb(20, 48000), 0.1);
        var hpf = Biquad.Design(new EqBand(EqBandType.HighPass, 100, 0, 0.7071), 48000);
        Assert.Near(-3.01, hpf.MagnitudeDb(100, 48000), 0.05);
        Assert.True(hpf.MagnitudeDb(25, 48000) < -20);
        var low = Biquad.Design(new EqBand(EqBandType.LowShelf, 200, -9, 0.7071), 48000);
        Assert.Near(-9, low.MagnitudeDb(20, 48000), 0.3);
        Assert.Near(0, low.MagnitudeDb(10000, 48000), 0.05);
        foreach (var f in EqMath.LogFrequencies(50))
            Assert.Near(0, EqMath.ResponseDb(EqMath.DefaultBands(), f), 1e-6, $"neutral bei {f:0} Hz");
    }

    [Test("Dynamics: Kompressor-Kennlinie mit Knee, Gate")]
    public static void DynamicsCurves()
    {
        Assert.Near(-30, DynamicsMath.CompressorOutputDb(-30, -18, 4, 0), 1e-9);
        Assert.Near(-18 + 12 / 4.0, DynamicsMath.CompressorOutputDb(-6, -18, 4, 0), 1e-9);
        var atThreshold = DynamicsMath.CompressorOutputDb(-18, -18, 4, 6);
        Assert.True(atThreshold < -18 && atThreshold > -18 - 6, "Soft-Knee reduziert sanft");
        Assert.Near(-10, DynamicsMath.GateOutputDb(-10, -50), 1e-9);
        Assert.True(DynamicsMath.GateOutputDb(-60, -50) <= -100);
    }
}

public static class ThemeTests
{
    [Test("Themes: CONSOLE V2, RELAY und die fünf bisherigen vorhanden, jedes Token definiert")]
    public static void ThemesComplete()
    {
        Assert.Equal(7, ThemeCatalog.All.Count);
        var names = ThemeCatalog.All.Select(t => t.DisplayName).ToArray();
        foreach (var expected in new[] { "CONSOLE V2", "RELAY", "Midnight Blue", "Obsidian Black", "Aurora Glass", "Crystal Light", "Cyber Pulse" })
            Assert.True(names.Contains(expected), expected);
        foreach (var theme in ThemeCatalog.All)
            foreach (var token in Enum.GetValues<ThemeToken>())
                Assert.True(theme.Colors.ContainsKey(token), $"{theme.Id}: {token}");
    }

    [Test("Themes: Textkontrast WCAG (Primär ≥ 7:1, Sekundär ≥ 4.5:1, Akzent ≥ 3:1)")]
    public static void ThemesContrast()
    {
        foreach (var t in ThemeCatalog.All)
        {
            foreach (var bg in new[] { ThemeToken.Background, ThemeToken.Surface, ThemeToken.SurfaceRaised, ThemeToken.StripBody })
            {
                Assert.True(Rgb.Contrast(t[ThemeToken.TextPrimary], t[bg]) >= 7, $"{t.Id} Primärtext auf {bg}: {Rgb.Contrast(t[ThemeToken.TextPrimary], t[bg]):0.00}");
                Assert.True(Rgb.Contrast(t[ThemeToken.TextSecondary], t[bg]) >= 4.5, $"{t.Id} Sekundärtext auf {bg}: {Rgb.Contrast(t[ThemeToken.TextSecondary], t[bg]):0.00}");
                Assert.True(Rgb.Contrast(t[ThemeToken.Accent], t[bg]) >= 3, $"{t.Id} Akzent auf {bg}: {Rgb.Contrast(t[ThemeToken.Accent], t[bg]):0.00}");
            }
            Assert.True(Rgb.Contrast(t[ThemeToken.AccentText], t[ThemeToken.Accent]) >= 4.5, $"{t.Id} Text auf Akzent");
            Assert.True(Rgb.Contrast(t[ThemeToken.FaderCapLine], t[ThemeToken.FaderCap]) >= 4.5, $"{t.Id} Faderkappe");
        }
    }
}

public static class SessionTests
{
    [Test("Standardsitzung: Kanäle, Gruppen und Ausgänge laut Masterplan")]
    public static void DefaultLayout()
    {
        var s = DefaultSession.Create();
        foreach (var n in new[] { "Mic 1", "Mic 2", "System", "Game", "Voice", "Media", "Browser", "Stream In", "AUX 1 IN", "AUX 5 IN" })
            Assert.True(s.Strips.Any(x => x.Kind == StripKind.Input && x.Name == n), $"Input {n}");
        foreach (var n in new[] { "Gaming", "Voice Group", "Music", "Media", "Microphones", "System" })
            Assert.True(s.Strips.Any(x => x.Kind == StripKind.Subgroup && x.Name == n), $"Subgroup {n}");
        foreach (var n in new[] { "MAIN", "Speakers", "Stream", "Recording", "Chat Mic", "VOD", "AUX 1 OUT", "AUX 5 OUT" })
            Assert.True(s.Strips.Any(x => x.Kind == StripKind.Master && x.Name == n), $"Master {n}");
        Assert.True(s.OfKind(StripKind.Vca).Any());
        Assert.Equal(0, GraphRules.Validate(s).Count);
    }

    private static StripModel Input(SessionModel s, string n) => s.Strips.First(x => x.Kind == StripKind.Input && x.Name == n);
    private static StripModel Master(SessionModel s, string n) => s.Strips.First(x => x.Kind == StripKind.Master && x.Name == n);

    [Test("Konservatives Default-Routing: Mic nie auf Kopfhörer, Musik nie auf VOD, Chat nie auf Chat Mic")]
    public static void ConservativeRouting()
    {
        var s = DefaultSession.Create();
        Assert.True(!GraphRules.Reaches(s, Input(s, "Mic 1").Id, Master(s, "MAIN").Id), "Mic → Kopfhörer");
        Assert.True(!GraphRules.Reaches(s, Input(s, "Mic 2").Id, Master(s, "MAIN").Id), "Mic 2 → Kopfhörer");
        Assert.True(!GraphRules.Reaches(s, Input(s, "Media").Id, Master(s, "VOD").Id), "Musik → VOD");
        Assert.True(!GraphRules.Reaches(s, Input(s, "Voice").Id, Master(s, "Chat Mic").Id), "Mix-minus verletzt");
        Assert.True(!GraphRules.Reaches(s, Input(s, "System").Id, Master(s, "Stream").Id), "Systemklänge im Stream");
        Assert.True(GraphRules.Reaches(s, Input(s, "Mic 1").Id, Master(s, "Stream").Id), "Mic im Stream");
        Assert.True(GraphRules.Reaches(s, Input(s, "Mic 1").Id, Master(s, "Chat Mic").Id), "Mic im Chat");
        Assert.True(GraphRules.Reaches(s, Input(s, "Game").Id, Master(s, "VOD").Id), "Game im VOD");
        Assert.True(!s.Routes.Any(r => s.Find(r.Target)!.Kind == StripKind.Master && s.Find(r.Target)!.Name == "Speakers"), "Speakers unbelegt");
    }

    [Test("Regeln: Zyklus, Selbstroute, Ziel Eingang, VCA-Audio, Duplikat werden abgelehnt")]
    public static void RulesReject()
    {
        var s = DefaultSession.Create();
        var gGaming = s.Strips.First(x => x.Kind == StripKind.Subgroup && x.Name == "Gaming");
        var gMedia = s.Strips.First(x => x.Kind == StripKind.Subgroup && x.Name == "Media");
        var vca = s.OfKind(StripKind.Vca).First();
        Assert.True(GraphRules.CanAddRoute(s, gGaming.Id, gMedia.Id, Tap.PostFader).Allowed);
        s.Routes.Add(new RouteModel { Source = gGaming.Id, Target = gMedia.Id });
        Assert.True(!GraphRules.CanAddRoute(s, gMedia.Id, gGaming.Id, Tap.PostFader).Allowed, "Zyklus");
        Assert.True(!GraphRules.CanAddRoute(s, gGaming.Id, gGaming.Id, Tap.PostFader).Allowed, "Selbst");
        Assert.True(!GraphRules.CanAddRoute(s, gGaming.Id, Input(s, "Voice").Id, Tap.PostFader).Allowed, "Eingang");
        Assert.True(!GraphRules.CanAddRoute(s, Input(s, "Voice").Id, vca.Id, Tap.PostFader).Allowed, "VCA");
        Assert.True(!GraphRules.CanAddRoute(s, gGaming.Id, gMedia.Id, Tap.PostFader).Allowed, "Duplikat");
        Assert.True(!GraphRules.CanAddRoute(s, Master(s, "Stream").Id, gMedia.Id, Tap.PostFader).Allowed, "Master zurück");
    }

    [Test("Regeln: direkter + Gruppenpfad liefert Doppelpfad-Warnung")]
    public static void ParallelPathWarning()
    {
        var s = DefaultSession.Create();
        var (allowed, _, warnings) = GraphRules.CanAddRoute(s, Input(s, "Game").Id, Master(s, "Stream").Id, Tap.PostFader);
        Assert.True(allowed);
        Assert.Equal(1, warnings.Count);
        Assert.True(warnings[0].Contains("2 Pfade"), warnings[0]);
    }

    [Test("Löschen mit Vorschau: Routen und VCA-Mitgliedschaften werden sauber entfernt")]
    public static void RemoveWithPreview()
    {
        var s = DefaultSession.Create();
        var gaming = Input(s, "Game");
        var (routes, vcas) = s.PreviewRemove(gaming.Id);
        Assert.Equal(1, routes.Count);
        Assert.Equal(1, vcas.Count);
        s.Remove(gaming.Id);
        Assert.True(s.Find(gaming.Id) is null);
        Assert.True(!s.Routes.Any(r => r.Source == gaming.Id));
        Assert.True(!s.OfKind(StripKind.Vca).Any(v => v.VcaMembers.Contains(gaming.Id)));
        Assert.Equal(0, GraphRules.Validate(s).Count(i => i.Severity == RuleSeverity.Error));
    }
}

public static class ViewModelTests
{
    private static MixerViewModel Mixer() => new(DefaultSession.Create(), MixerMode.Demo);
    private static StripViewModel Strip(MixerViewModel m, StripKind k, string n) => m.AllStrips.First(s => s.Kind == k && s.Name == n);

    [Test("Banks: Filter zeigen korrekte Kanäle, Master nie in der Bank")]
    public static void Banks()
    {
        var m = Mixer();
        Assert.True(m.VisibleStrips.All(s => s.Kind != StripKind.Master));
        m.CurrentBank = MixerBank.Subgroups;
        Assert.Equal(6, m.VisibleStrips.Count);
        m.CurrentBank = MixerBank.Vca;
        Assert.True(m.VisibleStrips.All(s => s.IsControlOnly && !s.HasAudio), "VCA = CONTROL ONLY");
        Assert.Equal(11, m.Masters.Count);
        Assert.True(m.IsDemoMode && m.ModeText.Contains("DEMO"));
    }

    [Test("Fader: Undo fasst Faderzug zusammen, Redo stellt wieder her, Meter nicht undo-fähig")]
    public static void FaderUndo()
    {
        var m = Mixer();
        var mic = Strip(m, StripKind.Input, "Mic 1");
        mic.FaderDb = -3;
        mic.FaderDb = -6;
        mic.FaderDb = -10;
        m.EndGesture();
        mic.FaderDb = -20;
        m.EndGesture();
        m.ApplyMeters(new Dictionary<Guid, (double, double)> { [mic.Id] = (0.5, 0.5) }, 0.03);
        m.Undo.Undo();
        Assert.Equal(-10.0, mic.FaderDb);
        m.Undo.Undo();
        Assert.Equal(0.0, mic.FaderDb);
        Assert.True(!m.Undo.CanUndo, "Meter dürfen keinen Undo-Schritt erzeugen");
        m.Undo.Redo();
        Assert.Equal(-10.0, mic.FaderDb);
        mic.FaderPosition = 0.75;
        Assert.Near(0, mic.FaderDb, 1e-12);
        mic.UnityCommand.Execute(null);
        Assert.Equal("0.0", mic.FaderText);
    }

    [Test("Sends-on-Fader: Fader steuern Send, Kanalpegel bleibt, eindeutiger Exit")]
    public static void SendsOnFader()
    {
        var m = Mixer();
        var chat = Strip(m, StripKind.Input, "Voice");
        var game = Strip(m, StripKind.Input, "Game");
        var aux = Strip(m, StripKind.Aux, "AUX 1");
        Assert.True(m.TryAddRoute(chat.Id, aux.Id, Tap.PreFader));
        Assert.Equal(1, chat.Sends.Count);
        chat.FaderDb = -4;
        m.SendsOnFaderTarget = aux;
        Assert.True(m.IsSendsOnFader && m.SendsOnFaderText.Contains("AUX 1"));
        Assert.True(chat.IsShowingSend && chat.IsFaderEnabled);
        Assert.True(!game.IsFaderEnabled, "Kanal ohne Send ist im SOF-Modus gesperrt");
        chat.FaderDb = -12;
        Assert.Equal(-12.0, m.Session.FindRoute(chat.Id, aux.Id)!.GainDb);
        Assert.Equal(-4.0, chat.Model.FaderDb);
        m.ExitSendsOnFaderCommand.Execute(null);
        Assert.True(!m.IsSendsOnFader);
        Assert.Equal(-4.0, chat.FaderDb);
        Assert.True(game.IsFaderEnabled);
    }

    [Test("Routing-Matrix: Klick legt Route an, Zyklus abgelehnt mit Meldung, Undo entfernt")]
    public static void MatrixToggle()
    {
        var m = Mixer();
        var gGaming = m.Session.Strips.First(x => x.Kind == StripKind.Subgroup && x.Name == "Gaming");
        var gMedia = m.Session.Strips.First(x => x.Kind == StripKind.Subgroup && x.Name == "Media");
        var cell = m.Matrix.Cell(gGaming.Id, gMedia.Id)!;
        Assert.True(!cell.IsActive);
        cell.ToggleCommand.Execute(null);
        Assert.True(cell.IsActive);
        Assert.Equal("POST", cell.TapText);
        cell.CycleTapCommand.Execute(null);
        Assert.Equal("PRE", cell.TapText);
        var back = m.Matrix.Cell(gMedia.Id, gGaming.Id)!;
        back.ToggleCommand.Execute(null);
        Assert.True(!back.IsActive, "Zyklus darf nicht entstehen");
        Assert.True(m.LastMessage?.Contains("Rückkopplung") == true, m.LastMessage);
        m.Undo.Undo();
        m.Undo.Undo();
        Assert.True(!cell.IsActive, "Undo entfernt Route");
        Assert.True(!m.Matrix.Cell(gGaming.Id, gGaming.Id)!.IsAllowedCell, "Diagonale gesperrt");
    }

    [Test("Gruppen: Mitgliederliste, Einklappen ändert kein Audio-Routing")]
    public static void GroupMembers()
    {
        var m = Mixer();
        var mics = Strip(m, StripKind.Subgroup, "Microphones");
        Assert.Equal(2, mics.MemberCount);
        var before = m.Session.Routes.Count;
        mics.ToggleExpandCommand.Execute(null);
        mics.ToggleExpandCommand.Execute(null);
        Assert.Equal(before, m.Session.Routes.Count);
        Assert.True(!m.Undo.CanUndo, "Einklappen ist kein Bearbeitungsschritt");
    }

    [Test("Fat Channel: Auswahl lädt EQ, Bandänderung aktualisiert Kurve und ist undo-fähig")]
    public static void FatChannel()
    {
        var m = Mixer();
        var mic = Strip(m, StripKind.Input, "Mic 1");
        m.SelectedStrip = mic;
        Assert.True(mic.IsSelected);
        Assert.Equal(6, m.FatChannel.Bands.Count);
        Assert.Equal(FatChannelViewModel.CurvePoints, m.FatChannel.EqCurve.Count);
        Assert.Equal(FatChannelViewModel.CurvePoints * 2, m.FatChannel.EqCurveData.Length);
        Assert.Equal(m.FatChannel.EqCurve[10].Y, m.FatChannel.EqCurveData[21]);
        Assert.True(m.FatChannel.EqCurve.All(p => Math.Abs(p.Y - 0.5) < 1e-9), "neutral = Mittellinie");
        m.FatChannel.Bands[3].GainDb = 6;
        var peak = m.FatChannel.EqCurve.Min(p => p.Y);
        Assert.Near(0.5 - 6.0 / 36.0, peak, 0.01);
        m.Undo.Undo();
        Assert.Equal(0.0, mic.Model.Eq[3].GainDb);
        Assert.True(m.FatChannel.DspActiveInEngine, "DSP wirkt jetzt in der Engine");
        m.SelectedStrip = m.AllStrips.First(s => s.Kind == StripKind.Vca);
        Assert.True(!m.FatChannel.HasStrip);
    }

    [Test("Demo-Meter: folgen Routing und Mute (nur im Demo-Modus)")]
    public static void DemoMeters()
    {
        var s = DefaultSession.Create();
        var src = new DemoMeterSource(s);
        var mic = s.Strips.First(x => x.Name == "Mic 1");
        var headphones = s.Strips.First(x => x.Kind == StripKind.Master && x.Name == "MAIN");
        var stream = s.Strips.First(x => x.Kind == StripKind.Master && x.Name == "Stream");
        var f = src.Frame(1.0);
        Assert.True(f[mic.Id].L > 0 && f[stream.Id].L > 0);
        foreach (var x in s.Strips.Where(x => x.Kind == StripKind.Input && x.Name != "Mic 1")) x.Mute = true;
        f = src.Frame(2.0);
        Assert.Equal(0.0, f[headphones.Id].L, "Mic erreicht Kopfhörer nicht");
        Assert.True(f[stream.Id].L > 0, "Mic erreicht Stream");
    }
}
