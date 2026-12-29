using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using GdlStudio.Core.Engine;
using GdlStudio.Core.Mvvm;
using GdlStudio.Core.Settings;
using GdlStudio.Core.Theming;

namespace GdlStudio.Core.ViewModels;

/// <summary>Bearbeitungskopie der Einstellungen für den Einstellungsdialog.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    public const string DefaultId = "default";
    public const string NoneId = "none";

    private readonly AppSettings _original;
    private DeviceOption? _output, _input;
    private int _bufferMs;
    private Theme _theme;
    private double _decay, _hold, _subs;
    private bool _autoStart, _restore, _centered, _devicesAvailable;
    private string _deviceStatus = "";

    public SettingsViewModel(AppSettings current)
    {
        _original = current.Clone().Normalize();
        _bufferMs = _original.BufferMs;
        _theme = ThemeCatalog.Find(_original.ThemeId);
        _decay = _original.MeterDecayDbPerSecond;
        _hold = _original.PeakHoldSeconds;
        _subs = _original.SubButtonCount;
        _autoStart = _original.AutoStartHost;
        _restore = _original.RestoreSession;
        _centered = _original.StartCentered;
        _stopHost = _original.StopHostOnExit;
        _recFolder = _original.RecordingFolder;
        _recPost = _original.RecordPostFader;
        _recFormat = Math.Max(0, RecordFormats.All.ToList().FindIndex(f => f.Id == _original.RecordFormat));
        // Ohne Host: nur die gespeicherte Auswahl anzeigen.
        Outputs.Add(new DeviceOption(DefaultId, "Windows-Standardgerät", true));
        Inputs.Add(new DeviceOption(DefaultId, "Windows-Standardmikrofon", true));
        Inputs.Add(new DeviceOption(NoneId, "Kein Mikrofon", false));
        _output = Outputs[0];
        _input = _original.InputDeviceId == NoneId ? Inputs[1] : Inputs[0];
        DeviceStatus = "Geräteliste erscheint, sobald die Engine verbunden ist.";
    }

    public ObservableCollection<DeviceOption> Outputs { get; } = [];
    public ObservableCollection<DeviceOption> Inputs { get; } = [];
    public List<string> BufferOptions { get; } = [.. AppSettings.BufferOptionsMs.Select(ms => $"{ms} ms")];

    /// <summary>Index in BufferOptions (für die ComboBox; vermeidet int-Boxing in WinUI-Bindings).</summary>
    public int BufferIndex
    {
        get => Array.IndexOf(AppSettings.BufferOptionsMs, _bufferMs);
        set { if (value >= 0 && value < AppSettings.BufferOptionsMs.Length) BufferMs = AppSettings.BufferOptionsMs[value]; }
    }
    public List<Theme> Themes { get; } = [.. ThemeCatalog.All];

    public DeviceOption? SelectedOutput { get => _output; set { if (Set(ref _output, value)) OnPropertyChanged(nameof(OutputHint)); } }

    /// <summary>Virtuelles Kabel eines anderen Herstellers (VoiceMeeter, VB-CABLE) – gibt nur Ton aus, solange dessen Programm läuft.</summary>
    public static bool IsThirdPartyVirtual(string name) =>
        name.Contains("Voicemeeter", StringComparison.OrdinalIgnoreCase) || name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("CABLE ", StringComparison.OrdinalIgnoreCase);

    /// <summary>Hinweis unter der Monitor-Auswahl (GAS soll auch ohne VoiceMeeter laufen).</summary>
    public string OutputHint => _output is null ? ""
        : _output.Id == DefaultId ? "Ist der Windows-Standard ein virtuelles Gerät (z. B. VoiceMeeter), nimmt GAS automatisch das erste echte Gerät."
        : IsThirdPartyVirtual(_output.Name) ? "Achtung: Über dieses Gerät hörst du nur etwas, solange VoiceMeeter läuft. Für GAS ohne VoiceMeeter Kopfhörer oder Lautsprecher direkt wählen."
        : "Direkt auf dem Gerät – unabhängig von VoiceMeeter.";
    public DeviceOption? SelectedInput { get => _input; set => Set(ref _input, value); }
    public int BufferMs
    {
        get => _bufferMs;
        set { if (Set(ref _bufferMs, AppSettings.BufferOptionsMs.Contains(value) ? value : 10)) OnPropertyChanged(nameof(BufferIndex)); }
    }
    public Theme SelectedTheme { get => _theme; set => Set(ref _theme, value ?? ThemeCatalog.MidnightBlue); }
    public double MeterDecayDbPerSecond { get => _decay; set => Set(ref _decay, Math.Clamp(value, 5, 60)); }
    public double PeakHoldSeconds { get => _hold; set => Set(ref _hold, Math.Clamp(value, 0, 10)); }
    /// <summary>Subgroup-Schnellknöpfe je Eingang (Slider: double).</summary>
    public double SubButtonCount { get => _subs; set => Set(ref _subs, Math.Clamp(Math.Round(value), 0, 8)); }
    public bool AutoStartHost { get => _autoStart; set => Set(ref _autoStart, value); }
    public bool RestoreSession { get => _restore; set => Set(ref _restore, value); }
    public bool StartCentered { get => _centered; set => Set(ref _centered, value); }
    public bool StopHostOnExit { get => _stopHost; set => Set(ref _stopHost, value); }

    private string _recFolder;
    private bool _recPost;
    /// <summary>Ordner für Mehrspur-Aufnahmen; jede Aufnahme bekommt darin einen eigenen Unterordner.</summary>
    public string RecordingFolder { get => _recFolder; set => Set(ref _recFolder, value ?? ""); }
    /// <summary>0 = vor dem Fader (saubere Spuren), 1 = nach dem Fader.</summary>
    public int RecordTapIndex { get => _recPost ? 1 : 0; set { if (Set(ref _recPost, value == 1)) OnPropertyChanged(); } }
    public IReadOnlyList<string> RecordTapOptions { get; } = ["Vor dem Fader – saubere Spur (nach EQ/Dynamics)", "Nach dem Fader – so wie im Mix"];
    private int _recFormat;
    public IReadOnlyList<string> RecordFormatOptions { get; } = RecordFormats.All.Select(f => f.Title).ToList();
    public int RecordFormatIndex { get => _recFormat; set { if (Set(ref _recFormat, Math.Clamp(value, 0, RecordFormats.All.Count - 1))) OnPropertyChanged(nameof(RecordFormatHint)); } }
    /// <summary>Erklärung zur Absturzsicherung des gewählten Formats.</summary>
    public string RecordFormatHint => RecordFormats.All[_recFormat].Lossy
        ? "Wird zuerst als abgesicherte WAV aufgenommen und nach dem Stopp im Hintergrund umgewandelt; die WAV wird erst gelöscht, wenn die Datei fertig ist."
        : "Absturzsicher: Die Datei ist während der Aufnahme alle 2 Sekunden abspielbar gespeichert und wird nach einem Absturz beim nächsten Start repariert.";
    private bool _stopHost;
    public bool DevicesAvailable { get => _devicesAvailable; private set => Set(ref _devicesAvailable, value); }
    public string DeviceStatus { get => _deviceStatus; set => Set(ref _deviceStatus, value); }

    /// <summary>Übernimmt die Geräteliste des Hosts und wählt die gespeicherten Geräte aus.</summary>
    public void LoadDevices(IReadOnlyList<DeviceOption> render, IReadOnlyList<DeviceOption> capture)
    {
        string DefaultName(IReadOnlyList<DeviceOption> l) => l.FirstOrDefault(d => d.IsDefault)?.Name ?? "nicht vorhanden";
        Outputs.Clear();
        Outputs.Add(new DeviceOption(DefaultId, $"Windows-Standard ({DefaultName(render)})", true));
        // GDL-Geräte nie als Ausgabe anbieten: GDL Studio greift sie selbst ab (Rückkopplung).
        foreach (var d in render) if (!IsGdlDevice(d.Name)) Outputs.Add(d);
        Inputs.Clear();
        Inputs.Add(new DeviceOption(DefaultId, $"Windows-Standard ({DefaultName(capture)})", true));
        Inputs.Add(new DeviceOption(NoneId, "Kein Mikrofon", false));
        foreach (var d in capture) Inputs.Add(d);
        SelectedOutput = Outputs.FirstOrDefault(d => d.Id == _original.OutputDeviceId) ?? Outputs[0];
        SelectedInput = Inputs.FirstOrDefault(d => d.Id == _original.InputDeviceId)
            ?? (string.IsNullOrEmpty(_original.InputDeviceName) ? null : Inputs.FirstOrDefault(d => d.Name == _original.InputDeviceName))
            ?? Inputs[0];
        DevicesAvailable = true;
        DeviceStatus = $"{render.Count} Wiedergabe- und {capture.Count} Aufnahmegeräte gefunden.";
        if (_original.OutputDeviceId != DefaultId && SelectedOutput.Id == DefaultId)
            DeviceStatus += " Gespeichertes Ausgabegerät ist nicht angeschlossen – Standard ausgewählt.";
    }

    /// <summary>Interne Einspeisungen des Treibers ("GDL Intern Stream" …) – nie als Quelle oder Ausgabe anbieten.</summary>
    public static bool IsGdlInternal(string name) =>
        name.StartsWith("GAS INTERN ", StringComparison.Ordinal) || name.StartsWith("GDL Intern ", StringComparison.Ordinal);

    /// <summary>Eigenes virtuelles Gerät (GAS-Treiber, auch der frühere GDL-Treiber).</summary>
    public static bool IsGdlDevice(string name) =>
        name.StartsWith("GAS ", StringComparison.Ordinal) || name.StartsWith("GDL ", StringComparison.Ordinal) ||
        name.Contains("GameDeLux Audio System Virtual Audio", StringComparison.Ordinal) ||
        name.Contains("GDL Audio Studio Virtual Audio", StringComparison.Ordinal);

    public AppSettings ToSettings()
    {
        var s = _original.Clone();
        s.OutputDeviceId = SelectedOutput?.Id ?? DefaultId;
        s.InputDeviceId = SelectedInput?.Id ?? DefaultId;
        s.InputDeviceName = s.InputDeviceId is DefaultId or NoneId ? "" : SelectedInput?.Name ?? s.InputDeviceName;
        s.BufferMs = BufferMs;
        s.ThemeId = SelectedTheme.Id;
        s.MeterDecayDbPerSecond = MeterDecayDbPerSecond;
        s.PeakHoldSeconds = PeakHoldSeconds;
        s.SubButtonCount = (int)SubButtonCount;
        s.AutoStartHost = AutoStartHost;
        s.RestoreSession = RestoreSession;
        s.StartCentered = StartCentered;
        s.StopHostOnExit = StopHostOnExit;
        s.RecordingFolder = RecordingFolder.Trim();
        s.RecordPostFader = _recPost;
        s.RecordFormat = RecordFormats.All[_recFormat].Id;
        return s.Normalize();
    }

    public bool AudioChanged()
    {
        var s = ToSettings();
        return s.OutputDeviceId != _original.OutputDeviceId || s.InputDeviceId != _original.InputDeviceId || s.BufferMs != _original.BufferMs;
    }

    public JsonObject SetDevicesRequest()
    {
        var s = ToSettings();
        var r = EngineProtocol.Request("setDevices");
        r["output"] = s.OutputDeviceId;
        r["input"] = s.InputDeviceId;
        r["inputName"] = s.InputDeviceName;
        r["bufferMs"] = s.BufferMs;
        return r;
    }
}
