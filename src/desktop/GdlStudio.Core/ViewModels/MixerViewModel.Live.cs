using GdlStudio.Core.Session;

namespace GdlStudio.Core.ViewModels;

/// <summary>
/// Live-Funktionen fürs Streamen: Räuspern, Piep, Mic-Stumm, Ducking an/aus, Lautheit (LUFS) des Streams
/// und die Anzeige, welche Kanäle gerade hörbar im Stream sind.
/// </summary>
public sealed partial class MixerViewModel
{
    // --- Räuspern und Piep ------------------------------------------------------------

    private bool _coughHeld, _coughLatched, _coughScene, _captureMuted;

    /// <summary>Räuspern aktiv: Mikrofone sind für Stream, VOD, Aufnahme und OBS stumm, Mithören bleibt.</summary>
    public bool CoughActive => Session.CoughActive;
    /// <summary>Piep aktiv: statt der Stimme hört der Stream einen Piepton.</summary>
    public bool BleepActive => Session.BleepActive;
    /// <summary>Räuspern dauerhaft eingerastet (Umschalten per Taste oder Hotkey).</summary>
    public bool CoughLatched => _coughLatched;

    /// <summary>Einstellung: Räuspern/Piep schalten das Mic auch für Voice (Chat Mic und Discord) stumm.</summary>
    public bool CoughMutesVoice
    {
        get => Session.CoughMutesVoice;
        set
        {
            if (Session.CoughMutesVoice == value) return;
            Session.CoughMutesVoice = value;
            OnPropertyChanged();
            if (Session.CoughActive || Session.BleepActive) ApplyLiveMute();
        }
    }

    /// <summary>Räuspern, solange gehalten (Taste gedrückt halten, Hotkey halten).</summary>
    public void SetCoughHeld(bool on) { _coughHeld = on; UpdateCough(); }

    /// <summary>Räuspern einrasten bzw. lösen (z. B. Stream Deck, das nur kurz drückt).</summary>
    public void ToggleCough() { _coughLatched = !_coughLatched; OnPropertyChanged(nameof(CoughLatched)); UpdateCough(); }

    /// <summary>Von der OBS-Szene gesteuert (z. B. „BRB“: Mic im Stream aus).</summary>
    public void SetCoughByScene(bool on) { _coughScene = on; UpdateCough(); }

    public void SetBleep(bool on)
    {
        if (Session.BleepActive == on) return;
        Session.BleepActive = on;
        ApplyLiveMute();
    }

    private void UpdateCough()
    {
        var on = _coughHeld || _coughLatched || _coughScene;
        if (Session.CoughActive == on) return;
        Session.CoughActive = on;
        ApplyLiveMute();
    }

    private void ApplyLiveMute()
    {
        _engine?.CommitGraph(Session);
        var capture = Session.CoughMutesVoice && (Session.CoughActive || Session.BleepActive);
        if (capture != _captureMuted)
        {
            _captureMuted = capture;
            _engine?.SetCaptureMute(capture);
        }
        OnPropertyChanged(nameof(CoughActive));
        OnPropertyChanged(nameof(BleepActive));
        OnPropertyChanged(nameof(LiveMuteText));
        OnPropertyChanged(nameof(HasLiveMute));
        RebuildStreamReach();
    }

    public bool HasLiveMute => Session.CoughActive || Session.BleepActive;

    /// <summary>Statuszeile, solange Räuspern/Piep wirkt; sonst leer.</summary>
    public string LiveMuteText =>
        Session.BleepActive ? "PIEP – Stream hört den Piepton statt deiner Stimme" + (Session.CoughMutesVoice ? ", Voice stumm" : "")
        : Session.CoughActive ? "RÄUSPERN – Mic im Stream stumm" + (Session.CoughMutesVoice ? " und für Voice" : "") + ", du hörst dich weiter"
        : "";

    // --- Schnellaktionen (Hotkeys) ---------------------------------------------------------

    /// <summary>Personal ↔ Stream umschalten.</summary>
    public void ToggleListen() => SelectListen(!(MainHearsStream && !MainHearsPersonal));

