using System.Collections.ObjectModel;
using GdlStudio.Core.Audio;
using GdlStudio.Core.Mvvm;
using GdlStudio.Core.Session;

namespace GdlStudio.Core.ViewModels;

public sealed class SendViewModel : ObservableObject
{
    private readonly MixerViewModel _mixer;
    public RouteModel Route { get; }
    public StripModel Target { get; }

    public SendViewModel(MixerViewModel mixer, RouteModel route, StripModel target)
    {
        _mixer = mixer;
        Route = route;
        Target = target;
    }

    public string TargetName => Target.Name;
    public string TargetColor => Target.ColorHex;
    public bool IsPreFader => Route.Tap != Tap.PostFader;
    public string TapLabel => Route.Tap switch { Tap.PreDsp => "PRE-DSP", Tap.PreFader => "PRE", _ => "POST" };

    public double GainDb
    {
        get => Route.GainDb;
        set => _mixer.SetRouteGain(Route, value);
    }

    public double Pan
    {
        get => Route.Pan;
        set => _mixer.SetRoutePan(Route, value);
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(GainDb));
        OnPropertyChanged(nameof(Pan));
        OnPropertyChanged(nameof(TapLabel));
        OnPropertyChanged(nameof(IsPreFader));
    }
}

/// <summary>Ein Kanalzug in der Oberfläche (Input, Subgroup, AUX, FX, VCA oder Master).</summary>
public sealed class StripViewModel : ObservableObject
{
    private readonly MixerViewModel _mixer;
    private bool _isSelected, _isExpanded;
    private RouteModel? _activeSend;

    public StripModel Model { get; }
    public MeterBallistics MeterL { get; } = new();
    public MeterBallistics MeterR { get; } = new();
    public ObservableCollection<SendViewModel> Sends { get; } = [];
    public RelayCommand ResetClipCommand { get; }
    public RelayCommand ToggleMuteCommand { get; }
    public RelayCommand ToggleSoloCommand { get; }
    public RelayCommand ToggleArmCommand { get; }
    public RelayCommand UnityCommand { get; }
    public RelayCommand SelectCommand { get; }
    public RelayCommand ToggleExpandCommand { get; }

    public StripViewModel(MixerViewModel mixer, StripModel model, int number)
    {
        _mixer = mixer;
        Model = model;
        _number = number;
        ResetClipCommand = new RelayCommand(() => { MeterL.ResetClip(); MeterR.ResetClip(); _shownClip = false; OnPropertyChanged(nameof(ClipLatched)); });
        ToggleMuteCommand = new RelayCommand(() => Mute = !Mute);
        ToggleSoloCommand = new RelayCommand(() => Solo = !Solo, () => HasAudio);
        ToggleArmCommand = new RelayCommand(() => RecordArm = !RecordArm, () => HasAudio);
        UnityCommand = new RelayCommand(() => FaderDb = 0);
        SelectCommand = new RelayCommand(() => _mixer.SelectedStrip = this);
        ToggleExpandCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
    }

    // --- CONSOLE V2: Abschnittskopf vor dem ersten Kanal eines Bereichs ---------

    private string? _sectionTitle;
    private string _sectionColor = "#808080";

    /// <summary>"HARDWARE INPUTS", "VIRTUAL INPUTS", "SUBGROUPS" … – nur am ersten Kanal eines Abschnitts.</summary>
    public string? SectionTitle { get => _sectionTitle; private set { if (Set(ref _sectionTitle, value)) OnPropertyChanged(nameof(HasSection)); } }
    public bool HasSection => _sectionTitle is not null;
    private string _sectionIcon = "";
    /// <summary>Symbol im Abschnittskopf (Mikrofon, Bildschirm, Ebenen …).</summary>
    public string SectionIcon { get => _sectionIcon; private set => Set(ref _sectionIcon, value); }
    public string SectionColorHex { get => _sectionColor; private set => Set(ref _sectionColor, value); }
    private bool _sectionStart, _sectionEnd;
    public bool IsSectionStart { get => _sectionStart; private set => Set(ref _sectionStart, value); }
    public bool IsSectionEnd { get => _sectionEnd; private set => Set(ref _sectionEnd, value); }
    internal void SetSection(string? title, string color, bool start, bool end, string icon = "")
    {
        SectionIcon = icon;
        SectionTitle = title;
        SectionColorHex = color;
        IsSectionStart = start;
        IsSectionEnd = end;
    }

