using GdlStudio.Core.Session;
using GdlStudio.Core.Settings;
using GdlStudio.Core.ViewModels;

namespace GdlStudio.Core.Midi;

/// <summary>Ziele, die per MIDI steuerbar sind, mit Anzeigenamen (für die Lernliste).</summary>
public static class MidiTargets
{
    public const string Record = "record", StopSounds = "sbstop";

    public sealed record Target(string Id, string Group, string Title);

    public static IReadOnlyList<Target> All(MixerViewModel mixer, SoundboardViewModel? soundboard)
    {
        var list = new List<Target>();
        foreach (var s in mixer.AllStrips.Where(s => s.HasAudio || s.Kind == StripKind.Master))
        {
            list.Add(new($"fader:{s.Id:N}", s.Name, $"{s.Name} – Fader"));
            list.Add(new($"mute:{s.Id:N}", s.Name, $"{s.Name} – Mute"));
            if (s.Kind != StripKind.Master) list.Add(new($"solo:{s.Id:N}", s.Name, $"{s.Name} – Solo"));
            if (s.Kind == StripKind.Input) list.Add(new($"rec:{s.Id:N}", s.Name, $"{s.Name} – REC scharf"));
        }
        foreach (var a in HotkeyDefaults.Actions) list.Add(new($"action:{a.Id}", "Live", a.Name));
        list.Add(new(Record, "Aufnahme", "Aufnahme starten / stoppen"));
        if (soundboard is not null)
        {
            list.Add(new(StopSounds, "Soundboard", "Alle Sounds stoppen"));
            foreach (var p in soundboard.Pads.Where(p => !p.IsEmpty))
                list.Add(new($"pad:{p.Id:N}", "Soundboard", $"Pad {p.NumberText}: {p.Name}"));
        }
        return list;
    }

    public static string Title(string id, MixerViewModel mixer, SoundboardViewModel? soundboard) =>
        All(mixer, soundboard).FirstOrDefault(t => t.Id == id)?.Title ?? $"(nicht mehr vorhanden: {id})";

    /// <summary>Zerlegt "fader:&lt;id&gt;" in Art und Kanal-/Pad-ID.</summary>
    public static (string Kind, Guid Id, string Arg) Parse(string target)
    {
        var i = target.IndexOf(':');
        if (i < 0) return (target, Guid.Empty, "");
        var kind = target[..i];
        var rest = target[(i + 1)..];
        return (kind, Guid.TryParse(rest, out var g) ? g : Guid.Empty, rest);
    }
}