    /// <summary>Alle Mikrofone stumm bzw. wieder an (ist eins an, gehen alle aus).</summary>
    public void ToggleMicMute()
    {
        var mics = AllStrips.Where(x => x.Kind == StripKind.Input && GasRoles.IsMic(x.Model.Role) && x.HasAudio).ToList();
        if (mics.Count == 0) return;
        var mute = mics.Any(m => !m.Model.Mute);
        foreach (var m in mics) SetStripMute(m, mute);
        LastMessage = mute ? "Mikrofone stumm" : "Mikrofone wieder an";
    }

    private List<Guid> _duckBypassed = [];

    /// <summary>Ducking überall aus bzw. die vorher aktiven wieder an.</summary>
    public void ToggleDucking()
    {
        var on = AllStrips.Where(x => x.Model.Dynamics.DuckEnabled).ToList();
        if (on.Count > 0)
        {
            _duckBypassed = on.Select(x => x.Id).ToList();
            foreach (var s in on) SetDspEnabled(s, DspKind.Duck, false);
            LastMessage = $"Ducking aus ({on.Count} Kanäle)";
            return;
        }
        var back = _duckBypassed.Select(Find).OfType<StripViewModel>().ToList();
        if (back.Count == 0) back = AllStrips.Where(x => x.Model.Dynamics.DuckSource is not null).ToList();
        foreach (var s in back) SetDspEnabled(s, DspKind.Duck, true);
        LastMessage = back.Count > 0 ? $"Ducking wieder an ({back.Count} Kanäle)" : "Kein Kanal mit Ducking eingerichtet";
    }

    // --- Lautheit (LUFS) des Streams -------------------------------------------------------

    private readonly Queue<(double T, double E)> _loud = new();
    private double _loudClock, _loudShownAt = -1;

    /// <summary>Kurzzeit-Lautheit (3 s) des Stream-Ausgangs in LUFS; −∞ = still.</summary>
    public double StreamLufsShort { get; private set; } = double.NegativeInfinity;
    /// <summary>Momentan-Lautheit (400 ms) in LUFS.</summary>
    public double StreamLufsMomentary { get; private set; } = double.NegativeInfinity;

    /// <summary>Zielbereich für Livestreams (Twitch/YouTube üblich um −14 LUFS).</summary>
    public const double LufsTarget = -14, LufsLow = -18, LufsHigh = -10;

    public string StreamLufsText => double.IsNegativeInfinity(StreamLufsShort) ? "– LUFS" : $"{StreamLufsShort:0.0} LUFS".Replace('-', '−');

    public string StreamLufsVerdict => double.IsNegativeInfinity(StreamLufsShort) ? "still"
        : StreamLufsShort < LufsLow ? "zu leise" : StreamLufsShort > LufsHigh ? "zu laut" : "gut";

    /// <summary>Farbe der Anzeige: grau still, gelb zu leise, grün gut, rot zu laut.</summary>
    public string StreamLufsColorHex => StreamLufsVerdict switch
    {
        "zu leise" => "#FFD000", "zu laut" => "#FF3B30", "gut" => "#7CDB3B", _ => "#808080",
    };

    /// <summary>Balken 0..1 über −40…0 LUFS.</summary>
    public double StreamLufsFraction => double.IsNegativeInfinity(StreamLufsShort) ? 0 : Math.Clamp((StreamLufsShort + 40) / 40, 0, 1);

    public string StreamLufsToolTip =>
        $"Lautheit des Streams (ITU-R BS.1770)\nKurzzeit (3 s): {Fmt(StreamLufsShort)}\nMomentan (0,4 s): {Fmt(StreamLufsMomentary)}\n"
        + $"Ziel für Livestreams: etwa {LufsTarget:0} LUFS (grün = {LufsLow:0} … {LufsHigh:0}).";

    private static string Fmt(double v) => double.IsNegativeInfinity(v) ? "still" : $"{v:0.0} LUFS";