    /// <summary>Tooltip am Namen: Name plus Windows-Gerät (z. B. "GAS GAME IN"), sofern es ein GAS-Kanal ist.</summary>
    public string NameToolTip =>
        Name + (string.IsNullOrEmpty(Source) ? "" : $"\nQuelle/Gerät: {Source}")
             + (GasRoles.EndpointName(Model) is { } ep ? $"\nWindows-Gerät: {ep}" : "")
             + "\nDoppelklick oder F2: umbenennen · Zahnrad: Quelle wählen";

    /// <summary>Umbenennen mit Undo. Rolle und ID bleiben, nur die Anzeige ändert sich.</summary>
    public bool Rename(string? name) => _mixer.RenameStrip(this, name);

    // Schnellknöpfe EQ/COMP/GATE am Kanalzug: Zustand anzeigen, Bearbeitung im Fat Channel.
    public bool EqOn => Model.EqEnabled;
    public bool CompOn => Model.Dynamics.CompressorEnabled;
    public bool GateOn => Model.Dynamics.GateEnabled;
    public bool DuckOn => Model.Dynamics.DuckEnabled;
    public bool VoxOn => Model.Dynamics.VoxEnabled;
    public bool IsDspOn(DspKind k) => k switch { DspKind.Eq => EqOn, DspKind.Comp => CompOn, DspKind.Gate => GateOn, DspKind.Duck => DuckOn, DspKind.Vox => VoxOn, _ => LimiterOn };

    /// <summary>Ducking-Tempo (Hart → Mittel → Weich → Sehr weich) setzen bzw. weiterschalten.</summary>
    public void SetDuckTempo(DuckTempo t) =>
        _mixer.ChangeDsp(this, $"Ducking-Tempo {t.Name}", m => { m.Dynamics.DuckEnabled = true; m.Dynamics.ApplyDuckTempo(t); });
    public void NextDuckTempo() => SetDuckTempo(DuckTempo.NextAfter(Model.Dynamics));
    public string DuckTempoName => Model.Dynamics.DuckTempoName;

    /// <summary>Stimmenverzerrer-Voreinstellung (schaltet ihn ein; „Normal“ schaltet aus).</summary>
    public void SetVoxPreset(VoxPreset p) =>
        _mixer.ChangeDsp(this, $"Stimme {p.Name}", m => { m.Dynamics.ApplyVoxPreset(p); m.Dynamics.VoxEnabled = p.Name != "Normal"; });
    public void NextVoxPreset() => SetVoxPreset(VoxPresets.NextAfter(Model.Dynamics));
    public string VoxPresetName => Model.Dynamics.VoxPresetName;

    // --- Limiter am Meter (wie „Lim“ bei VoiceMeeter): Linie ziehen = Schwelle, Doppelklick = aus ---
    public bool LimiterOn => Model.Dynamics.LimiterEnabled;
    public double LimiterDb => Model.Dynamics.LimiterCeilingDb;
    public string LimiterText => $"Lim {Model.Dynamics.LimiterCeilingDb:0}";
    public void SetLimiter(double db) =>
        _mixer.ChangeDsp(this, "Limiter", m => { m.Dynamics.LimiterEnabled = true; m.Dynamics.LimiterCeilingDb = Math.Clamp(Math.Round(db), -60, 0); }, ("limiter", Id));
    public void LimiterOff() => _mixer.SetDspEnabled(this, DspKind.Limit, false);
    public void ResetDsp(DspKind k) => _mixer.ResetDsp(this, k);
    public string DspToolTip => "Klick: Editor im Feld darunter zeigen · nochmal klicken: an/aus (grün = aktiv) · Rechtsklick: Menü · XY: zurück zum Pan/Klang-Feld";

