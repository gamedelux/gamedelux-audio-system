using System.Globalization;

namespace GdlStudio.Core.Midi;

public enum MidiKind { Note, Cc }

/// <summary>Eine MIDI-Zuordnung: Taste (Note) oder Regler (CC) auf einem Kanal → Ziel in GAS.</summary>
public sealed record MidiBinding
{
    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary>Gerätename; leer = jedes Gerät.</summary>
    public string Device { get; init; } = "";
    public MidiKind Kind { get; init; }
    /// <summary>MIDI-Kanal 1–16.</summary>
    public int Channel { get; init; } = 1;
    /// <summary>Notennummer bzw. CC-Nummer 0–127.</summary>
    public int Number { get; init; }
    /// <summary>Ziel, z. B. "fader:&lt;Kanal-ID&gt;", "mute:…", "pad:…", "action:cough", "record".</summary>
    public string Target { get; init; } = "";

    public string ControlText => (Kind == MidiKind.Note ? $"Note {Number}" : $"CC {Number}") + $" · Kanal {Channel}" + (Device.Length > 0 ? $" · {Device}" : "");
}

public sealed class MidiSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Eingänge, die GAS NICHT öffnet (alle anderen schon).</summary>
    public List<string> DisabledInputs { get; set; } = [];
    /// <summary>Gerät für Rückmeldung (LEDs, Motorfader); leer = gleichnamiges Ausgangsgerät des Controllers.</summary>
    public string Output { get; set; } = "";
    /// <summary>Fader erst übernehmen, wenn der Regler den aktuellen Wert erreicht (kein Sprung).</summary>
    public bool Pickup { get; set; } = true;
    public List<MidiBinding> Bindings { get; set; } = [];

    public MidiSettings Clone() => new() { Enabled = Enabled, DisabledInputs = [.. DisabledInputs], Output = Output, Pickup = Pickup, Bindings = [.. Bindings] };

    public MidiSettings Normalize()
    {
        DisabledInputs ??= [];
        Output ??= "";
        Bindings = (Bindings ?? []).Where(b => b is not null && b.Target is { Length: > 0 })
            .Select(b => b with { Channel = Math.Clamp(b.Channel, 1, 16), Number = Math.Clamp(b.Number, 0, 127), Device = b.Device ?? "" })
            .GroupBy(b => (b.Device, b.Kind, b.Channel, b.Number)).Select(g => g.Last())  // eine Taste = ein Ziel
            .ToList();
        return this;
    }
}

/// <summary>Kurze MIDI-Nachricht (Status + 2 Datenbytes) von einem Gerät.</summary>
public readonly record struct MidiMessage(string Device, byte Status, byte Data1, byte Data2)
{
    public int Type => Status & 0xF0;
    public int Channel => (Status & 0x0F) + 1;
    public bool IsNoteOn => Type == 0x90 && Data2 > 0;
    public bool IsNoteOff => Type == 0x80 || (Type == 0x90 && Data2 == 0);
    public bool IsCc => Type == 0xB0;
    public MidiKind? Kind => IsNoteOn || IsNoteOff ? MidiKind.Note : IsCc ? MidiKind.Cc : null;

    public static MidiMessage FromPacked(string device, uint packed) =>
        new(device, (byte)(packed & 0xFF), (byte)((packed >> 8) & 0x7F), (byte)((packed >> 16) & 0x7F));
}

public enum MidiPhase { Press, Release, Value }

/// <summary>Was eine eingehende Nachricht auslöst. Value: 0..1 (Regler), sonst 1 = gedrückt.</summary>
public readonly record struct MidiCommand(string Target, MidiPhase Phase, double Value);

/// <summary>Eine zu sendende Rückmeldung (an das Ausgabegerät).</summary>
public readonly record struct MidiOut(string Device, uint Packed);

/// <summary>
/// Übersetzt MIDI in GAS-Befehle und zurück (Rückmeldung). Reine Logik ohne Windows – testbar.
/// Lernen: <see cref="BeginLearn"/> setzt ein Ziel; die nächste Taste oder der nächste Regler wird ihm zugeordnet.
/// </summary>
public sealed class MidiRouter
{
    private MidiSettings _settings;
    private readonly Dictionary<Guid, (bool Caught, double Last)> _pickup = [];
    private readonly Dictionary<(string Device, int Channel, MidiKind Kind, int Number), uint> _sent = [];

    public MidiRouter(MidiSettings settings) => _settings = settings.Normalize();

    public MidiSettings Settings => _settings;
    public void Replace(MidiSettings settings) { _settings = settings.Normalize(); _pickup.Clear(); _sent.Clear(); }

    /// <summary>Aktueller Wert 0..1 eines Regler-Ziels (für Pickup); null = unbekannt.</summary>
    public Func<string, double?>? CurrentValue { get; set; }

