using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Nodes;
using GdlStudio.Core.Engine;
using GdlStudio.Core.Mvvm;
using GdlStudio.Core.Session;
using GdlStudio.Core.Settings;
using GdlStudio.Core.Soundboard;

namespace GdlStudio.Core.ViewModels;

public sealed class PadViewModel : ObservableObject
{
    private SoundPad _model;
    private bool _playing;
    private double _progress;
    private string _remaining = "";

    public PadViewModel(SoundPad model, int index)
    {
        _model = model;
        Index = index;
    }

    public int Index { get; }
    public SoundPad Model
    {
        get => _model;
        internal set { _model = value; OnPropertyChanged(string.Empty); }
    }

    public Guid Id => _model.Id;
    public bool IsEmpty => _model.IsEmpty;
    public string Name => _model.IsEmpty ? "leer" : _model.DisplayName;
    public string ColorHex => _model.ColorHex;
    public string ModeText => PadModes.Title(_model.Mode) + (_model.Exclusive ? " · exklusiv" : "");
    public string GainText => _model.GainDb.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + " dB";
    public string HotkeyText => _model.Hotkey.Length > 0 && HotkeyCombo.TryParse(_model.Hotkey, out var c) ? c.ToString() : "";
    public string NumberText => (Index + 1).ToString(CultureInfo.InvariantCulture);
    public string ToolTip => IsEmpty
        ? $"Pad {Index + 1}: leer – Datei hierher ziehen oder Rechtsklick ▸ Datei wählen"
        : $"{Name}\n{_model.Path}\n{ModeText} · {GainText}{(HotkeyText.Length > 0 ? " · " + HotkeyText : "")}\nKlick: abspielen · Rechtsklick: bearbeiten";

    public bool IsPlaying { get => _playing; private set => Set(ref _playing, value); }
    /// <summary>0..1 Fortschritt des laufenden Klangs.</summary>
    public double Progress { get => _progress; private set => Set(ref _progress, value); }
    public string RemainingText { get => _remaining; private set => Set(ref _remaining, value); }

    internal void SetState((double Position, double Length)? state)
    {
        IsPlaying = state is not null;
        if (state is { } s && s.Length > 0)
        {
            Progress = Math.Clamp(s.Position / s.Length, 0, 1);
            var left = Math.Max(0, s.Length - s.Position);
            RemainingText = _model.Mode == PadModes.Loop ? "∞" : "-" + TimeSpan.FromSeconds(Math.Ceiling(left)).ToString(@"m\:ss", CultureInfo.InvariantCulture);
        }
        else
        {
            Progress = 0;
            RemainingText = "";
        }
    }
}

/// <summary>
/// Soundboard Pro: Pads mit Audiodateien, Modus, Pegel, Farbe und Hotkey. Spielt über den eingebauten Player
/// des Hosts in einen Kanalzug mit der Quelle "player:soundboard".
/// </summary>
public sealed class SoundboardViewModel : ObservableObject
{
    public const string PlayerBinding = "player:soundboard";
    private readonly MixerViewModel _mixer;
    private readonly Func<JsonObject, Task<EngineReply>>? _send;
    private SoundboardSettings _settings;
    private string _status = "";

    public SoundboardViewModel(MixerViewModel mixer, SoundboardSettings settings, Func<JsonObject, Task<EngineReply>>? send)
    {
        _mixer = mixer;
        _send = send;
        _settings = settings.Normalize();
        Rebuild();
    }

    public ObservableCollection<PadViewModel> Pads { get; } = [];
    public SoundboardSettings Settings => _settings;
    public int Columns => _settings.Columns;
    /// <summary>Einstellungen geändert (zum Speichern).</summary>
    public event EventHandler? SettingsChanged;
    public string Status { get => _status; private set => Set(ref _status, value); }

    /// <summary>Kanalzug, der das Soundboard ausgibt (Quelle "player:soundboard"), oder null.</summary>
    public StripViewModel? Channel => _mixer.AllStrips.FirstOrDefault(s => s.Kind == StripKind.Input && s.Model.InputBinding == PlayerBinding);
    public bool HasChannel => Channel is not null;
    public string ChannelText => Channel is { } c ? $"Ausgabe über Kanal „{c.Name}“ – Fader, Routing und Aufnahme wie bei jedem Kanal" : "Noch kein Kanal: „Kanal einrichten“ legt das Soundboard auf einen freien Eingang";

