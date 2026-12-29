using System.Collections.ObjectModel;
using GdlStudio.Core.Engine;
using GdlStudio.Core.Audio;
using GdlStudio.Core.Mvvm;
using GdlStudio.Core.Session;
using GdlStudio.Core.Theming;

namespace GdlStudio.Core.ViewModels;

public enum MixerBank { All, Inputs, Subgroups, Aux, Fx, Vca }

public enum MixerMode { Demo, Engine }

/// <summary>
/// Schnittstelle zur Engine (Host-Prozess über Named Pipe). Im Demo-Modus nicht vorhanden;
/// die Implementierung entsteht mit dem IPC-Protokoll (siehe docs/roadmap.md).
/// </summary>
public interface IEngineSink
{
    void SetFader(Guid strip, double db);
    void SetMute(Guid strip, bool mute);
    void SetPan(Guid strip, double pan);
    /// <summary>Stereobreite (M/S) 0..2, 1 = neutral. Nur Stereo-Kanäle.</summary>
    void SetWidth(Guid strip, double width);
    /// <summary>Klang (Tilt) -1..+1, 0 = neutral.</summary>
    void SetTone(Guid strip, double tone);
    void SetTrim(Guid strip, double db);
    /// <summary>Kompletter DSP-Block (EQ, Gate, Kompressor, Ducking) eines Kanals, ohne Graphwechsel.</summary>
    void SetDsp(StripModel strip, SessionModel session);
    void SetRouteGain(Guid route, double db);
    void SetRoutePan(Guid route, double pan);
    void CommitGraph(SessionModel session);
    /// <summary>Mikrofon in Windows stumm (Räuspern auch für Discord & Co.) bzw. wieder an.</summary>
    void SetCaptureMute(bool mute) { }
}

public enum DspKind { Eq, Comp, Gate, Duck, Limit, Vox }

/// <summary>Was im Feld unter den DSP-Tasten eines Kanals angezeigt wird.</summary>
public enum DspView { Xy, Eq, Comp, Gate, Duck, Limit, Vox }

/// <summary>Zustand der Kanal-DSP für Undo/Redo.</summary>
internal sealed record DspSnapshot(bool EqEnabled, EqBand[] Eq, DynamicsSettings Dynamics)
{
    public static DspSnapshot Take(StripModel m) => new(m.EqEnabled, [.. m.Eq], m.Dynamics.Clone());
    public void Restore(StripModel m) { m.EqEnabled = EqEnabled; m.Eq = [.. Eq]; m.Dynamics.CopyFrom(Dynamics); }
    public bool SameAs(DspSnapshot o) =>
        EqEnabled == o.EqEnabled && Eq.SequenceEqual(o.Eq) &&
        typeof(DynamicsSettings).GetProperties().All(p => Equals(p.GetValue(Dynamics), p.GetValue(o.Dynamics)));
}

public sealed partial class MixerViewModel : ObservableObject
{
    private readonly IEngineSink? _engine;
    private MixerBank _bank = MixerBank.All;
    private StripViewModel? _selected;
    private StripViewModel? _sendsOnFaderTarget;
    private Theme _theme = ThemeCatalog.ConsoleV2;
    private string? _lastMessage;

    public SessionModel Session { get; }
    public MixerMode Mode { get; }
    public UndoStack Undo { get; } = new();
    public ObservableCollection<StripViewModel> AllStrips { get; } = [];
    public ObservableCollection<StripViewModel> VisibleStrips { get; } = [];
    public ObservableCollection<StripViewModel> Masters { get; } = [];
    /// <summary>Bus-Auswahl der Master-Sektion: Master, AUX und FX.</summary>
    public ObservableCollection<StripViewModel> Buses { get; } = [];
    public ObservableCollection<string> Warnings { get; } = [];
    public RoutingMatrixViewModel Matrix { get; }
    public FatChannelViewModel FatChannel { get; }
    /// <summary>Konkrete List&lt;T&gt;: WinUI kann compiler-erzeugte Read-only-Typen nicht als ItemsSource projizieren.</summary>
    public List<Theme> Themes { get; } = [.. ThemeCatalog.All];

    public RelayCommand UndoCommand { get; }
    public RelayCommand RedoCommand { get; }
    public RelayCommand ExitSendsOnFaderCommand { get; }
    public RelayCommand EnterSendsOnFaderCommand { get; }
    public RelayCommand SetBankCommand { get; }

    public event EventHandler? ThemeChanged;
    public event EventHandler? RoutingChanged;

    public MixerViewModel(SessionModel session, MixerMode mode, IEngineSink? engine = null)
    {
        Session = session;
        Mode = mode;
        _engine = engine;
        BuildStrips();
        Matrix = new RoutingMatrixViewModel(this);
        FatChannel = new FatChannelViewModel(this);
        UndoCommand = new RelayCommand(() => Undo.Undo(), () => Undo.CanUndo);
        RedoCommand = new RelayCommand(() => Undo.Redo(), () => Undo.CanRedo);
        ExitSendsOnFaderCommand = new RelayCommand(() => SendsOnFaderTarget = null, () => SendsOnFaderTarget is not null);
        EnterSendsOnFaderCommand = new RelayCommand(p => SendsOnFaderTarget = p as StripViewModel, p => p is StripViewModel { HasAudio: true, Kind: not StripKind.Input });
        SetBankCommand = new RelayCommand(p => { if (p is MixerBank b) CurrentBank = b; else if (p is string t && Enum.TryParse<MixerBank>(t, out var parsed)) CurrentBank = parsed; });
        Undo.PropertyChanged += (_, _) => { UndoCommand.RaiseCanExecuteChanged(); RedoCommand.RaiseCanExecuteChanged(); };
        AddTabCommand = new RelayCommand(() => AddTab(NextTabName()));
        RebuildSends();
        RebuildTabs();
        RevalidateRouting();
        RebuildStreamReach();
        SelectedStrip = VisibleStrips.FirstOrDefault();
    }

    private void BuildStrips()
    {
        AllStrips.Clear();
        Masters.Clear();
        Buses.Clear();
        foreach (var s in Session.Strips)
        {
            var vm = new StripViewModel(this, s, 0);
            AllStrips.Add(vm);
            if (s.Kind == StripKind.Master) Masters.Add(vm);
        }
        Renumber();
        foreach (var b in AllStrips.Where(x => x.Kind is StripKind.Master)) Buses.Add(b);
        foreach (var b in AllStrips.Where(x => x.Kind is StripKind.Aux or StripKind.Fx)) Buses.Add(b);
        RebuildQuickRoutes();
    }

    /// <summary>Kanalnummern je Art nach aktueller Reihenfolge.</summary>
    private void Renumber()
    {
        var counters = new Dictionary<StripKind, int>();
        foreach (var vm in AllStrips)
        {
            counters[vm.Kind] = counters.GetValueOrDefault(vm.Kind) + 1;
            vm.Number = counters[vm.Kind];
        }
    }

    private int _subButtonCount = 2;