    private DspView _dspView = DspView.Xy;
    /// <summary>Was im Feld unter den DSP-Tasten steht (XY-Pad oder ein DSP-Editor). Nur Anzeige.</summary>
    public DspView DspView
    {
        get => _dspView;
        set { if (Set(ref _dspView, value)) { OnPropertyChanged(nameof(IsXyView)); OnPropertyChanged(nameof(IsDspEditorView)); NotifyDsp(); } }
    }
    public bool IsXyView => _dspView == DspView.Xy;
    public bool IsDspEditorView => _dspView != DspView.Xy;
    public bool IsEqView => _dspView == DspView.Eq;
    public bool IsCompView => _dspView == DspView.Comp;
    public bool IsGateView => _dspView == DspView.Gate;
    public bool IsDuckView => _dspView == DspView.Duck;
    public bool IsVoxView => _dspView == DspView.Vox;

    /// <summary>Zurück zum XY-Pad (Pan/Breite bzw. Pan/Klang).</summary>
    public void ShowXy() => DspView = DspView.Xy;

    /// <summary>Taste EQ/COMP/GATE/DUCK: erst Editor zeigen, ist er schon offen → an/aus.</summary>
    public void ClickDsp(DspKind k)
    {
        var view = (DspView)((int)k + 1);
        if (_dspView != view) DspView = view;
        else _mixer.SetDspEnabled(this, k, !IsDspOn(k));
    }

    /// <summary>Doppelklick im Feld: XY neutral bzw. Werte des gezeigten DSP-Bereichs zurücksetzen.</summary>
    public void ResetCurrentView()
    {
        if (_dspView == DspView.Xy) { _mixer.SetStripPan(this, 0); if (HasWidth) _mixer.SetStripWidth(this, 1); else _mixer.SetStripTone(this, 0); }
        else _mixer.ResetDsp(this, (DspKind)((int)_dspView - 1));
    }

    public void SetDspOn(DspKind k, bool on) => _mixer.SetDspEnabled(this, k, on);

    /// <summary>Kanal-DSP komplett wie neu: alle Werte Standard, alles aus (ein Undo-Schritt).</summary>
    public void ResetAllDsp() => _mixer.ChangeDsp(this, "Kanal-DSP zurückgesetzt", m =>
    {
        m.EqEnabled = false;
        m.Eq = [.. EqMath.DefaultBands()];
        var src = m.Dynamics.DuckSource;
        m.Dynamics.CopyFrom(new DynamicsSettings());
        m.Dynamics.DuckSource = src;
    });
    public void ChangeDsp(string description, Action<StripModel> mutate, object? key = null) => _mixer.ChangeDsp(this, description, mutate, key);
    public IReadOnlyList<StripModel> DuckSourceCandidates => _mixer.DuckSourceCandidates(this);
    public string DuckSourceName =>
        Model.Dynamics.DuckSource is { } id && _mixer.Session.Strips.FirstOrDefault(x => x.Id == id) is { } src ? src.Name
        : _mixer.DefaultDuckSource(this)?.Name ?? "–";

    // Gain-Reduction (dB, ≥ 0) mit Rückfall wie ein Zeigerinstrument
    public double CompGrDb { get; private set; }
    public double GateGrDb { get; private set; }
    public double DuckGrDb { get; private set; }
    public double LimGrDb { get; private set; }
    public int DspRevision { get; private set; }

    internal void UpdateReduction((double Comp, double Gate, double Duck, double Lim) r, double dt)
    {
        static double Fall(double cur, double v, double dt) => v >= cur ? v : Math.Max(v, cur - 30 * dt);
        var c = Fall(CompGrDb, r.Comp, dt); var g = Fall(GateGrDb, r.Gate, dt); var d = Fall(DuckGrDb, r.Duck, dt); var l = Fall(LimGrDb, r.Lim, dt);
        var limChanged = Math.Abs(l - LimGrDb) >= 0.01;
        if (Math.Abs(c - CompGrDb) < 0.01 && Math.Abs(g - GateGrDb) < 0.01 && Math.Abs(d - DuckGrDb) < 0.01 && !limChanged) return;
        CompGrDb = c; GateGrDb = g; DuckGrDb = d; LimGrDb = l;
        OnPropertyChanged(nameof(CompGrDb));  // Editoren (Kanal und Fat Channel) lesen alle GR-Werte
        if (limChanged) OnPropertyChanged(nameof(LimGrDb));
    }