    /// <summary>Wählt den Kanal fürs Soundboard: vorhandener „Soundboard“-Kanal, sonst der erste freie AUX IN.</summary>
    public StripViewModel? EnsureChannel()
    {
        if (Channel is { } c) return c;
        var inputs = _mixer.AllStrips.Where(s => s.Kind == StripKind.Input).ToList();
        var pick = inputs.FirstOrDefault(s => s.Model.Role == GasRoles.LegacySoundboard || s.Name.Contains("Soundboard", StringComparison.OrdinalIgnoreCase))
                   ?? inputs.FirstOrDefault(s => s.Model.Role.StartsWith("auxin", StringComparison.Ordinal) && s.Model.InputBinding.Length == 0)
                   ?? inputs.FirstOrDefault(s => s.Model.Role.StartsWith("auxin", StringComparison.Ordinal));
        if (pick is null) { Status = "Kein freier Eingang für das Soundboard gefunden."; return null; }
        _mixer.SetInputSource(pick, PlayerBinding, "GAS Soundboard");
        if (pick.Model.Role.StartsWith("auxin", StringComparison.Ordinal) && pick.Rename("Soundboard")) { }
        RefreshChannel();
        Status = $"Soundboard läuft jetzt über „{pick.Name}“. Routing in der Matrix prüfen (z. B. auf Stream und MAIN).";
        return pick;
    }

    public void RefreshChannel()
    {
        OnPropertyChanged(nameof(Channel));
        OnPropertyChanged(nameof(HasChannel));
        OnPropertyChanged(nameof(ChannelText));
    }

    private void Rebuild()
    {
        Pads.Clear();
        for (int i = 0; i < _settings.Pads.Count; i++) Pads.Add(new PadViewModel(_settings.Pads[i], i));
        OnPropertyChanged(nameof(Columns));
    }

    public void ReplaceSettings(SoundboardSettings settings)
    {
        _settings = settings.Normalize();
        Rebuild();
    }

    private PadViewModel? Find(Guid id) => Pads.FirstOrDefault(p => p.Id == id);