    /// <summary>Übernimmt die Lautheit je Ausgang (LUFS des letzten Meterfensters) und mittelt über 0,4 s und 3 s.</summary>
    public void ApplyLoudness(IReadOnlyDictionary<Guid, double> lufs, double dt)
    {
        if (StreamStrip is not { } st) return;
        _loudClock += Math.Max(0, dt);
        var e = lufs.TryGetValue(st.Id, out var k) && double.IsFinite(k) ? Math.Pow(10, (k + 0.691) / 10) : 0;
        _loud.Enqueue((_loudClock, e));
        while (_loud.Count > 0 && _loud.Peek().T < _loudClock - 3) _loud.Dequeue();
        if (_loudClock - _loudShownAt < 0.25) return;   // Anzeige 4× pro Sekunde reicht
        _loudShownAt = _loudClock;
        static double ToLufs(double mean) => mean > 1e-12 ? -0.691 + 10 * Math.Log10(mean) : double.NegativeInfinity;
        var all = _loud.ToList();
        var recent = all.Where(x => x.T >= _loudClock - 0.4).ToList();
        StreamLufsShort = ToLufs(all.Average(x => x.E));
        StreamLufsMomentary = ToLufs(recent.Count > 0 ? recent.Average(x => x.E) : 0);
        OnPropertyChanged(nameof(StreamLufsShort));
        OnPropertyChanged(nameof(StreamLufsMomentary));
        OnPropertyChanged(nameof(StreamLufsText));
        OnPropertyChanged(nameof(StreamLufsVerdict));
        OnPropertyChanged(nameof(StreamLufsColorHex));
        OnPropertyChanged(nameof(StreamLufsFraction));
        OnPropertyChanged(nameof(StreamLufsToolTip));
    }

    // --- Live im Stream ------------------------------------------------------------------

    private HashSet<Guid> _streamReach = [];
    private HashSet<Guid> _streamDirect = [];

    /// <summary>Welche Kanäle (direkt oder über Gruppen) im Stream landen – nach jeder Routing-Änderung neu.</summary>
    public void RebuildStreamReach()
    {
        var st = Session.FindRole(GasRoles.Stream);
        if (st is null) { _streamReach = []; _streamDirect = []; return; }
        _streamReach = AllStrips.Where(x => x.Kind != StripKind.Master && x.Kind != StripKind.Vca && GraphRules.Reaches(Session, x.Id, st.Id))
            .Where(x => !(Session.CoughActive || Session.BleepActive) || !(x.Kind == StripKind.Input && GasRoles.IsMic(x.Model.Role)))
            .Select(x => x.Id).ToHashSet();
        _streamDirect = Session.Routes.Where(r => r.Enabled && r.Target == st.Id).Select(r => r.Source).ToHashSet();
    }

    /// <summary>Weg in den Stream für die Anzeige („über Microphones“).</summary>
    internal string StreamPathOf(StripViewModel s)
    {
        if (_streamDirect.Contains(s.Id)) return "direkt (STR)";
        var via = Session.Routes.Where(r => r.Enabled && r.Source == s.Id && _streamReach.Contains(r.Target))
            .Select(r => Find(r.Target)?.Name).OfType<string>().ToList();
        return via.Count > 0 ? "über " + string.Join(", ", via) : "";
    }

    private string _liveWarning = "";
    /// <summary>Warnung: ein Kanal mit STR aus ist trotzdem hörbar im Stream.</summary>
    public string LiveWarningText => _liveWarning;
    public bool HasLiveWarning => _liveWarning.Length > 0;

    private void UpdateLive(double dt)
    {
        var warn = new List<string>();
        foreach (var s in AllStrips)
        {
            if (s.Kind is StripKind.Master or StripKind.Vca) continue;
            var reaches = _streamReach.Contains(s.Id);
            s.UpdateLive(reaches, _streamDirect.Contains(s.Id), dt);
            if (s.IsLiveWarning) warn.Add(s.Name);
        }
        var text = warn.Count == 0 ? "" : $"Im Stream, obwohl STR aus ist: {string.Join(", ", warn)}";
        if (text != _liveWarning)
        {
            _liveWarning = text;
            OnPropertyChanged(nameof(LiveWarningText));
            OnPropertyChanged(nameof(HasLiveWarning));
        }
    }
}