    /// <summary>Wie viele Subgroup-Knöpfe ein Eingang zeigt (0–8, aus den Einstellungen).</summary>
    public int SubButtonCount
    {
        get => _subButtonCount;
        set
        {
            value = Math.Clamp(value, 0, 8);
            if (!Set(ref _subButtonCount, value)) return;
            RebuildQuickRoutes();
            SubButtonCountChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? SubButtonCountChanged;

    private void RebuildQuickRoutes()
    {
        var subs = AllStrips.Where(x => x.Kind == StripKind.Subgroup).Take(_subButtonCount).ToList();
        var shortLabels = subs.Count > 3;
        var masters = AllStrips.Where(x => x.Kind == StripKind.Master).ToList();
        // CONSOLE V2: Eingänge bekommen MON und STR vor den Sub-Knöpfen (feste Ausgänge, Kap. 9/13)
        var monitor = masters.FirstOrDefault(x => x.Model.Role == GasRoles.Monitor);
        var stream = masters.FirstOrDefault(x => x.Model.Role == GasRoles.Stream);
        foreach (var s in AllStrips)
        {
            s.QuickRoutes.Clear();
            s.ControlRoomButtons.Clear();
            if (s.Kind == StripKind.Input && GasRoles.IsMic(s.Model.Role) && monitor is not null)
            {
                // Mikrofon: MON = sich selbst im Kopfhörer hören (Sidetone, nur Monitor, nie im Stream)
                var mic = s;
                s.ControlRoomButtons.Add(new ControlRoomButtonViewModel("MON", () => mic.Model.Sidetone.Enabled && !mic.Model.Mute,
                    () => SetSidetone(mic, !mic.Model.Sidetone.Enabled),
                    () => (mic.Model.Mute ? "Mic ist stumm – Mithören erst nach MUTE aus.\n" : "")
                        + (mic.Model.Sidetone.Enabled
                            ? $"Mithören an: eigene Stimme auf MAIN ({mic.Model.Sidetone.GainDb:+0;−0;0} dB), nie im Stream.\nKlick = aus · Mausrad = lauter/leiser"
                            : "Mithören: eigene Stimme auf MAIN hören (nie im Stream).\nKlick = an · Mausrad = lauter/leiser"))
                {
                    Wheel = steps => SetSidetone(mic, true, Math.Clamp(Math.Round(mic.Model.Sidetone.GainDb) + steps, -40, 6)),
                });
                if (stream is not null) s.QuickRoutes.Add(new QuickRouteViewModel(this, s, stream.Model, "STR"));
            }
            else if (s.Kind == StripKind.Input)
            {
                if (monitor is not null) s.QuickRoutes.Add(new QuickRouteViewModel(this, s, monitor.Model, "MON"));
                if (stream is not null) s.QuickRoutes.Add(new QuickRouteViewModel(this, s, stream.Model, "STR"));
            }
            if (s.Kind == StripKind.Input)
                foreach (var g in subs) s.QuickRoutes.Add(new QuickRouteViewModel(this, s, g.Model, (shortLabels ? "S" : "SUB") + g.NumberText));
            else if (s.Kind is StripKind.Subgroup or StripKind.Aux or StripKind.Fx)
                foreach (var m in masters) s.QuickRoutes.Add(new QuickRouteViewModel(this, s, m.Model, QuickRouteViewModel.ShortLabel(m.Model)));
            s.NotifyQuickRoutes();
        }
        BuildControlRoomButtons(monitor, stream);
        // Control Room: Personal (MAIN) = Mithören der Mics + Gruppen; Stream = Gruppen. Mic-Gruppen (nur Mikrofone)
        // stehen nicht im Personal-Mix – die eigene Stimme kommt dort nur einmal über Mithören an.
        PersonalRows.Clear();
        StreamRows.Clear();
        foreach (var x in AllStrips.Where(x => x.Kind == StripKind.Input && GasRoles.IsMic(x.Model.Role) && !x.Model.Hidden))
            PersonalRows.Add(new ListenRowViewModel(this, x, monitor?.Model, forStream: false));
        foreach (var x in AllStrips.Where(x => x.Kind == StripKind.Subgroup && !x.Model.Hidden))
        {
            if (!IsMicOnlyGroup(x.Model)) PersonalRows.Add(new ListenRowViewModel(this, x, monitor?.Model, forStream: false));
            StreamRows.Add(new ListenRowViewModel(this, x, stream?.Model, forStream: true));
        }
    }

    /// <summary>Gruppe, in die nur Mikrofone laufen (z. B. „Microphones“).</summary>
    public bool IsMicOnlyGroup(StripModel g)
    {
        var sources = Session.Routes.Where(r => r.Target == g.Id).Select(r => Session.Strips.FirstOrDefault(x => x.Id == r.Source)).ToList();
        return g.Kind == StripKind.Subgroup && sources.Count > 0 && sources.All(x => x is not null && GasRoles.IsMic(x.Role));
    }

    /// <summary>Control Room, Liste „Personal“: was auf MAIN (deinem Kopfhörer) liegt.</summary>
    public ObservableCollection<ListenRowViewModel> PersonalRows { get; } = [];
    /// <summary>Control Room, Liste „Stream (OBS)“: was in den Stream geht.</summary>
    public ObservableCollection<ListenRowViewModel> StreamRows { get; } = [];

    private bool _editStream;
    /// <summary>Welche Liste der Control Room zeigt (nur Anzeige – ändert nicht, was du hörst).</summary>
    public bool ControlRoomShowsStream
    {
        get => _editStream;
        set { if (Set(ref _editStream, value)) OnPropertyChanged(nameof(ControlRoomShowsPersonal)); }
    }
    public bool ControlRoomShowsPersonal => !_editStream;

    /// <summary>
    /// Control Room wie im Entwurf: Monitor-Zug MON (Personal Mix) / STR (Stream Preview); Stream-Zug STR = dieser Bus,
    /// MON = Stream auf dem Monitor abhören. SUB1/SUB2 (einzelne Subgroups abhören) sind noch nicht gebaut und gesperrt.
    /// </summary>
    private void BuildControlRoomButtons(StripViewModel? monitor, StripViewModel? stream)
    {
        static string Later() => "Einzelne Subgroups abhören – noch nicht verfügbar";
        if (monitor is not null)
        {
            monitor.ControlRoomButtons.Add(new("MON", () => MainHearsPersonal && !MainHearsStream, () => SelectListen(false),
                () => "Personal: MAIN spielt nur deinen eigenen Mix. Umschalter wie oben – STR wechselt auf den Stream-Mix."));
            monitor.ControlRoomButtons.Add(new("STR", () => MainHearsStream && !MainHearsPersonal, () => SelectListen(true),
                () => "Stream: MAIN spielt nur das, was an OBS geht. Umschalter wie oben – MON wechselt zurück auf deinen Mix."));
            monitor.ControlRoomButtons.Add(new("SUB1", () => false, null, Later));
            monitor.ControlRoomButtons.Add(new("SUB2", () => false, null, Later));
        }
        if (stream is not null)
        {
            stream.ControlRoomButtons.Add(new("MON", () => MainHearsStream && !MainHearsPersonal, () => SelectListen(!(MainHearsStream && !MainHearsPersonal)),
                () => "Stream auf MAIN abhören (wie „Stream (OBS)“ oben). Nochmal klicken = zurück zu Personal."));
            stream.ControlRoomButtons.Add(new("STR", () => true, () => { }, () => "Das ist der Stream-Bus (geht an OBS)"));
            stream.ControlRoomButtons.Add(new("SUB1", () => false, null, Later));
            stream.ControlRoomButtons.Add(new("SUB2", () => false, null, Later));
        }
    }

    // --- Profil ------------------------------------------------------------------

    public string ProfileName => Session.ProfileName;

    /// <summary>Nach "Speichern unter" o. Ä.: Anzeige des Profilnamens aktualisieren.</summary>
    public void NotifyProfileName() => OnPropertyChanged(nameof(ProfileName));

    /// <summary>
    /// Übernimmt ein anderes Profil komplett (Import, Laden, Standard). Der Undo-Verlauf wird verworfen,
    /// weil er sich auf die alten Kanäle bezieht. Der Graph geht sofort an die Engine.
    /// </summary>
    public void ApplyProfile(SessionModel profile)
    {
        SendsOnFaderTarget = null;
        Session.ProfileName = profile.ProfileName;
        Session.Strips.Clear();
        Session.Strips.AddRange(profile.Strips);
        Session.Routes.Clear();
        Session.Routes.AddRange(profile.Routes);
        Session.Tabs.Clear();
        Session.Tabs.AddRange(profile.Tabs);
        Session.MainHearsPersonal = profile.MainHearsPersonal;
        Session.MainHearsStream = profile.MainHearsStream;
        Session.SoloMode = profile.SoloMode;
        Session.PanicActive = profile.PanicActive || Session.PanicActive;  // ein aktives Panic bleibt beim Profilwechsel
        Session.PanicTargets.Clear();
        Session.PanicTargets.AddRange(profile.PanicTargets);
        BuildStrips();
        RebuildSends();
        Matrix.Rebuild();
        _currentTab = null;
        RebuildTabs();
        RevalidateRouting();
        Undo.Clear();
        _engine?.CommitGraph(Session);
        SelectedStrip = VisibleStrips.FirstOrDefault();
        OnPropertyChanged(nameof(ProfileName));
        OnPropertyChanged(nameof(AnySolo));
        OnPropertyChanged(nameof(SoloMode));
        OnPropertyChanged(nameof(SoloModeText));
        OnPropertyChanged(nameof(IsPfl));
        OnPropertyChanged(nameof(PanicActive));
        OnPropertyChanged(nameof(PanicTooltip));
        OnPropertyChanged(nameof(MonitorStrip));
        OnPropertyChanged(nameof(StreamStrip));
        OnPropertyChanged(nameof(ControlRoomOutputs));
        OnPropertyChanged(nameof(MonitorSource));
        OnPropertyChanged(nameof(MainHearsPersonal));
        OnPropertyChanged(nameof(MainHearsStream));
        OnPropertyChanged(nameof(IsStreamPreview));
        OnPropertyChanged(nameof(MonitorSourceText));
        SyncFaderLayer();
        RebuildStreamReach();
        RoutingChanged?.Invoke(this, EventArgs.Empty);
        ProfileApplied?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? ProfileApplied;

    // --- Status ----------------------------------------------------------------

    private bool _engineConnected;
    private string _sampleRateText = "SR: — kHz", _bufferText = "Buffer: —";

    public bool IsDemoMode => Mode == MixerMode.Demo;
    public string ModeText => IsDemoMode ? "DEMO-MODUS · keine Engine verbunden · Pegel synthetisch" : "ENGINE";
    public bool IsEngineConnected => _engineConnected;
    public string EngineStatusText => IsDemoMode ? "Engine: nicht verbunden"
        : !_engineConnected ? "Engine: Verbindung verloren – verbinde neu …"
        : _audioState == "recovering" ? "Engine: verbunden · Audiogerät fehlt, wird wiederhergestellt …"
        : _audioState == "micMissing" ? "Engine: verbunden · Mikrofon nicht verfügbar, warte auf das Gerät …"
        : _audioState == "monitorNoVoicemeeter" ? "Engine: verbunden · Monitor läuft über VoiceMeeter, VoiceMeeter ist geschlossen – kein Ton. Kopfhörer in den Einstellungen direkt wählen."
        : "Engine: verbunden";

    private string _audioState = "running";

    /// <summary>Audiozustand des Hosts aus den Meter-Ereignissen ("running", "recovering", "micMissing").</summary>
    public void SetAudioState(string state)
    {
        if (state is not ("running" or "recovering" or "micMissing" or "monitorNoVoicemeeter")) state = "running";
        if (state == _audioState) return;
        _audioState = state;
        OnPropertyChanged(nameof(EngineStatusText));
        OnPropertyChanged(nameof(IsAudioDegraded));
    }

    /// <summary>True, solange ein Audiogerät fehlt (für die Warnfarbe der Statusanzeige).</summary>
    public bool IsAudioDegraded => _engineConnected && _audioState != "running";
    public string SampleRateText => _sampleRateText;
    public string BufferText => _bufferText;
    public string? LastMessage { get => _lastMessage; private set => Set(ref _lastMessage, value); }

    public void ReportMessage(string? message) => LastMessage = message;

    /// <summary>Übernimmt Host-Daten nach dem Verbinden; Gerätenamen ersetzen die Platzhalterquellen.</summary>
    public void SetEngineStatus(bool connected, double sampleRate = 0, int bufferFrames = 0, string? outputDevice = null, string? inputDevice = null)
    {
        _engineConnected = connected;
        if (sampleRate > 0)
        {
            _sampleRateText = "SR: " + (sampleRate / 1000).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " kHz";
            _bufferText = bufferFrames > 0 ? $"Buffer: {bufferFrames} samples (" + (1000.0 * bufferFrames / sampleRate).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " ms)" : "";
        }
        foreach (var s in AllStrips)
        {
            if (!string.IsNullOrEmpty(inputDevice) && s.Model.InputBinding == "capture:default") s.Model.Source = inputDevice;
            if (!string.IsNullOrEmpty(outputDevice) && s.Model.OutputBinding == "render:default") s.Model.Output = outputDevice;
            s.RefreshAll();
        }
        OnPropertyChanged(nameof(IsEngineConnected));
        OnPropertyChanged(nameof(EngineStatusText));
        OnPropertyChanged(nameof(SampleRateText));
        OnPropertyChanged(nameof(BufferText));
    }

    public Theme CurrentTheme
    {
        get => _theme;
        set
        {
            if (!Set(ref _theme, value)) return;
            AssignSections();
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // --- Banks / Auswahl ---------------------------------------------------------

    public MixerBank CurrentBank
    {
        get => _bank;
        set
        {
            var tab = Tabs.FirstOrDefault(t => !t.IsCustom && t.Bank == value);
            if (tab is not null) CurrentTab = tab;
        }
    }

    // --- Reiter ------------------------------------------------------------------

    private MixerTabViewModel? _currentTab;

    /// <summary>Feste Bereiche (Alle, Inputs …) und danach die eigenen Reiter des Profils.</summary>
    public ObservableCollection<MixerTabViewModel> Tabs { get; } = [];
    public RelayCommand AddTabCommand { get; }

    public MixerTabViewModel? CurrentTab
    {
        get => _currentTab;
        set
        {
            if (value is null || ReferenceEquals(value, _currentTab)) return;
            if (_currentTab is not null) _currentTab.IsSelected = false;
            _currentTab = value;
            _currentTab.IsSelected = true;
            if (!value.IsCustom) _bank = value.Bank;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CurrentBank));
            OnPropertyChanged(nameof(IsCustomTab));
            RefreshVisible();
        }
    }

    public bool IsCustomTab => _currentTab?.IsCustom == true;

    private void RebuildTabs()
    {
        var keepId = _currentTab?.Model?.Id;
        var keepBank = _currentTab is { IsCustom: false } ? _currentTab.Bank : (MixerBank?)null;
        Tabs.Clear();
        foreach (var (bank, name) in new[] { (MixerBank.All, "Alle"), (MixerBank.Inputs, "Inputs"), (MixerBank.Subgroups, "Subgroups"),
                                             (MixerBank.Aux, "AUX"), (MixerBank.Fx, "FX"), (MixerBank.Vca, "VCA") })
            Tabs.Add(new MixerTabViewModel(bank, name));
        foreach (var t in Session.Tabs) Tabs.Add(new MixerTabViewModel(t));
        _currentTab = null;
        CurrentTab = Tabs.FirstOrDefault(t => keepId is { } id && t.Model?.Id == id)
                     ?? Tabs.FirstOrDefault(t => !t.IsCustom && keepBank is { } b && t.Bank == b)
                     ?? Tabs[0];
    }

    private string NextTabName()
    {
        for (int i = 1; ; ++i)
        {
            var name = $"Reiter {i}";
            if (Session.Tabs.All(t => t.Name != name)) return name;
        }
    }

    /// <summary>Neuer eigener Reiter; zeigt anfangs den gewählten Kanal (falls vorhanden) und wird aktiv.</summary>
    public MixerTabModel AddTab(string name, IEnumerable<Guid>? strips = null)
    {
        var tab = new MixerTabModel { Name = string.IsNullOrWhiteSpace(name) ? NextTabName() : name.Trim() };
        if (strips is not null) foreach (var id in strips) if (Session.Find(id) is not null && !tab.Strips.Contains(id)) tab.Strips.Add(id);
        void Add() { Session.Tabs.Add(tab); RebuildTabs(); CurrentTab = Tabs.First(t => t.Model == tab); }
        void Remove() { Session.Tabs.Remove(tab); RebuildTabs(); }
        Add();
        Undo.Push($"Reiter {tab.Name} angelegt", Remove, Add);
        return tab;
    }

    public void RenameTab(MixerTabModel tab, string name)
    {
        name = name.Trim();
        var old = tab.Name;
        if (name.Length == 0 || name == old) return;
        void Apply(string n) { tab.Name = n; foreach (var t in Tabs) if (t.Model == tab) t.RefreshName(); }
        Apply(name);
        Undo.Push($"Reiter umbenannt: {name}", () => Apply(old), () => Apply(name));
    }

    public void RemoveTab(MixerTabModel tab)
    {
        var index = Session.Tabs.IndexOf(tab);
        if (index < 0) return;
        void Remove() { Session.Tabs.Remove(tab); RebuildTabs(); }
        void Restore() { Session.Tabs.Insert(Math.Min(index, Session.Tabs.Count), tab); RebuildTabs(); }
        Remove();
        Undo.Push($"Reiter {tab.Name} entfernt", Restore, Remove);
    }

    /// <summary>Reiter in der Leiste verschieben (delta −1 = nach links).</summary>
    public void MoveTab(MixerTabModel tab, int delta)
    {
        var from = Session.Tabs.IndexOf(tab);
        var to = from + delta;
        if (from < 0 || to < 0 || to >= Session.Tabs.Count) return;
        void Apply(int a, int b) { Session.Tabs.RemoveAt(a); Session.Tabs.Insert(b, tab); RebuildTabs(); }
        Apply(from, to);
        Undo.Push("Reiter verschoben", () => Apply(to, from), () => Apply(from, to));
    }

    public bool IsInTab(MixerTabModel tab, StripViewModel strip) => tab.Strips.Contains(strip.Id);

    /// <summary>Kanal in einem eigenen Reiter anzeigen oder daraus entfernen. Ändert kein Audio.</summary>
    public void SetStripInTab(MixerTabModel tab, StripViewModel strip, bool show)
    {
        var index = tab.Strips.IndexOf(strip.Id);
        if (show == (index >= 0)) return;
        void Add() { tab.Strips.Add(strip.Id); RefreshVisible(); }
        void AddAt() { tab.Strips.Insert(Math.Min(index, tab.Strips.Count), strip.Id); RefreshVisible(); }
        void Remove() { tab.Strips.Remove(strip.Id); RefreshVisible(); }
        if (show)
        {
            Add();
            Undo.Push($"{strip.Name} in {tab.Name}", Remove, Add);
        }
        else
        {
            Remove();
            Undo.Push($"{strip.Name} aus {tab.Name}", AddAt, Remove);
        }
    }

    // --- Kanäle verschieben ------------------------------------------------------

    /// <summary>
    /// Verschiebt einen Kanal vor einen anderen (null = ans Ende). In einem eigenen Reiter ändert das
    /// nur dessen Reihenfolge, sonst die Reihenfolge im ganzen Pult (auch Matrix). Ändert kein Audio.
    /// </summary>
    public void MoveStrip(StripViewModel strip, StripViewModel? before)
    {
        if (ReferenceEquals(strip, before)) return;
        if (_currentTab?.Model is { } tab)
        {
            var list = tab.Strips;
            var oldOrder = list.ToList();
            if (!list.Contains(strip.Id)) return;
            list.Remove(strip.Id);
            var at = before is null ? -1 : list.IndexOf(before.Id);
            list.Insert(at < 0 ? list.Count : at, strip.Id);
            var newOrder = list.ToList();
            if (oldOrder.SequenceEqual(newOrder)) return;
            void Apply(List<Guid> order) { tab.Strips.Clear(); tab.Strips.AddRange(order); RefreshVisible(); }
            RefreshVisible();
            Undo.Push($"{strip.Name} verschoben", () => Apply(oldOrder), () => Apply(newOrder));
            return;
        }
        var old = Session.Strips.ToList();
        Session.Strips.Remove(strip.Model);
        var idx = before is null ? -1 : Session.Strips.IndexOf(before.Model);
        Session.Strips.Insert(idx < 0 ? Session.Strips.Count : idx, strip.Model);
        var now = Session.Strips.ToList();
        if (old.SequenceEqual(now)) return;
        void ApplyAll(List<StripModel> order)
        {
            Session.Strips.Clear();
            Session.Strips.AddRange(order);
            ReorderStripViews();
        }
        ReorderStripViews();
        Undo.Push($"{strip.Name} verschoben", () => ApplyAll(old), () => ApplyAll(now));
    }

    /// <summary>Kanal um eine Position im aktuellen Reiter nach links (−1) oder rechts (+1).</summary>
    public void MoveStripBy(StripViewModel strip, int delta)
    {
        var i = VisibleStrips.IndexOf(strip);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= VisibleStrips.Count) return;
        // rechts: vor den übernächsten (bzw. ans Ende); links: vor den Vorgänger
        var before = delta < 0 ? VisibleStrips[j] : (j + 1 < VisibleStrips.Count ? VisibleStrips[j + 1] : null);
        if (delta > 0 && before is null && _currentTab?.Model is null)
        {
            // ans Ende des Bereichs, nicht des ganzen Pults: hinter den letzten sichtbaren
            var last = VisibleStrips[j];
            var after = Session.Strips.IndexOf(last.Model) + 1;
            before = after < Session.Strips.Count ? Find(Session.Strips[after].Id) : null;
        }
        MoveStrip(strip, before);
    }

    private void ReorderStripViews()
    {
        for (int i = 0; i < Session.Strips.Count; ++i)
        {
            var vm = AllStrips.First(x => ReferenceEquals(x.Model, Session.Strips[i]));
            var cur = AllStrips.IndexOf(vm);
            if (cur != i) AllStrips.Move(cur, i);
        }
        Renumber();
        RebuildQuickRoutes();
        RefreshVisible();
        Matrix.Rebuild();
    }

    public bool IsEmptyCustomTab => IsCustomTab && VisibleStrips.Count == 0;

    private void RefreshVisible()
    {
        RefreshVisibleCore();
        OnPropertyChanged(nameof(IsEmptyCustomTab));
    }

    /// <summary>
    /// Sichtbare Kanäle abgleichen statt neu aufbauen: nur verschobene, neue oder entfernte Kanäle ändern sich,
    /// alle anderen Kanalzüge bleiben stehen (Neuaufbau aller Züge war der Ruckler im Kanal-Editor).
    /// </summary>
    private void RefreshVisibleCore()
    {
        var target = new List<StripViewModel>();
        try
        {
            FillVisible(target);
            for (int i = VisibleStrips.Count - 1; i >= 0; i--)
                if (!target.Contains(VisibleStrips[i])) VisibleStrips.RemoveAt(i);
            for (int i = 0; i < target.Count; i++)
            {
                if (i < VisibleStrips.Count && ReferenceEquals(VisibleStrips[i], target[i])) continue;
                var at = VisibleStrips.IndexOf(target[i]);
                if (at >= 0) VisibleStrips.Move(at, i);
                else VisibleStrips.Insert(i, target[i]);
            }
        }
        finally { AssignSections(); }
    }

    /// <summary>
    /// Abschnitte (CONSOLE V2): zusammenhängende Kanäle eines Bereichs bilden einen Abschnitt; der erste trägt
    /// Titel und Anzahl ("HARDWARE INPUTS (2)"), alle tragen die Bereichsfarbe für das durchgehende Band.
    /// </summary>
    private void AssignSections()
    {
        foreach (var s in AllStrips) s.SetSection(null, s.SectionColorHex, false, false);
        var list = VisibleStrips.ToList();
        for (int i = 0; i < list.Count;)
        {
            var (title, token) = SectionOf(list[i]);
            int j = i;
            while (j < list.Count && SectionOf(list[j]).Title == title) j++;
            var color = _theme[token].ToString();
            var icon = title switch
            {
                "HARDWARE INPUTS" => "\uE720",
                "VIRTUAL INPUTS" => "\uE7F4",
                "SUBGROUPS" => "\uE81E",
                "AUX BUSES" => "\uE8B9",
                "FX RETURNS" => "\uE9E9",
                _ => "\uE71D",
            };
            for (int k = i; k < j; k++)
                list[k].SetSection(k == i ? $"{title} ({j - i})" : null, color, k == i, k == j - 1, icon);
            i = j;
        }
    }

    /// <summary>Feste Reiter: Bereiche in Pult-Reihenfolge Hardware → Virtual → Subgroups → AUX → FX → VCA (stabil).</summary>
    private static int AreaRank(StripViewModel s) => s.Kind switch
    {
        StripKind.Input => GasRoles.AreaOf(s.Model) == StripArea.HardwareInput ? 0 : 1,
        StripKind.Subgroup => 2,
        StripKind.Aux => 3,
        StripKind.Fx => 4,
        StripKind.Vca => 5,
        _ => 6,
    };

    private static (string Title, ThemeToken Token) SectionOf(StripViewModel s) => s.Kind switch
    {
        StripKind.Input => GasRoles.AreaOf(s.Model) == StripArea.HardwareInput ? ("HARDWARE INPUTS", ThemeToken.Hardware) : ("VIRTUAL INPUTS", ThemeToken.Virtual),
        StripKind.Subgroup => ("SUBGROUPS", ThemeToken.Group),
        StripKind.Aux => ("AUX BUSES", ThemeToken.Group),
        StripKind.Fx => ("FX RETURNS", ThemeToken.Group),
        StripKind.Vca => ("VCA", ThemeToken.TextSecondary),
        _ => ("OUTPUTS", ThemeToken.Accent),
    };

    private void FillVisible(List<StripViewModel> into)
    {
        if (_currentTab?.Model is { } custom)
        {
            foreach (var id in custom.Strips)
                if (Find(id) is { } vm) into.Add(vm);
            return;
        }
        foreach (var s in AllStrips)
        {
            // Im Kanal-Editor bleiben ausgeblendete Kanäle (gedimmt) sichtbar, damit man sie wieder einblenden kann.
            if (s.Kind == StripKind.Master || (s.Model.Hidden && !IsLayoutEditing)) continue;
            var show = _bank switch
            {
                MixerBank.Inputs => s.Kind == StripKind.Input,
                MixerBank.Subgroups => s.Kind == StripKind.Subgroup,
                MixerBank.Aux => s.Kind == StripKind.Aux,
                MixerBank.Fx => s.Kind == StripKind.Fx,
                MixerBank.Vca => s.Kind == StripKind.Vca,
                _ => true,
            };
            if (show) into.Add(s);
        }
        var sorted = into.OrderBy(AreaRank).ToList();   // OrderBy ist stabil
        into.Clear();
        into.AddRange(sorted);
    }

    public StripViewModel? SelectedStrip
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            if (_selected is not null) _selected.IsSelected = false;
            _selected = value;
            if (_selected is not null) _selected.IsSelected = true;
            OnPropertyChanged();
            FatChannel.Load(_selected);
        }
    }