    public string? LearnTarget { get; private set; }
    public event Action<MidiBinding>? Learned;
    public void BeginLearn(string target) => LearnTarget = target;
    public void CancelLearn() => LearnTarget = null;

    public static bool IsContinuous(string target) => target.StartsWith("fader:", StringComparison.Ordinal) || target.StartsWith("gain:", StringComparison.Ordinal);

    public IReadOnlyList<MidiCommand> Handle(MidiMessage m)
    {
        if (m.Kind is not { } kind) return [];
        if (LearnTarget is { } learn)
        {
            // Lernen: Taste beim Drücken, Regler bei jeder Bewegung übernehmen
            if (kind == MidiKind.Note && !m.IsNoteOn) return [];
            var b = new MidiBinding { Device = m.Device, Kind = kind, Channel = m.Channel, Number = m.Data1, Target = learn };
            _settings.Bindings.RemoveAll(x => x.Device == b.Device && x.Kind == b.Kind && x.Channel == b.Channel && x.Number == b.Number);
            _settings.Bindings.Add(b);
            LearnTarget = null;
            Learned?.Invoke(b);
            return [];
        }
        if (!_settings.Enabled) return [];
        var list = new List<MidiCommand>();
        foreach (var b in _settings.Bindings)
        {
            if (b.Kind != kind || b.Channel != m.Channel || b.Number != m.Data1) continue;
            if (b.Device.Length > 0 && !string.Equals(b.Device, m.Device, StringComparison.OrdinalIgnoreCase)) continue;
            if (kind == MidiKind.Note)
            {
                list.Add(new MidiCommand(b.Target, m.IsNoteOn ? MidiPhase.Press : MidiPhase.Release, m.IsNoteOn ? 1 : 0));
                continue;
            }
            var v = m.Data2 / 127.0;
            if (IsContinuous(b.Target))
            {
                if (_settings.Pickup && CurrentValue?.Invoke(b.Target) is { } cur)
                {
                    var st = _pickup.TryGetValue(b.Id, out var s) ? s : (Caught: false, Last: double.NaN);
                    // übernehmen, sobald der Regler den GAS-Wert trifft oder überquert
                    var crossed = !double.IsNaN(st.Last) && (st.Last - cur) * (v - cur) <= 0;
                    if (!st.Caught && (Math.Abs(v - cur) <= 0.04 || crossed)) st.Caught = true;
                    _pickup[b.Id] = (st.Caught, v);
                    if (!st.Caught) continue;
                }
                list.Add(new MidiCommand(b.Target, MidiPhase.Value, v));
            }
            else
            {
                // Regler/Taster als CC auf einem Schaltziel: ab Mitte gedrückt, darunter losgelassen
                list.Add(new MidiCommand(b.Target, m.Data2 >= 64 ? MidiPhase.Press : MidiPhase.Release, m.Data2 >= 64 ? 1 : 0));
            }
        }
        return list;
    }

    /// <summary>Wert wurde in GAS geändert (Maus, Profil): Pickup neu scharf machen, damit der Regler nicht springt.</summary>
    public void ResetPickup(string target)
    {
        foreach (var b in _settings.Bindings.Where(b => b.Target == target)) _pickup.Remove(b.Id);
    }

    /// <summary>
    /// Rückmeldung für ein Ziel: Schaltziele als Note/CC 127 bzw. 0 (LED), Regler als CC-Wert (Motorfader).
    /// Liefert nur Änderungen gegenüber dem zuletzt Gesendeten. device: Name des Ausgangs je Binding.
    /// </summary>
    public IReadOnlyList<MidiOut> Feedback(string target, double value, Func<MidiBinding, string?> outputFor)
    {
        var list = new List<MidiOut>();
        foreach (var b in _settings.Bindings)
        {
            if (b.Target != target || outputFor(b) is not { Length: > 0 } dev) continue;
            var v = IsContinuous(target) ? (byte)Math.Clamp(Math.Round(value * 127), 0, 127) : (byte)(value > 0.5 ? 127 : 0);
            var status = (byte)((b.Kind == MidiKind.Note ? 0x90 : 0xB0) | (b.Channel - 1));
            var packed = status | ((uint)b.Number << 8) | ((uint)v << 16);
            var key = (dev, b.Channel, b.Kind, b.Number);
            if (_sent.TryGetValue(key, out var last) && last == packed) continue;
            _sent[key] = packed;
            list.Add(new MidiOut(dev, packed));
        }
        return list;
    }

    /// <summary>Alle Rückmeldungen beim nächsten Abgleich neu senden (Gerät neu verbunden).</summary>
    public void ForgetSent() => _sent.Clear();

    public static string Describe(uint packed) => ((packed & 0xF0) == 0x90 ? "Note " : "CC ") + ((packed >> 8) & 0x7F).ToString(CultureInfo.InvariantCulture);
}
