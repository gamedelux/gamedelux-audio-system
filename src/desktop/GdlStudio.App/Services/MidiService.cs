using System.Runtime.InteropServices;
using GdlStudio.Core.Midi;
using Microsoft.UI.Dispatching;

namespace GdlStudio.App.Services;

/// <summary>
/// MIDI über die Windows-Multimedia-Schnittstelle (winmm): öffnet die Eingänge, meldet Nachrichten auf dem
/// UI-Thread und sendet Rückmeldungen (LEDs, Motorfader) an Ausgänge. Geräte können während des Betriebs
/// kommen und gehen – <see cref="Rescan"/> gleicht ab.
/// </summary>
internal sealed class MidiService : IDisposable
{
    private const int MimData = 0x3C3, CallbackFunction = 0x30000, MaxPname = 32;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MidiInCaps
    {
        public ushort Mid, Pid;
        public uint DriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = MaxPname)] public string Name;
        public uint Support;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MidiOutCaps
    {
        public ushort Mid, Pid;
        public uint DriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = MaxPname)] public string Name;
        public ushort Technology, Voices, Notes, ChannelMask;
        public uint Support;
    }

    private delegate void MidiInProc(nint handle, uint msg, nint instance, nint param1, nint param2);

    [DllImport("winmm.dll")] private static extern uint midiInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern uint midiInGetDevCapsW(nuint id, out MidiInCaps caps, uint size);
    [DllImport("winmm.dll")] private static extern uint midiInOpen(out nint handle, uint id, MidiInProc proc, nint instance, uint flags);
    [DllImport("winmm.dll")] private static extern uint midiInStart(nint handle);
    [DllImport("winmm.dll")] private static extern uint midiInStop(nint handle);
    [DllImport("winmm.dll")] private static extern uint midiInClose(nint handle);
    [DllImport("winmm.dll")] private static extern uint midiOutGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern uint midiOutGetDevCapsW(nuint id, out MidiOutCaps caps, uint size);
    [DllImport("winmm.dll")] private static extern uint midiOutOpen(out nint handle, uint id, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")] private static extern uint midiOutShortMsg(nint handle, uint msg);
    [DllImport("winmm.dll")] private static extern uint midiOutClose(nint handle);

    private readonly DispatcherQueue _ui;
    private readonly MidiInProc _proc;  // Feld hält den Delegaten am Leben
    private readonly object _lock = new();
    private readonly Dictionary<string, nint> _inputs = new(StringComparer.OrdinalIgnoreCase);
    // ohne Sperre lesbar: der winmm-Rückruf darf nie auf _lock warten (midiInClose wartet auf ihn → Verklemmung)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, string> _inputNames = new();
    private readonly Dictionary<string, nint> _outputs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Eingehende Nachricht (UI-Thread).</summary>
    public event Action<MidiMessage>? Received;

    public MidiService(DispatcherQueue ui)
    {
        _ui = ui;
        _proc = OnMidi;
    }

    public static IReadOnlyList<string> InputNames()
    {
        var list = new List<string>();
        try
        {
            var n = midiInGetNumDevs();
            for (uint i = 0; i < n; i++)
                if (midiInGetDevCapsW(i, out var c, (uint)Marshal.SizeOf<MidiInCaps>()) == 0) list.Add(c.Name);
        }
        catch (DllNotFoundException) { }
        return list;
    }

    public static IReadOnlyList<string> OutputNames()
    {
        var list = new List<string>();
        try
        {
            var n = midiOutGetNumDevs();
            for (uint i = 0; i < n; i++)
                if (midiOutGetDevCapsW(i, out var c, (uint)Marshal.SizeOf<MidiOutCaps>()) == 0 && c.Name != "Microsoft GS Wavetable Synth") list.Add(c.Name);
        }
        catch (DllNotFoundException) { }
        return list;
    }

    public IReadOnlyCollection<string> OpenInputs { get { lock (_lock) return [.. _inputs.Keys]; } }

    /// <summary>Öffnet alle gewünschten Eingänge (und schließt nicht mehr vorhandene). Liefert Fehlertexte.</summary>
    public IReadOnlyList<string> Rescan(MidiSettings settings)
    {
        var errors = new List<string>();
        lock (_lock)
        {
            var wanted = settings.Enabled ? InputNames().Where(n => !settings.DisabledInputs.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList() : [];
            foreach (var name in _inputs.Keys.Where(k => !wanted.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList()) CloseInput(name);
            var all = InputNames();
            for (int i = 0; i < all.Count; i++)
            {
                var name = all[i];
                if (!wanted.Contains(name, StringComparer.OrdinalIgnoreCase) || _inputs.ContainsKey(name)) continue;
                var r = midiInOpen(out var h, (uint)i, _proc, 0, CallbackFunction);
                if (r != 0) { errors.Add($"{name}: wird von einem anderen Programm benutzt (Fehler {r})"); continue; }
                midiInStart(h);
                _inputs[name] = h;
                _inputNames[h] = name;
                AppLog.Write("MIDI: Eingang geöffnet: " + name);
            }
            // Ausgänge, die nicht mehr existieren, schließen
            var outs = OutputNames();
            foreach (var name in _outputs.Keys.Where(k => !outs.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList())
            {
                midiOutClose(_outputs[name]);
                _outputs.Remove(name);
            }
        }
        return errors;
    }

    private void CloseInput(string name)
    {
        if (!_inputs.Remove(name, out var h)) return;
        _inputNames.TryRemove(h, out _);
        midiInStop(h);
        midiInClose(h);
        AppLog.Write("MIDI: Eingang geschlossen: " + name);
    }

    private void OnMidi(nint handle, uint msg, nint instance, nint param1, nint param2)
    {
        if (msg != MimData) return;
        if (!_inputNames.TryGetValue(handle, out var name)) return;
        var m = MidiMessage.FromPacked(name, (uint)param1);
        if (m.Kind is null) return;  // Clock, SysEx-Status, Active Sensing usw. ignorieren
        _ui.TryEnqueue(() => Received?.Invoke(m));
    }

    /// <summary>Sendet an den Ausgang mit diesem Namen (öffnet ihn beim ersten Mal).</summary>
    public bool Send(string device, uint packed)
    {
        lock (_lock)
        {
            if (!_outputs.TryGetValue(device, out var h))
            {
                var n = midiOutGetNumDevs();
                for (uint i = 0; i < n; i++)
                    if (midiOutGetDevCapsW(i, out var c, (uint)Marshal.SizeOf<MidiOutCaps>()) == 0 && string.Equals(c.Name, device, StringComparison.OrdinalIgnoreCase))
                    {
                        if (midiOutOpen(out h, i, 0, 0, 0) != 0) return false;
                        _outputs[device] = h;
                        break;
                    }
                if (!_outputs.ContainsKey(device)) return false;
            }
            return midiOutShortMsg(_outputs[device], packed) == 0;
        }
    }

    /// <summary>Ausgang zu einem Eingang: gleicher Name, bei Windows oft mit anderem Zusatz ("MIDIIN2 (X)" ↔ "MIDIOUT2 (X)").</summary>
    public static string? MatchingOutput(string input)
    {
        var outs = OutputNames();
        var exact = outs.FirstOrDefault(o => string.Equals(o, input, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        var core = input.Replace("MIDIIN", "MIDIOUT", StringComparison.OrdinalIgnoreCase);
        return outs.FirstOrDefault(o => string.Equals(o, core, StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var name in _inputs.Keys.ToList()) CloseInput(name);
            foreach (var h in _outputs.Values) midiOutClose(h);
            _outputs.Clear();
        }
    }
}