    private void Store(PadViewModel pad, SoundPad model)
    {
        pad.Model = model;
        _settings.Pads[pad.Index] = model;
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task<EngineReply?> SendAsync(JsonObject req)
    {
        if (_send is null) { Status = "Soundboard braucht den Audio-Host."; return null; }
        try
        {
            var r = await _send(req);
            if (!r.Ok) Status = r.ErrorCode == "NO_SOUNDBOARD" ? "Der Audio-Host ist zu alt für das Soundboard – GAS neu installieren." : r.ErrorMessage ?? "Fehler";
            return r;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or OperationCanceledException)
        {
            Status = "Soundboard: " + ex.Message;
            return null;
        }
    }

    /// <summary>Pad gedrückt (Klick, Hotkey, MIDI, Stream Deck).</summary>
    public async Task PressAsync(Guid id)
    {
        if (Find(id) is not { } pad || pad.IsEmpty) return;
        if (!HasChannel) Status = "Hinweis: Kein Kanal hat das Soundboard als Quelle – „Kanal einrichten“ drücken, sonst ist nichts zu hören.";
        var r = await SendAsync(EngineProtocol.SoundPress(pad.Model));
        if (r is { Ok: true } && HasChannel) Status = "";
    }

    public Task PressAsync(int index) => index >= 0 && index < Pads.Count ? PressAsync(Pads[index].Id) : Task.CompletedTask;

    /// <summary>Losgelassen: wirkt nur im Modus „Halten“.</summary>
    public async Task ReleaseAsync(Guid id)
    {
        if (Find(id) is { Model.Mode: PadModes.Hold }) await SendAsync(EngineProtocol.Sound("sbRelease", id));
    }

    public Task StopAllAsync() => SendAsync(EngineProtocol.Sound("sbStopAll"));
    public async Task StopAsync(Guid id) => await SendAsync(EngineProtocol.Sound("sbStop", id));

    /// <summary>Datei auf ein Pad legen (Name aus dem Dateinamen, falls leer) und gleich vorladen.</summary>
    public async Task<bool> AssignFileAsync(Guid id, string path)
    {
        if (Find(id) is not { } pad) return false;
        if (!SoundboardSettings.IsAudioFile(path)) { Status = "Keine Audiodatei: " + Path.GetFileName(path); return false; }
        var name = pad.IsEmpty || pad.Model.Name.Length == 0 ? Path.GetFileNameWithoutExtension(path) : pad.Model.Name;
        var gain = pad.IsEmpty ? _settings.DefaultGainDb : pad.Model.GainDb;
        Store(pad, pad.Model with { Path = path, Name = name, GainDb = gain });
        var r = await SendAsync(EngineProtocol.Sound("sbLoad", id, path));
        if (r is { Ok: true }) Status = $"„{name}“ geladen.";
        return r is null or { Ok: true };
    }

    public void Update(Guid id, Func<SoundPad, SoundPad> change)
    {
        if (Find(id) is not { } pad) return;
        var before = pad.Model;
        var after = change(before) with { Id = before.Id };
        after = after with { Mode = PadModes.Normalize(after.Mode), GainDb = Math.Clamp(after.GainDb, -60, 12) };
        Store(pad, after);
        if (Math.Abs(after.GainDb - before.GainDb) > 0.001 && pad.IsPlaying) _ = SendAsync(EngineProtocol.Sound("sbGain", id, gainDb: after.GainDb));
        if (after.Path != before.Path && after.Path.Length > 0) _ = SendAsync(EngineProtocol.Sound("sbLoad", id, after.Path));
    }

    public async Task ClearAsync(Guid id)
    {
        if (Find(id) is not { } pad) return;
        Store(pad, new SoundPad { Id = pad.Id, ColorHex = pad.Model.ColorHex });
        await SendAsync(EngineProtocol.Sound("sbUnload", id));
    }

    /// <summary>Zwei Pads tauschen (Ziehen eines Pads auf ein anderes).</summary>
    public void Swap(Guid a, Guid b)
    {
        if (Find(a) is not { } pa || Find(b) is not { } pb || pa == pb) return;
        var ma = pa.Model;
        Store(pa, pb.Model);
        Store(pb, ma);
    }

    public void SetColumns(int columns)
    {
        _settings.Columns = Math.Clamp(columns, 2, 8);
        OnPropertyChanged(nameof(Columns));
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Mehr Pads (bis 64).</summary>
    public void AddRow()
    {
        var n = Math.Min(SoundboardSettings.MaxPads - _settings.Pads.Count, _settings.Columns);
        for (int i = 0; i < n; i++) _settings.Pads.Add(new SoundPad { ColorHex = SoundboardSettings.Palette[_settings.Pads.Count % SoundboardSettings.Palette.Length] });
        Rebuild();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Alle belegten Pads vorladen (nach Verbindung oder Host-Neustart) – erster Druck ohne Ladezeit.</summary>
    public async Task PreloadAsync()
    {
        if (_send is null) return;
        int failed = 0;
        foreach (var p in Pads.Where(p => !p.IsEmpty).ToList())
        {
            var r = await SendAsync(EngineProtocol.Sound("sbLoad", p.Id, p.Model.Path));
            if (r is { Ok: false }) failed++;
        }
        if (failed > 0) Status = $"{failed} Pad(s) konnten nicht geladen werden (Datei verschoben oder gelöscht?).";
    }

    /// <summary>Spielstand aus dem Meter-Ereignis.</summary>
    public void ApplyState(IReadOnlyDictionary<Guid, (double Position, double Length)> state)
    {
        foreach (var p in Pads) p.SetState(state.TryGetValue(p.Id, out var s) ? s : null);
    }

    /// <summary>Hotkeys der Pads (Aktion "pad:&lt;id&gt;").</summary>
    public IEnumerable<(string Action, string Combo)> Hotkeys() =>
        Pads.Where(p => !p.IsEmpty && p.Model.Hotkey.Length > 0).Select(p => ("pad:" + p.Id.ToString("N"), p.Model.Hotkey));

    public static bool TryPadAction(string action, out Guid id)
    {
        id = Guid.Empty;
        return action.StartsWith("pad:", StringComparison.Ordinal) && Guid.TryParse(action.AsSpan(4), out id);
    }
}