    internal void NotifyDsp()
    {
        DspRevision++;
        OnPropertyChanged(nameof(EqOn)); OnPropertyChanged(nameof(CompOn)); OnPropertyChanged(nameof(GateOn)); OnPropertyChanged(nameof(DuckOn)); OnPropertyChanged(nameof(VoxOn));
        OnPropertyChanged(nameof(IsEqView)); OnPropertyChanged(nameof(IsCompView)); OnPropertyChanged(nameof(IsGateView)); OnPropertyChanged(nameof(IsDuckView)); OnPropertyChanged(nameof(IsVoxView));
        OnPropertyChanged(nameof(DuckTempoName)); OnPropertyChanged(nameof(VoxPresetName));
        OnPropertyChanged(nameof(DuckSourceName));
        OnPropertyChanged(nameof(LimiterOn)); OnPropertyChanged(nameof(LimiterDb)); OnPropertyChanged(nameof(LimiterText));
        OnPropertyChanged(nameof(DspRevision));
    }

    /// <summary>Fat Channel als eigenes Fenster für diesen Kanal öffnen.</summary>
    public void OpenFatChannel() => _mixer.RequestFatChannel(this);

    internal void NotifyName() { OnPropertyChanged(nameof(Name)); OnPropertyChanged(nameof(NameToolTip)); }

    private int _number;
    public int Number { get => _number; internal set { if (Set(ref _number, value)) OnPropertyChanged(nameof(NumberText)); } }

    /// <summary>Schnellknöpfe zu den Zielen (Eingang → Subgroups, Subgroup/AUX/FX → Ausgänge).</summary>
    public System.Collections.ObjectModel.ObservableCollection<QuickRouteViewModel> QuickRoutes { get; } = [];
    public bool HasQuickRoutes => QuickRoutes.Count > 0;
    /// <summary>Nur Monitor- und Stream-Zug: MON/STR/SUB1/SUB2 des Control Rooms.</summary>
    public System.Collections.ObjectModel.ObservableCollection<ControlRoomButtonViewModel> ControlRoomButtons { get; } = [];
    public string QuickRoutesCaption => Kind == StripKind.Input ? "MAIN · STREAM · SUBGROUPS" : "AN AUSGANG";
    internal void NotifyQuickRoutes() => OnPropertyChanged(nameof(HasQuickRoutes));

    /// <summary>Ausgabegerät frei wählbar (AUX-Busse, Kopfhörer/Lautsprecher; nicht die GDL-Einspeisungen).</summary>
    public bool CanChooseOutput => Kind is StripKind.Aux || (Kind == StripKind.Master && !Model.OutputBinding.StartsWith("feed:", StringComparison.Ordinal));
    public bool CanChooseRoute => CanChooseSource || CanChooseOutput;
    public MixerViewModel Mixer => _mixer;
    /// <summary>Eingangskanäle bekommen ihre Quelle per Auswahlmenü.</summary>
    public bool CanChooseSource => Model.Kind == StripKind.Input;
    public string NumberText => Number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Beendet eine Fader-/Knopfgeste (Maus losgelassen) für das Undo-Zusammenfassen.</summary>
    public void EndGesture() => _mixer.EndGesture();