    public StripViewModel? Find(Guid id) => AllStrips.FirstOrDefault(s => s.Id == id);

    public IReadOnlyList<string> MemberNamesOf(StripViewModel strip) => strip.Kind switch
    {
        StripKind.Subgroup => Session.RoutesTo(strip.Id).Where(r => r.Enabled).Select(r => Session.Find(r.Source)?.Name ?? "?").ToList(),
        StripKind.Vca => strip.Model.VcaMembers.Select(id => Session.Find(id)?.Name ?? "?").ToList(),
        _ => [],
    };

    // --- Sends-on-Fader ----------------------------------------------------------

    public StripViewModel? SendsOnFaderTarget
    {
        get => _sendsOnFaderTarget;
        set
        {
            if (value is not null && (!value.HasAudio || value.Kind == StripKind.Input)) return;
            if (!Set(ref _sendsOnFaderTarget, value)) return;
            foreach (var s in AllStrips)
            {
                s.ActiveSend = value is null || s == value ? null : Session.FindRoute(s.Id, value.Id);
            }
            OnPropertyChanged(nameof(IsSendsOnFader));
            OnPropertyChanged(nameof(ShowSendsBanner));
            OnPropertyChanged(nameof(SendsOnFaderText));
            OnPropertyChanged(nameof(FaderLayerText));
            OnPropertyChanged(nameof(FaderLayerToolTip));
            OnPropertyChanged(nameof(IsChannelFaderLayer));
            ExitSendsOnFaderCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsSendsOnFader => _sendsOnFaderTarget is not null;
    /// <summary>Banner oben nur bei echtem Sends-on-Fader – die Mix-Ebene Personal/Stream zeigt der Control Room selbst.</summary>
    public bool ShowSendsBanner => _sendsOnFaderTarget is { } t && t.Model.Role is not (GasRoles.Monitor or GasRoles.Stream);
    public string SendsOnFaderText => _sendsOnFaderTarget is null ? "" : $"SENDS ON FADER: {_sendsOnFaderTarget.Name} – Fader steuern Sends";

    // --- Faderebene Personal / Stream ------------------------------------------------

    private bool _channelFaders;
    /// <summary>
    /// Kanal-Fader statt Mix-Ebene: Fader zeigen den Gesamtpegel des Kanals (wirkt auf alles, auch VOD/Recording).
    /// Aus (Standard): Fader zeigen den Pegel im gerade gehörten Mix – Personal oder Stream, getrennt voneinander.
    /// </summary>
    public bool IsChannelFaderLayer
    {
        get => _channelFaders || _sendsOnFaderTarget is null;
        set { _channelFaders = value; SyncFaderLayer(); OnPropertyChanged(); }
    }

    /// <summary>Faderebene an den gehörten Mix koppeln: Personal → Pegel auf MAIN, Stream → Pegel im Stream.</summary>
    public void SyncFaderLayer()
    {
        if (_channelFaders) { SendsOnFaderTarget = null; return; }
        var role = (MainHearsPersonal, MainHearsStream) switch
        {
            (true, false) => GasRoles.Monitor,
            (false, true) => GasRoles.Stream,
            _ => null,
        };
        SendsOnFaderTarget = role is null ? null : AllStrips.FirstOrDefault(x => x.Kind == StripKind.Master && x.Model.Role == role);
    }

    public string FaderLayerText => _sendsOnFaderTarget?.Model.Role switch
    {
        GasRoles.Monitor => "Fader: dein Pegel",
        GasRoles.Stream => "Fader: Stream-Pegel",
        null => "Fader: Kanal gesamt",
        _ => "Fader: " + _sendsOnFaderTarget.Name,
    };

    public string FaderLayerToolTip => _sendsOnFaderTarget?.Model.Role switch
    {
        GasRoles.Monitor => "Die Kanal-Fader stellen ein, wie laut DU jeden Kanal auf MAIN hörst. Der Stream bleibt davon unberührt.\nMic: Fader = Lautstärke beim Mithören.",
        GasRoles.Stream => "Die Kanal-Fader stellen ein, wie laut jeder Kanal im STREAM ist. Dein Kopfhörer-Mix bleibt davon unberührt.",
        null => "Die Kanal-Fader stellen den Gesamtpegel ein – wirkt auf MAIN, Stream, VOD und Recording zugleich.",
        _ => SendsOnFaderText,
    };

    /// <summary>Umschalter oben im Control Room: MAIN spielt entweder deinen Mix (Personal) oder den Stream-Mix.</summary>
    public void SelectListen(bool stream)
    {
        if (stream && (Session.FindRole(GasRoles.Monitor) is null || Session.FindRole(GasRoles.Stream) is null))
        {
            LastMessage = "Dafür braucht es einen MAIN- und einen Stream-Ausgang.";
            return;
        }
        if (Session.MainHearsPersonal != !stream || Session.MainHearsStream != stream)
        {
            Session.MainHearsPersonal = !stream;
            Session.MainHearsStream = stream;
            MainChanged();
        }
        SyncFaderLayer();
    }

    // --- Parameteränderungen (alle undo-fähig) -----------------------------------

    public void SetStripFader(StripViewModel s, double db)
    {
        db = FaderScale.ClampDb(db);
        var old = s.Model.FaderDb;
        if (old.Equals(db)) return;
        void Apply(double v)
        {
            s.Model.FaderDb = v;
            _engine?.SetFader(s.Id, v);
            s.RefreshAll();
        }
        Apply(db);
        Undo.Push($"Fader {s.Name}", () => Apply(old), () => Apply(db), ("fader", s.Id));
    }

    public void SetStripTrim(StripViewModel s, double db)
    {
        db = Math.Clamp(db, -24, 24);
        var old = s.Model.TrimDb;
        if (old.Equals(db)) return;
        void Apply(double v) { s.Model.TrimDb = v; _engine?.SetTrim(s.Id, v); s.RefreshAll(); }
        Apply(db);
        Undo.Push($"Trim {s.Name}", () => Apply(old), () => Apply(db), ("trim", s.Id));
    }

    public void SetStripPan(StripViewModel s, double pan)
    {
        pan = Math.Clamp(Math.Round(pan, 2), -1, 1);
        var old = s.Model.Pan;
        if (old.Equals(pan)) return;
        void Apply(double v) { s.Model.Pan = v; _engine?.SetPan(s.Id, v); s.RefreshAll(); }
        Apply(pan);
        Undo.Push($"Pan {s.Name}", () => Apply(old), () => Apply(pan), ("pan", s.Id));
    }

    /// <summary>Stereobreite (XY-Pad Y im Stereo-Modus): 0 = mono, 1 = neutral, 2 = doppelt breit. Undo wie Pan.</summary>
    public void SetStripWidth(StripViewModel s, double width)
    {
        if (!s.HasWidth) return;
        width = Math.Clamp(Math.Round(width, 2), 0, 2);
        var old = s.Model.Width;
        if (old.Equals(width)) return;
        void Apply(double v) { s.Model.Width = v; _engine?.SetWidth(s.Id, v); s.RefreshAll(); }
        Apply(width);
        Undo.Push($"Breite {s.Name}", () => Apply(old), () => Apply(width), ("width", s.Id));
    }

    /// <summary>
    /// Kanal ein- oder ausblenden (nur Anzeige: Audio, Routing und Pegel laufen unverändert weiter).
    /// Gilt für die festen Ansichten und den Control Room; eigene Reiter zeigen ihre gewählten Kanäle.
    /// </summary>
    public void SetStripHidden(StripViewModel s, bool hidden)
    {
        var old = s.Model.Hidden;
        if (old == hidden) return;
        void Apply(bool v)
        {
            s.Model.Hidden = v;
            s.NotifyLayoutEdit();
            RefreshVisible();
            OnPropertyChanged(nameof(ControlRoomOutputs));
            OnPropertyChanged(nameof(HiddenCount));
            OnPropertyChanged(nameof(HasHidden));
            OnPropertyChanged(nameof(ShowAllHiddenText));
        }
        Apply(hidden);
        Undo.Push(hidden ? $"{s.Name} ausgeblendet" : $"{s.Name} eingeblendet", () => Apply(old), () => Apply(hidden));
    }

    /// <summary>Mehrere Kanäle auf einmal (Dialog „Kanäle anzeigen“), ein Undo-Schritt.</summary>
    public void SetHiddenMany(IReadOnlyDictionary<Guid, bool> hidden)
    {
        var changes = hidden.Where(kv => Find(kv.Key) is { } vm && vm.Model.Hidden != kv.Value)
                            .Select(kv => (Vm: Find(kv.Key)!, Old: Find(kv.Key)!.Model.Hidden, New: kv.Value)).ToList();
        if (changes.Count == 0) return;
        void Apply(bool forward)
        {
            foreach (var c in changes) { c.Vm.Model.Hidden = forward ? c.New : c.Old; c.Vm.NotifyLayoutEdit(); }
            RefreshVisible();
            OnPropertyChanged(nameof(ControlRoomOutputs));
            OnPropertyChanged(nameof(HiddenCount));
            OnPropertyChanged(nameof(HasHidden));
            OnPropertyChanged(nameof(ShowAllHiddenText));
        }
        Apply(true);
        Undo.Push($"Sichtbarkeit von {changes.Count} Kanälen", () => Apply(false), () => Apply(true));
        LastMessage = $"{changes.Count(c => c.New)} ausgeblendet, {changes.Count(c => !c.New)} eingeblendet – Audio läuft unverändert weiter.";
    }

    public int HiddenCount => AllStrips.Count(x => x.Model.Hidden);
    public bool HasHidden => HiddenCount > 0;
    public string ShowAllHiddenText => $"Alle einblenden ({HiddenCount})";

    /// <summary>Klang (XY-Pad Y bei Mono-Kanälen): -1 warm … +1 hell. Undo wie Pan.</summary>
    public void SetStripTone(StripViewModel s, double tone)
    {
        if (!s.HasAudio) return;
        tone = Math.Clamp(Math.Round(tone, 2), -1, 1);
        var old = s.Model.Tone;
        if (old.Equals(tone)) return;
        void Apply(double v) { s.Model.Tone = v; _engine?.SetTone(s.Id, v); s.RefreshAll(); }
        Apply(tone);
        Undo.Push($"Klang {s.Name}", () => Apply(old), () => Apply(tone), ("tone", s.Id));
    }

    // --- Kanal-DSP ----------------------------------------------------------------------

    /// <summary>Ändert die DSP eines Kanals (mit Undo, Ziehen wird über den Schlüssel zusammengefasst) und schickt sie an die Engine.</summary>
    public void ChangeDsp(StripViewModel s, string description, Action<StripModel> mutate, object? coalesceKey = null)
    {
        if (!s.HasAudio) return;
        var before = DspSnapshot.Take(s.Model);
        mutate(s.Model);
        var after = DspSnapshot.Take(s.Model);
        if (before.SameAs(after)) return;
        if (after.Dynamics.DuckEnabled && after.Dynamics.DuckSource is null)
        {
            after.Dynamics.DuckSource = DefaultDuckSource(s)?.Id;
            s.Model.Dynamics.DuckSource = after.Dynamics.DuckSource;
        }
        var limiterChanged = before.Dynamics.LimiterEnabled != after.Dynamics.LimiterEnabled
            || !before.Dynamics.LimiterCeilingDb.Equals(after.Dynamics.LimiterCeilingDb);
        void Apply(DspSnapshot v)
        {
            v.Restore(s.Model);
            _engine?.SetDsp(s.Model, Session);
            if (limiterChanged) CommitLimiterRoutes();
            s.NotifyDsp();
            NotifyDspStatus();
        }
        Apply(after);
        Undo.Push($"{description} {s.Name}", () => Apply(before), () => Apply(after), coalesceKey);
    }

    private int DspActiveCount => Session.Strips.Count(x => x.CarriesAudio && (x.EqEnabled || x.Dynamics.CompressorEnabled || x.Dynamics.GateEnabled || x.Dynamics.DuckEnabled || x.Dynamics.LimiterEnabled || x.Dynamics.VoxEnabled));
    public bool AnyDspActive => DspActiveCount > 0;
    public string DspStatusText => DspActiveCount switch { 0 => "DSP: bereit", 1 => "DSP: 1 Kanal", var n => $"DSP: {n} Kanäle" };
    public string DspStatusToolTip => "EQ, Gate, Kompressor, Stimmenverzerrer und Ducking laufen live in der Engine (vor dem Fader), der Limiter danach. Grün = mindestens ein Kanal nutzt DSP.";
    private void NotifyDspStatus() { OnPropertyChanged(nameof(AnyDspActive)); OnPropertyChanged(nameof(DspStatusText)); }

    /// <summary>Fat Channel bearbeitet das Modell direkt: Stand an die Engine geben.</summary>
    internal void PushDsp(StripViewModel s) { _engine?.SetDsp(s.Model, Session); s.NotifyDsp(); NotifyDspStatus(); }

    /// <summary>Schaltet EQ, Kompressor, Gate oder Ducking an/aus.</summary>
    public void SetDspEnabled(StripViewModel s, DspKind kind, bool on) =>
        ChangeDsp(s, $"{DspName(kind)} {(on ? "an" : "aus")}", m =>
        {
            switch (kind)
            {
                case DspKind.Eq: m.EqEnabled = on; break;
                case DspKind.Comp: m.Dynamics.CompressorEnabled = on; break;
                case DspKind.Gate: m.Dynamics.GateEnabled = on; break;
                case DspKind.Duck: m.Dynamics.DuckEnabled = on; break;
                case DspKind.Limit: m.Dynamics.LimiterEnabled = on; break;
                case DspKind.Vox: m.Dynamics.VoxEnabled = on; break;
            }
        });

    /// <summary>Doppelklick im Editor: Werte des Bereichs auf Standard, An/Aus bleibt.</summary>
    public void ResetDsp(StripViewModel s, DspKind kind) =>
        ChangeDsp(s, $"{DspName(kind)} zurückgesetzt", m =>
        {
            switch (kind)
            {
                case DspKind.Eq: m.Eq = [.. EqMath.DefaultBands()]; break;
                case DspKind.Comp: m.Dynamics.ResetCompressor(); break;
                case DspKind.Gate: m.Dynamics.ResetGate(); break;
                case DspKind.Duck: m.Dynamics.ResetDuck(); break;
                case DspKind.Limit: m.Dynamics.ResetLimiter(); break;
                case DspKind.Vox: m.Dynamics.ResetVox(); break;
            }
        });

    public static string DspName(DspKind k) => k switch
    {
        DspKind.Eq => "EQ", DspKind.Comp => "Kompressor", DspKind.Gate => "Gate", DspKind.Duck => "Ducking", DspKind.Vox => "Stimmenverzerrer", _ => "Limiter",
    };

    /// <summary>Ducking-Quelle: Mic 1, sonst das erste Mikrofon bzw. der erste andere Eingang.</summary>
    public StripModel? DefaultDuckSource(StripViewModel target) =>
        Session.FindRole(GasRoles.Mic1) is { } m1 && m1.Id != target.Id ? m1
        : Session.Strips.FirstOrDefault(x => x.Id != target.Id && x.Kind == StripKind.Input && x.Role.StartsWith("mic", StringComparison.Ordinal))
          ?? Session.Strips.FirstOrDefault(x => x.Id != target.Id && x.Kind == StripKind.Input);

    /// <summary>Mögliche Ducking-Quellen (Kanäle mit Audio außer dem Ziel).</summary>
    public IReadOnlyList<StripModel> DuckSourceCandidates(StripViewModel target) =>
        [.. Session.Strips.Where(x => x.Id != target.Id && x.CarriesAudio && x.Kind == StripKind.Input)];

    // --- Mehrspur-Aufnahme --------------------------------------------------------------

    private double _recSeconds = -1;
    public bool IsRecording => _recSeconds >= 0;
    private double _recLeft = -1;
    /// <summary>Weniger als 10 Minuten Platz für die laufende Aufnahme.</summary>
    public bool DiskLow => IsRecording && _recLeft >= 0 && _recLeft < 600;
    public double RecordSecondsLeft => _recLeft;
    public string DiskLeftText => _recLeft < 0 ? "" : $"Platz noch für {TimeSpan.FromSeconds(Math.Floor(_recLeft)).ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture)}";
    public string RecordButtonText => IsRecording ? "REC " + TimeSpan.FromSeconds(Math.Floor(_recSeconds)).ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture) : "REC";
    public string RecordToolTip => IsRecording
        ? "Aufnahme läuft – klicken zum Beenden. Marker: Knopf daneben oder Strg+Alt+K." + (DiskLow ? $"\nSpeicherplatz knapp: {DiskLeftText}" : "")
        : ArmedStrips.Count == 0
            ? "Mehrspur-Aufnahme: zuerst Kanäle scharf schalten (REC am Kanal), dann hier starten"
            : $"Mehrspur-Aufnahme starten: {ArmedStrips.Count} Spur(en) – {string.Join(", ", ArmedStrips.Select(x => x.Name))}";

    /// <summary>Scharf geschaltete Kanäle in Pult-Reihenfolge (eine WAV-Datei je Kanal).</summary>
    public IReadOnlyList<StripModel> ArmedStrips => [.. Session.Strips.Where(x => x.RecordArm && x.CarriesAudio)];

    /// <summary>Aus dem Meter-Ereignis: Sekunden der laufenden Aufnahme oder &lt; 0.</summary>
    public void SetRecordingSeconds(double seconds, double secondsLeft = -1)
    {
        var was = IsRecording;
        var oldText = RecordButtonText;
        var oldLow = DiskLow;
        _recSeconds = seconds;
        _recLeft = seconds >= 0 ? secondsLeft : -1;
        if (oldLow != DiskLow) { OnPropertyChanged(nameof(DiskLow)); OnPropertyChanged(nameof(RecordToolTip)); }
        if (DiskLow) OnPropertyChanged(nameof(DiskLeftText));
        if (was != IsRecording) { OnPropertyChanged(nameof(IsRecording)); OnPropertyChanged(nameof(RecordToolTip)); }
        if (oldText != RecordButtonText) OnPropertyChanged(nameof(RecordButtonText));
    }

    /// <summary>Gain-Reduction-Anzeige aus dem Meter-Ereignis.</summary>
    public void ApplyReduction(IReadOnlyDictionary<Guid, (double Comp, double Gate, double Duck, double Lim)> red, double dt)
    {
        foreach (var s in AllStrips)
            s.UpdateReduction(red.TryGetValue(s.Id, out var r) ? r : (0, 0, 0, 0), dt);
    }

    public void SetStripMute(StripViewModel s, bool mute)
    {
        var old = s.Model.Mute;
        if (old == mute) return;
        void Apply(bool v)
        {
            s.Model.Mute = v;
            if (s.Model.Sidetone.Enabled) _engine?.CommitGraph(Session);  // Sidetone folgt dem Mic-Mute
            else _engine?.SetMute(s.Id, v || IsPanicMuted(s.Model));       // Panic-Latch bleibt wirksam
            s.RefreshAll();
        }
        Apply(mute);
        Undo.Push($"{(mute ? "Mute" : "Unmute")} {s.Name}", () => Apply(old), () => Apply(mute));
    }

    /// <summary>Fat Channel als Popup (CONSOLE V2): wählt den Kanal und bittet die Oberfläche um das Fenster.</summary>
    public void RequestFatChannel(StripViewModel s)
    {
        if (!s.HasAudio) return;
        SelectedStrip = s;
        FatChannelRequested?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? FatChannelRequested;

    /// <summary>Plugin-Fenster (VST3) für einen Kanal anfordern.</summary>
    public void RequestPlugins(StripViewModel s) => PluginsRequested?.Invoke(this, s);
    public event EventHandler<StripViewModel>? PluginsRequested;

    // --- Control Room (Kap. 9) -------------------------------------------------

    public StripViewModel? MonitorStrip => AllStrips.FirstOrDefault(x => x.Model.Role == GasRoles.Monitor);
    public StripViewModel? StreamStrip => AllStrips.FirstOrDefault(x => x.Model.Role == GasRoles.Stream);

    // --- Umbenennen (Kap. 8) --------------------------------------------------

    /// <summary>Benennt einen Kanal um (Undo). Leer = verwerfen. Rolle, ID und Routing bleiben unverändert.</summary>
    public bool RenameStrip(StripViewModel s, string? name)
    {
        var neu = (name ?? "").Trim();
        if (neu.Length == 0 || neu == s.Name) return false;
        if (neu.Length > 40) neu = neu[..40];
        var old = s.Name;
        void Apply(string v) { s.Model.Name = v; s.NotifyName(); Matrix.Rebuild(); foreach (var x in AllStrips) foreach (var q in x.QuickRoutes) q.Refresh(); }
        Apply(neu);
        Undo.Push($"{old} → {neu} umbenannt", () => Apply(old), () => Apply(neu));
        return true;
    }

    // --- Layout bearbeiten (Kap. 12) -------------------------------------------

    private LayoutSnapshot? _layoutSnapshot;

    private sealed record LayoutSnapshot(List<StripModel> Order, Dictionary<Guid, (string Name, string Color, bool Hidden)> Look,
                                         List<MixerTabModel> Tabs, Dictionary<MixerTabModel, (string Name, List<Guid> Strips)> TabContent);

    /// <summary>Layout-Bearbeitung: nur dann lassen sich Kanäle per Ziehen verschieben.</summary>
    public bool IsLayoutEditing => _layoutSnapshot is not null;

    public void BeginLayoutEdit()
    {
        if (_layoutSnapshot is not null) return;
        _layoutSnapshot = new LayoutSnapshot(
            Session.Strips.ToList(),
            Session.Strips.ToDictionary(x => x.Id, x => (x.Name, x.ColorHex, x.Hidden)),
            Session.Tabs.ToList(),
            Session.Tabs.ToDictionary(t => t, t => (t.Name, t.Strips.ToList())));
        LayoutEditChanged();
        LastMessage = "Kanal-Editor: Kanäle am Kopf ziehen, umbenennen, mit dem Auge ein-/ausblenden – dann Speichern oder Abbrechen.";
    }

    /// <summary>Übernimmt das Layout ins aktuelle Profil (die Sitzung wird automatisch gesichert).</summary>
    public void SaveLayoutEdit()
    {
        if (_layoutSnapshot is null) return;
        _layoutSnapshot = null;
        LayoutEditChanged();
        LastMessage = $"Layout für „{Session.ProfileName}“ übernommen.";
    }

    /// <summary>Stellt Reihenfolge, Namen, Farben, Sichtbarkeit und Reiter vom Beginn der Bearbeitung wieder her. Audio bleibt unberührt.</summary>
    public void CancelLayoutEdit()
    {
        if (_layoutSnapshot is not { } snap) return;
        _layoutSnapshot = null;
        var current = Session.Strips.ToHashSet();
        Session.Strips.Clear();
        Session.Strips.AddRange(snap.Order.Where(current.Contains));
        Session.Strips.AddRange(current.Where(x => !snap.Order.Contains(x)));   // inzwischen neu angelegte Kanäle bleiben
        foreach (var st in Session.Strips)
            if (snap.Look.TryGetValue(st.Id, out var look)) { st.Name = look.Name; st.ColorHex = look.Color; st.Hidden = look.Hidden; }
        Session.Tabs.Clear();
        foreach (var t in snap.Tabs)
        {
            var (name, strips) = snap.TabContent[t];
            t.Name = name;
            t.Strips.Clear();
            t.Strips.AddRange(strips);
            Session.Tabs.Add(t);
        }
        ReorderStripViews();
        foreach (var vm in AllStrips) { vm.NotifyName(); vm.RefreshAll(); }
        RebuildTabs();
        LayoutEditChanged();
        LastMessage = "Layout-Änderungen verworfen.";
    }

    /// <summary>Kanal-Editor an/aus: ausgeblendete Kanäle werden (gedimmt) gezeigt, das Auge erscheint.</summary>
    private void LayoutEditChanged()
    {
        OnPropertyChanged(nameof(IsLayoutEditing));
        RefreshVisible();
        foreach (var vm in AllStrips) vm.NotifyLayoutEdit();
    }

    /// <summary>Alle ausgeblendeten Kanäle wieder einblenden (ein Undo-Schritt).</summary>
    public void ShowAllHidden() => SetHiddenMany(AllStrips.Where(x => x.Model.Hidden).ToDictionary(x => x.Id, _ => false));

    // --- Panic (Kap. 16) -------------------------------------------------------

    /// <summary>Panic aktiv: öffentliche Ausgänge (bzw. gewählte Ziele) sind nach der Summierung stumm.</summary>
    public bool PanicActive => Session.PanicActive;

    public bool IsPanicMuted(StripModel st) => Session.PanicActive && Session.EffectivePanicTargets().Any(t => t.Id == st.Id);

    public string PanicTooltip => Session.PanicActive
        ? "PANIC AKTIV – stumm: " + string.Join(", ", Session.EffectivePanicTargets().Select(t => t.Name)) + ". Klicken zum Entsperren."
        : "Panic: sofort stumm – " + string.Join(", ", Session.EffectivePanicTargets().Select(t => t.Name)) + ". Monitor läuft weiter.";

    /// <summary>
    /// Schaltet Panic. Bewusst ohne Undo: Entsperren ist eine eigene, ausdrückliche Aktion. Benutzer-Mutes
    /// bleiben unangetastet – nach dem Entsperren ist alles wie vorher, nichts wird ungefragt entstummt.
    /// </summary>
    public void SetPanic(bool active)
    {
        if (Session.PanicActive == active) return;
        Session.PanicActive = active;
        _engine?.CommitGraph(Session);
        foreach (var st in AllStrips) st.RefreshAll();
        OnPropertyChanged(nameof(PanicActive));
        OnPropertyChanged(nameof(PanicTooltip));
        LastMessage = active
            ? "PANIC: " + string.Join(", ", Session.EffectivePanicTargets().Select(t => t.Name)) + " stumm."
            : "Panic entsperrt – vorherige Mutes unverändert.";
        PanicChanged?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? PanicChanged;

    /// <summary>Graph neu übertragen (z. B. nach einer Option, die nur die Kompilierung ändert).</summary>
    public void RecommitGraph() => _engine?.CommitGraph(Session);

    // --- Monitor-Quelle (Kap. 3) ----------------------------------------------

    /// <summary>Kurzwahl: Personal = MAIN nur eigener Mix, StreamPreview = MAIN nur Stream-Mix.</summary>
    public MonitorSource MonitorSource
    {
        get => Session.MonitorSource;
        set
        {
            var p = value == MonitorSource.Personal;
            if (Session.MainHearsPersonal == p && Session.MainHearsStream == !p) return;
            if (!p && (Session.FindRole(GasRoles.Monitor) is null || Session.FindRole(GasRoles.Stream) is null))
            {
                LastMessage = "Dafür braucht es einen MAIN- und einen Stream-Ausgang.";
                return;
            }
            Session.MonitorSource = value;   // ändert nur, was MAIN abspielt – der Stream bleibt unberührt
            MainChanged();
        }
    }

    /// <summary>Statusleiste: "Mode: Mix" bzw. "Mode: Stream Preview".</summary>
    public string ModeText2 => (MainHearsPersonal, MainHearsStream) switch
    {
        (true, true) => "MAIN: Mix + Stream",
        (false, true) => "MAIN: Stream",
        (false, false) => "MAIN: aus",
        _ => "MAIN: Mix",
    };

    /// <summary>Control Room: weitere Ausgänge als Karten, Recording und VOD zuerst (wie im Entwurf).</summary>
    public IEnumerable<StripViewModel> ControlRoomOutputs => Masters
        .Where(m => !m.IsControlRoomMain && !m.Model.Hidden)
        .OrderBy(m => m.Model.Role switch { GasRoles.Recording => 0, GasRoles.Vod => 1, GasRoles.ChatMic => 2, GasRoles.Speakers => 3, _ => 4 });

    /// <summary>MON am MAIN-Zug: eigener Mix auf MAIN (unabhängig von STR).</summary>
    public bool MainHearsPersonal
    {
        get => Session.MainHearsPersonal;
        set { if (Session.MainHearsPersonal != value) { Session.MainHearsPersonal = value; MainChanged(); } }
    }

    /// <summary>STR am MAIN-Zug: Stream-Mix auf MAIN (unabhängig von MON).</summary>
    public bool MainHearsStream
    {
        get => Session.MainHearsStream;
        set
        {
            if (Session.MainHearsStream == value) return;
            if (value && (Session.FindRole(GasRoles.Monitor) is null || Session.FindRole(GasRoles.Stream) is null))
            {
                LastMessage = "Dafür braucht es einen MAIN- und einen Stream-Ausgang.";
                return;
            }
            Session.MainHearsStream = value;
            MainChanged();
        }
    }

    private void MainChanged()
    {
        _engine?.CommitGraph(Session);
        OnPropertyChanged(nameof(MainHearsPersonal));
        OnPropertyChanged(nameof(MainHearsStream));
        OnPropertyChanged(nameof(MonitorSource));
        OnPropertyChanged(nameof(IsStreamPreview));
        OnPropertyChanged(nameof(MonitorSourceText));
        OnPropertyChanged(nameof(ModeText2));
        foreach (var st in AllStrips) st.RefreshAll();
    }

    public bool IsStreamPreview
    {
        get => Session.MonitorSource == MonitorSource.StreamPreview;
        set => MonitorSource = value ? MonitorSource.StreamPreview : MonitorSource.Personal;
    }

    public string MonitorSourceText => ModeText2 + " – Personal = du hörst deinen Mix, Stream = du hörst, was an OBS geht. Die Kanal-Fader zeigen den Pegel im gewählten Mix.";

    // --- Sidetone (Kap. 4) ----------------------------------------------------

    /// <summary>Eigene Stimme hören (nur Monitor). Startet leise; Undo möglich.</summary>
    public void SetSidetone(StripViewModel s, bool enabled, double? gainDb = null, SidetoneTap? tap = null)
    {
        if (s.Kind != StripKind.Input) return;
        var st = s.Model.Sidetone;
        var old = (st.Enabled, st.GainDb, st.Tap);
        var neu = (enabled, Math.Clamp(gainDb ?? st.GainDb, -60, 6), tap ?? st.Tap);
        if (old == neu) return;
        void Apply((bool On, double Db, SidetoneTap Tap) v)
        {
            st.Enabled = v.On;
            st.GainDb = v.Db;
            st.Tap = v.Tap;
            _engine?.CommitGraph(Session);
            s.RefreshAll();
        }
        Apply(neu);
        Undo.Push($"Sidetone {s.Name}", () => Apply(old), () => Apply(neu), ("sidetone", s.Id));
        // Sauber einmal hören: läuft das Mic zusätzlich über eine reine Mic-Gruppe auf MAIN, diesen Weg trennen.
        if (enabled && !old.Enabled && Session.FindRole(GasRoles.Monitor) is { } mainOut)
        {
            foreach (var g in Session.Routes.Where(r => r.Source == s.Id && r.Enabled).Select(r => r.Target).ToList())
            {
                var grp = Session.Strips.FirstOrDefault(x => x.Id == g);
                if (grp is null || !IsMicOnlyGroup(grp)) continue;
                foreach (var r in Session.Routes.Where(r => r.Source == grp.Id && r.Target == mainOut.Id).ToList()) RemoveRoute(r);
            }
        }
        var monitor = Session.FindRole(GasRoles.Monitor);
        if (enabled && monitor is not null && GraphRules.Reaches(Session, s.Id, monitor.Id))
            LastMessage = $"{s.Name} liegt schon direkt auf MAIN – Mithören wird nicht doppelt addiert.";
        else if (enabled && monitor is { } m && IsLikelyLoudspeaker(m.Output))
            LastMessage = "Achtung: MAIN läuft über Lautsprecher – Rückkopplungsgefahr.";
    }

    private static readonly string[] HeadsetHints =
        ["headset", "headphone", "kopfhörer", "kraken", "arctis", "hyperx", "cloud", "blackshark", "barracuda", "kaira", "astro", "virtuoso", "hs80", "g pro", "g435", "g733", "buds", "airpods", "earphone", "in-ear"];

    /// <summary>
    /// Windows nennt fast jeden Wiedergabeendpunkt „Lautsprecher (…)“ – auch Headsets.
    /// Warnung nur, wenn der Name nach Lautsprecher klingt und nicht nach Kopfhörer/Headset.
    /// </summary>
    public static bool IsLikelyLoudspeaker(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return false;
        var o = output.ToLowerInvariant();
        if (HeadsetHints.Any(o.Contains)) return false;
        return o.Contains("lautsprecher") || o.Contains("speaker");
    }

    public void SetStripSolo(StripViewModel s, bool solo)
    {
        if (!s.HasAudio) return;
        var old = s.Model.Solo;
        if (old == solo) return;
        void Apply(bool v) { s.Model.Solo = v; _engine?.CommitGraph(Session); s.RefreshAll(); OnPropertyChanged(nameof(AnySolo)); }
        Apply(solo);
        Undo.Push($"Solo {s.Name}", () => Apply(old), () => Apply(solo));
    }

    /// <summary>Solo wirkt ausschließlich auf den Monitorbus, nie auf Stream/Recording.</summary>
    public bool AnySolo => AllStrips.Any(s => s.Model.Solo);

    public SoloMode SoloMode
    {
        get => Session.SoloMode;
        set
        {
            var old = Session.SoloMode;
            if (old == value) return;
            void Apply(SoloMode m)
            {
                Session.SoloMode = m;
                if (AnySolo) _engine?.CommitGraph(Session);
                OnPropertyChanged(nameof(SoloMode));
                OnPropertyChanged(nameof(SoloModeText));
                OnPropertyChanged(nameof(IsPfl));
            }
            Apply(value);
            Undo.Push(value == SoloMode.Pfl ? "Solo PFL" : "Solo AFL", () => Apply(old), () => Apply(value));
        }
    }

    public bool IsPfl => Session.SoloMode == SoloMode.Pfl;
    public string SoloModeText => IsPfl ? "PFL" : "AFL";

    public void ToggleSoloMode() => SoloMode = IsPfl ? SoloMode.Afl : SoloMode.Pfl;

    /// <summary>Alle Solos aus (ein Undo-Schritt).</summary>
    public void ClearSolo()
    {
        var soloed = AllStrips.Where(x => x.Model.Solo).ToList();
        if (soloed.Count == 0) return;
        void Apply(bool on)
        {
            foreach (var x in soloed) { x.Model.Solo = on; x.RefreshAll(); }
            _engine?.CommitGraph(Session);
            OnPropertyChanged(nameof(AnySolo));
        }
        Apply(false);
        Undo.Push("Solo aus", () => Apply(true), () => Apply(false));
    }

    public void SetStripArm(StripViewModel s, bool arm)
    {
        if (!s.HasAudio) return;
        var old = s.Model.RecordArm;
        if (old == arm) return;
        void Apply(bool v) { s.Model.RecordArm = v; s.RefreshAll(); OnPropertyChanged(nameof(RecordToolTip)); }
        Apply(arm);
        Undo.Push($"Arm {s.Name}", () => Apply(old), () => Apply(arm));
    }

    public void SetRouteGain(RouteModel route, double db)
    {
        db = FaderScale.ClampDb(db);
        var old = route.GainDb;
        if (old.Equals(db)) return;
        void Apply(double v)
        {
            route.GainDb = v;
            // Räuspern/Piep: Mic-Routen sind in der Engine stumm – ein Pegelwechsel darf sie nicht wieder öffnen.
            if ((Session.CoughActive || Session.BleepActive) && Find(route.Source) is { Kind: StripKind.Input } src && GasRoles.IsMic(src.Model.Role))
                _engine?.CommitGraph(Session);
            else _engine?.SetRouteGain(route.Id, v);
            RefreshRouteViews(route);
        }
        Apply(db);
        Undo.Push("Send-Pegel", () => Apply(old), () => Apply(db), ("send", route.Id));
    }

    public void SetRoutePan(RouteModel route, double pan)
    {
        pan = Math.Clamp(pan, -1, 1);
        var old = route.Pan;
        if (old.Equals(pan)) return;
        void Apply(double v) { route.Pan = v; _engine?.SetRoutePan(route.Id, v); RefreshRouteViews(route); }
        Apply(pan);
        Undo.Push("Send-Pan", () => Apply(old), () => Apply(pan), ("sendpan", route.Id));
    }

    /// <summary>Beendet die Zusammenfassung laufender Gesten (z. B. Maus losgelassen).</summary>
    public void EndGesture()
    {
        Undo.Seal();
        if (_limiterRoutesDirty) { _limiterRoutesDirty = false; RecommitGraph(); }
    }

    // Der Kanal-Limiter wirkt auch auf die Sends (Grenze steht im Graphen an den Routen). Beim Ziehen der
    // Limiter-Linie höchstens alle 100 ms neu übertragen, am Ende der Geste auf jeden Fall.
    private bool _limiterRoutesDirty;
    private long _limiterCommitTicks;

    private void CommitLimiterRoutes()
    {
        var now = Environment.TickCount64;
        if (now - _limiterCommitTicks >= 100)
        {
            _limiterCommitTicks = now;
            _limiterRoutesDirty = false;
            RecommitGraph();
        }
        else _limiterRoutesDirty = true;
    }

    // --- Quellen -----------------------------------------------------------------

    /// <summary>Liefert die aktuelle Quellenauswahl vom Host (null ohne Verbindung). Setzt das Fenster.</summary>
    public Func<Task<SourceCatalog?>>? SourceProvider { get; set; }

    /// <summary>Weist einem Eingangskanal eine Quelle zu (Gerät, Programm, abgegriffene Wiedergabe oder keine).</summary>
    public void SetInputSource(StripViewModel s, string binding, string label)
    {
        if (s.Kind != StripKind.Input) return;
        var oldBinding = s.Model.InputBinding;
        var oldLabel = s.Model.Source;
        if (oldBinding == binding && oldLabel == label) return;
        void Apply(string b, string l)
        {
            s.Model.InputBinding = b;
            s.Model.Source = l;
            s.RefreshAll();
            _engine?.CommitGraph(Session);
            RoutingChanged?.Invoke(this, EventArgs.Empty);
        }
        Apply(binding, label);
        Undo.Push($"Quelle {s.Name}: {label}", () => Apply(oldBinding, oldLabel), () => Apply(binding, label));
        LastMessage = binding.StartsWith("app:", StringComparison.Ordinal)
            ? $"{label} läuft jetzt über {s.Name}: GDL legt das Programm auf ein eigenes stilles Gerät und ist damit der einzige Weg zum Ohr."
            : null;
    }

    /// <summary>Weist einem AUX-Bus oder Ausgang ein Wiedergabegerät zu ("device:Name", "render:default" oder leer).</summary>
    public void SetOutputDevice(StripViewModel s, string binding, string label)
    {
        if (!s.CanChooseOutput) return;
        var oldBinding = s.Model.OutputBinding;
        var oldLabel = s.Model.Output;
        if (oldBinding == binding && oldLabel == label) return;
        void Apply(string b, string l)
        {
            s.Model.OutputBinding = b;
            s.Model.Output = l;
            s.RefreshAll();
            _engine?.CommitGraph(Session);
            RoutingChanged?.Invoke(this, EventArgs.Empty);
        }
        Apply(binding, label);
        Undo.Push($"Ausgang {s.Name}: {label}", () => Apply(oldBinding, oldLabel), () => Apply(binding, label));
        LastMessage = null;
    }

    /// <summary>Schnellknopf: Route Kanal → Ziel ein (POST) oder alle Routen dorthin aus.</summary>
    public void ToggleQuickRoute(StripViewModel source, StripModel target)
    {
        var existing = Session.RoutesFrom(source.Id).Where(r => r.Target == target.Id).ToList();
        if (existing.Any(r => r.Enabled))
        {
            foreach (var r in existing) RemoveRoute(r);
        }
        else
        {
            // Kein zweiter Weg zum selben Ziel: läuft der Kanal schon über eine Gruppe dorthin, würde er doppelt
            // (lauter, ggf. mit Kammfilter) ankommen.
            if (GraphRules.Reaches(Session, source.Id, target.Id))
            {
                var via = Session.RoutesFrom(source.Id).Where(r => r.Enabled && GraphRules.Reaches(Session, r.Target, target.Id))
                    .Select(r => Session.Find(r.Target)?.Name).FirstOrDefault();
                LastMessage = $"{source.Name} kommt schon über {via ?? "eine Gruppe"} auf {target.Name} – nicht doppelt geroutet. Dort ausschalten oder hier statt der Gruppe nutzen.";
                foreach (var q in source.QuickRoutes) q.Refresh();
                return;
            }
            foreach (var r in existing) RemoveRoute(r);  // ausgeschaltete Reste ersetzen
            TryAddRoute(source.Id, target.Id);
        }
        foreach (var q in source.QuickRoutes) q.Refresh();
    }

    // --- Routing -----------------------------------------------------------------

    public bool TryAddRoute(Guid source, Guid target, Tap tap = Tap.PostFader)
    {
        var (allowed, reason, warnings) = GraphRules.CanAddRoute(Session, source, target, tap);
        if (!allowed)
        {
            LastMessage = reason;
            return false;
        }
        var route = new RouteModel { Source = source, Target = target, Tap = tap };
        void Add() { Session.Routes.Add(route); OnRoutingChanged(); }
        void Remove() { Session.Routes.Remove(route); OnRoutingChanged(); }
        Add();
        Undo.Push($"Route {Session.Find(source)?.Name} → {Session.Find(target)?.Name}", Remove, Add);
        LastMessage = warnings.Count > 0 ? "Warnung: " + string.Join("; ", warnings) : null;
        return true;
    }

    public bool RemoveRoute(RouteModel route)
    {
        var index = Session.Routes.IndexOf(route);
        if (index < 0) return false;
        void Remove() { Session.Routes.Remove(route); OnRoutingChanged(); }
        void Restore() { Session.Routes.Insert(Math.Min(index, Session.Routes.Count), route); OnRoutingChanged(); }
        Remove();
        Undo.Push($"Route entfernt {Session.Find(route.Source)?.Name} → {Session.Find(route.Target)?.Name}", Restore, Remove);
        LastMessage = null;
        return true;
    }

    public void SetRouteTap(RouteModel route, Tap tap)
    {
        var old = route.Tap;
        if (old == tap) return;
        if (Session.FindRoute(route.Source, route.Target, tap) is not null)
        {
            LastMessage = "Eine Route mit diesem Abgriff existiert bereits";
            return;
        }
        void Apply(Tap t) { route.Tap = t; OnRoutingChanged(); }
        Apply(tap);
        Undo.Push("Abgriffspunkt", () => Apply(old), () => Apply(tap));
    }

    private void OnRoutingChanged()
    {
        RebuildStreamReach();
        RebuildSends();
        RevalidateRouting();
        if (_sendsOnFaderTarget is { } t)
        {
            foreach (var s in AllStrips) s.ActiveSend = s == t ? null : Session.FindRoute(s.Id, t.Id);
        }
        foreach (var s in AllStrips) s.RefreshAll();
        _engine?.CommitGraph(Session);
        Matrix.Refresh();
        RoutingChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshRouteViews(RouteModel route)
    {
        Find(route.Source)?.RefreshAll();
        Matrix.RefreshCell(route);
    }

    private void RebuildSends()
    {
        foreach (var s in AllStrips)
        {
            s.Sends.Clear();
            foreach (var r in Session.RoutesFrom(s.Id))
            {
                var target = Session.Find(r.Target);
                if (target is { Kind: StripKind.Aux or StripKind.Fx }) s.Sends.Add(new SendViewModel(this, r, target));
            }
        }
    }

    private void RevalidateRouting()
    {
        Warnings.Clear();
        foreach (var issue in GraphRules.Validate(Session)) Warnings.Add(issue.Message);
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(WarningCountText));
    }

    public bool HasWarnings => Warnings.Count > 0;
    public string WarningCountText => Warnings.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // --- Meter -------------------------------------------------------------------

    /// <summary>Anzeige-Ballistik aller Meter (aus den Einstellungen).</summary>
    public void ApplyMeterSettings(double decayDbPerSecond, double peakHoldSeconds)
    {
        foreach (var s in AllStrips)
        {
            foreach (var m in new[] { s.MeterL, s.MeterR })
            {
                m.DecayDbPerSecond = decayDbPerSecond;
                m.PeakHoldSeconds = peakHoldSeconds;
            }
        }
    }

    /// <summary>Übernimmt einen Meter-Frame (Peak linear je Strip) mit Zeitdelta in Sekunden.</summary>
    public void ApplyMeters(IReadOnlyDictionary<Guid, (double L, double R)> peaks, double dt)
    {
        var clips = 0;
        foreach (var s in AllStrips)
        {
            var (l, r) = peaks.TryGetValue(s.Id, out var p) ? p : (0, 0);
            s.UpdateMeter(l, r, dt);
            if (s.ClipLatched) clips++;
        }
        SetClipCount(clips);
        UpdateLive(dt);
    }

    // --- Clip-Anzeigen im ganzen Studio ---------------------------------------------

    /// <summary>Anzahl Kanäle/Busse mit gehaltener Clip-Anzeige.</summary>
    public int ClipCount { get; private set; }
    public bool AnyClip => ClipCount > 0;
    public string ClipText => ClipCount switch { 0 => "CLIP", 1 => "CLIP 1", var n => $"CLIP {n}" };
    public string ClipToolTip => ClipCount == 0
        ? "Keine Übersteuerung. Klick oder F9 setzt alle Clip-Anzeigen im Studio zurück."
        : $"Übersteuert: {string.Join(", ", AllStrips.Where(x => x.ClipLatched).Select(x => x.Name))}\nKlick oder F9: alle Clip-Anzeigen im Studio zurücksetzen";

    private void SetClipCount(int n)
    {
        if (n == ClipCount) return;
        ClipCount = n;
        OnPropertyChanged(nameof(ClipCount)); OnPropertyChanged(nameof(AnyClip)); OnPropertyChanged(nameof(ClipText)); OnPropertyChanged(nameof(ClipToolTip));
    }

    /// <summary>Setzt die Clip-Anzeigen aller Kanäle, Gruppen und Ausgänge zurück.</summary>
    public void ResetAllClips()
    {
        foreach (var s in AllStrips) s.ResetClipCommand.Execute(null);
        SetClipCount(0);
    }
}