    public bool TrySetFaderText(string? text)
    {
        if (!FaderScale.TryParse(text, out var db)) return false;
        FaderDb = db;
        EndGesture();
        return true;
    }
    public Guid Id => Model.Id;
    public StripKind Kind => Model.Kind;
    public string Name { get => Model.Name; set { if (Model.Name != value) { Model.Name = value; OnPropertyChanged(); } } }
    public string ColorHex => Model.ColorHex;
    public string Icon => Model.Icon;
    public string Source => Model.Kind == StripKind.Master || Model.Kind == StripKind.Aux ? Model.Output : Model.Source;
    public bool IsStereo => Model.Stereo;
    public string KindLabel => Kind switch
    {
        StripKind.Input => "INPUT", StripKind.Subgroup => "GROUP", StripKind.Aux => "AUX",
        StripKind.Fx => "FX", StripKind.Vca => "VCA", _ => "MASTER"
    };

    /// <summary>VCA-Strips sind CONTROL ONLY: kein Meter, kein Audio.</summary>
    public bool HasAudio => Model.CarriesAudio;
    public bool IsControlOnly => !HasAudio;
    public bool IsGroup => Kind == StripKind.Subgroup;

    public IReadOnlyList<string> MemberNames => _mixer.MemberNamesOf(this);
    public int MemberCount => MemberNames.Count;
    public string MemberCountText => $"{MemberCount} Mitglieder";

    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    /// <summary>Einklappen ist reine Anzeige und ändert niemals Audio.</summary>
    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }

    // --- Fader / Sends-on-Fader ------------------------------------------

    /// <summary>Gesetzt, wenn Sends-on-Fader aktiv ist und dieser Kanal den gewählten Bus speist.</summary>
    internal RouteModel? ActiveSend
    {
        get => _activeSend;
        set
        {
            _activeSend = value;
            OnPropertyChanged(nameof(FaderDb));
            OnPropertyChanged(nameof(FaderPosition));
            OnPropertyChanged(nameof(FaderText));
            OnPropertyChanged(nameof(FaderDbText));
            OnPropertyChanged(nameof(IsFaderEnabled));
            OnPropertyChanged(nameof(IsShowingSend));
            OnPropertyChanged(nameof(IsSidetoneLayer));
            OnPropertyChanged(nameof(SendLayerRole));
        }
    }

    public bool IsShowingSend => _activeSend is not null || IsSidetoneLayer;
    public bool IsFaderEnabled => !Model.Locked && (_mixer.SendsOnFaderTarget is null || _activeSend is not null || IsSidetoneLayer || Kind == StripKind.Master);

    /// <summary>Rolle des Ziels, dessen Pegel der Fader gerade zeigt (für die Farbe des Faderrahmens).</summary>
    public string? SendLayerRole => IsShowingSend ? _mixer.SendsOnFaderTarget?.Model.Role : null;

    /// <summary>Faderebene „dein Pegel“ und Mic mit Mithören: der Fader stellt die Mithör-Lautstärke ein.</summary>
    public bool IsSidetoneLayer => _activeSend is null && Kind == StripKind.Input && Model.Sidetone.Enabled
                                   && _mixer.SendsOnFaderTarget?.Model.Role == GasRoles.Monitor;

    /// <summary>Wert, den der Fader zeigt: Kanalpegel oder – im Sends-on-Fader-Modus – Sendpegel.</summary>
    public double FaderDb
    {
        get => _activeSend?.GainDb ?? (IsSidetoneLayer ? Model.Sidetone.GainDb : Model.FaderDb);
        set
        {
            if (_activeSend is not null) _mixer.SetRouteGain(_activeSend, value);
            else if (IsSidetoneLayer) _mixer.SetSidetone(this, true, value);
            else _mixer.SetStripFader(this, value);
        }
    }

    public double FaderPosition
    {
        get => FaderScale.ToPosition(FaderDb);
        set => FaderDb = FaderScale.ToDb(value);
    }

    public string FaderText => FaderScale.Format(FaderDb);

    public double Pan { get => Model.Pan; set => _mixer.SetStripPan(this, value); }
    /// <summary>XY-Pad: X = Pan (derselbe Wert wie der Knopf), Y = Stereobreite (nur Stereo) – beide wirken echt in der Engine.</summary>
    public bool HasWidth => Model.Stereo && Model.CarriesAudio;
    /// <summary>Monitor und Stream stehen als große Züge im Control Room, nicht in der Ausgangsliste.</summary>
    public bool IsControlRoomMain => Model.Role is GasRoles.Monitor or GasRoles.Stream;
    public double Width { get => Model.Width; set => _mixer.SetStripWidth(this, value); }
    public string WidthText => HasWidth ? $"{Model.Width * 100:0} %" : "—";
    /// <summary>Beschriftung der Y-Achse: Stereo = WIDTH; Mono-Mikrofon: Tone folgt mit der EQ-DSP (Phase D).</summary>
    public string XyYLabel => HasWidth ? "WIDTH" : "TONE";
    public string XyYBottomLabel => HasWidth ? "NARROW" : "WARM";
    /// <summary>Y-Achse des XY-Pads (0..2, Mitte 1): Stereo = Breite, Mono = Klang (Tone -1..+1).</summary>
    public double XyY
    {
        get => HasWidth ? Model.Width : Model.Tone + 1;
        set { if (HasWidth) _mixer.SetStripWidth(this, value); else _mixer.SetStripTone(this, value - 1); }
    }
    public string XyValueText => HasWidth ? WidthText : ToneText;
    public string ToneText => Model.Tone == 0 ? "neutral" : Model.Tone > 0 ? $"hell {Model.Tone * 100:0} %" : $"warm {-Model.Tone * 100:0} %";
    public string XyToolTip => HasWidth
        ? $"XY: Pan {PanText} · Breite {WidthText}\nKlicken/Ziehen setzt beide Werte, Shift fein, Doppelklick neutral"
        : $"XY: Pan {PanText} · Klang {ToneText}\nOben hell, unten warm (±6 dB). Klicken/Ziehen setzt beide Werte, Doppelklick neutral";
    public string PanText => Model.Pan switch { 0 => "C", < 0 => $"L {-Model.Pan * 100:0}", _ => $"R {Model.Pan * 100:0}" };
    public double TrimDb { get => Model.TrimDb; set => _mixer.SetStripTrim(this, value); }
    public string TrimText => Model.TrimDb.ToString("+0.0;-0.0;+0.0", System.Globalization.CultureInfo.InvariantCulture) + " dB";
    /// <summary>Faderwert mit Einheit für das Wertfeld unter dem Fader (Eingabe akzeptiert auch "dB").</summary>
    public string FaderDbText => FaderText == "-∞" ? "-∞ dB" : FaderText + " dB";
    public bool CanArm => Kind == StripKind.Input;
    public bool Mute { get => Model.Mute; set => _mixer.SetStripMute(this, value); }
    public bool Solo { get => Model.Solo; set => _mixer.SetStripSolo(this, value); }
    public bool RecordArm { get => Model.RecordArm; set => _mixer.SetStripArm(this, value); }

    // --- Meter ---------------------------------------------------------------

    // Zeigt der Fader gerade einen Send (Faderebene Personal/Stream), folgt das Meter dem Fader: Pegel des
    // Kanals plus Send-Pegel = was davon auf MAIN bzw. im Stream ankommt. Sonst der Kanalpegel nach dem Fader.
    // Ist der Limiter an, kommt über den Send nichts über die Grenze (Limiter an der Route) – das Meter zeigt das so.
    private double MeterOffsetDb => _activeSend is { } r ? (r.Enabled ? r.GainDb : double.NegativeInfinity) : 0;
    private double ViaSend(double db)
    {
        var v = db + MeterOffsetDb;
        return Model.Dynamics.LimiterEnabled && _activeSend is not null ? Math.Min(v, Model.Dynamics.LimiterCeilingDb) : v;
    }
    public double MeterFractionL => DbToFraction(ViaSend(MeterL.DisplayDb));
    public double MeterFractionR => DbToFraction(ViaSend(MeterR.DisplayDb));
    public double PeakHoldFractionL => DbToFraction(ViaSend(MeterL.PeakHoldDb));
    public double PeakHoldFractionR => DbToFraction(ViaSend(MeterR.PeakHoldDb));
    public bool ClipLatched => MeterL.ClipLatched || MeterR.ClipLatched;

    private static double DbToFraction(double db) =>
        double.IsNegativeInfinity(db) ? 0 : Math.Clamp((db + 60.0) / 66.0, 0, 1);

    internal void UpdateMeter(double peakL, double peakR, double dt)
    {
        if (!HasAudio) return;
        MeterL.Update(peakL, dt);
        MeterR.Update(IsStereo || Kind != StripKind.Input ? peakR : peakL, dt);
        // Pegel werden NICHT per PropertyChanged gemeldet: die Meter der Oberfläche holen sie sich im
        // Meter-Takt selbst. Jede Meldung an ein WinUI-{Binding} erzeugt für den double-Wert einen
        // COM-Wrapper – bei 40 Kanälen × 30 Hz wuchs der Speicher dadurch stundenlang an.
        if (ClipLatched != _shownClip) { _shownClip = ClipLatched; OnPropertyChanged(nameof(ClipLatched)); }
    }

    private bool _shownClip;

    // --- Live im Stream ---------------------------------------------------------------

    private double _liveHold;
    private bool _live, _liveWarn;

    /// <summary>Kanal ist gerade hörbar im Stream (Pegel über −50 dB, 1 s Nachlauf gegen Flackern).</summary>
    public bool IsLiveInStream => _live;
    /// <summary>Hörbar im Stream, obwohl STR an diesem Eingang aus ist (kommt über eine Gruppe hinein).</summary>
    public bool IsLiveWarning => _liveWarn;
    public string LiveText => _liveWarn ? "LIVE!" : "LIVE";
    public string LiveToolTip => _liveWarn
        ? $"Achtung: {Name} ist hörbar im Stream, obwohl STR aus ist – {_mixer.StreamPathOf(this)}."
        : $"{Name} ist gerade hörbar im Stream ({_mixer.StreamPathOf(this)}).";

    internal void UpdateLive(bool reachesStream, bool direct, double dt)
    {
        var loud = reachesStream && Math.Max(MeterL.DisplayDb, MeterR.DisplayDb) > -50;
        _liveHold = loud ? 1.0 : Math.Max(0, _liveHold - dt);
        var live = reachesStream && _liveHold > 0;
        var warn = live && !direct && Kind == StripKind.Input;
        if (live == _live && warn == _liveWarn) return;
        _live = live;
        _liveWarn = warn;
        OnPropertyChanged(nameof(IsLiveInStream));
        OnPropertyChanged(nameof(IsLiveWarning));
        OnPropertyChanged(nameof(LiveText));
        OnPropertyChanged(nameof(LiveToolTip));
    }

    // --- Kanal-Editor: Auge -----------------------------------------------------------

    /// <summary>Auge nur im Kanal-Editor (Layout bearbeiten), nicht im Control Room.</summary>
    public bool ShowEye => _mixer.IsLayoutEditing && Kind != StripKind.Master;
    public bool IsHidden => Model.Hidden;
    /// <summary>Ausgeblendete Kanäle erscheinen im Kanal-Editor gedimmt.</summary>
    public double EditOpacity => Model.Hidden && _mixer.IsLayoutEditing ? 0.4 : 1.0;
    public string EyeGlyph => Model.Hidden ? "\uED1A" : "\uE7B3";
    public string EyeToolTip => Model.Hidden ? $"{Name} ist ausgeblendet – klicken zum Einblenden" : $"{Name} ausblenden (Ton läuft weiter)";
    public void ToggleHidden() => _mixer.SetStripHidden(this, !Model.Hidden);

    internal void NotifyLayoutEdit()
    {
        OnPropertyChanged(nameof(ShowEye));
        OnPropertyChanged(nameof(IsHidden));
        OnPropertyChanged(nameof(EditOpacity));
        OnPropertyChanged(nameof(EyeGlyph));
        OnPropertyChanged(nameof(EyeToolTip));
    }

    public void RefreshAll()
    {
        OnPropertyChanged(string.Empty);
        foreach (var s in Sends) s.Refresh();
        foreach (var q in QuickRoutes) q.Refresh();
        foreach (var c in ControlRoomButtons) c.Refresh();
    }
}
