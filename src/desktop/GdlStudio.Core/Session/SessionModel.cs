using GdlStudio.Core.Audio;

namespace GdlStudio.Core.Session;

public enum StripKind { Input, Subgroup, Aux, Fx, Vca, Master }

public enum Tap { PreDsp, PreFader, PostFader }

/// <summary>Solo-Abhören auf dem Monitor: AFL = nach dem Fader (so laut wie im Mix), PFL = vor dem Fader (Fader egal).</summary>
public enum SoloMode { Afl, Pfl }

public sealed class DynamicsSettings
{
    public bool GateEnabled { get; set; }
    public double GateThresholdDb { get; set; } = -50;
    /// <summary>Absenkung bei geschlossenem Gate (dB, positiv).</summary>
    public double GateRangeDb { get; set; } = 60;
    public double GateAttackMs { get; set; } = 1;
    public double GateHoldMs { get; set; } = 60;
    public double GateReleaseMs { get; set; } = 150;
    public bool CompressorEnabled { get; set; }
    public double ThresholdDb { get; set; } = -18;
    public double Ratio { get; set; } = 3;
    public double KneeDb { get; set; } = 6;
    public double AttackMs { get; set; } = 10;
    public double ReleaseMs { get; set; } = 120;
    public double MakeupDb { get; set; }
    public bool LimiterEnabled { get; set; }
    /// <summary>Limiter-Schwelle (dB): Spitzen darüber werden sofort begrenzt (wie „Lim“ am Meter).</summary>
    public double LimiterCeilingDb { get; set; } = -1;
    public double LimiterReleaseMs { get; set; } = 60;

    /// <summary>Ducking: dieser Kanal wird leiser, solange die Quelle (z. B. Mic 1) über der Schwelle liegt.</summary>
    public bool DuckEnabled { get; set; }
    public Guid? DuckSource { get; set; }
    public double DuckThresholdDb { get; set; } = -35;
    public double DuckAmountDb { get; set; } = -12;
    /// <summary>Dauer der Blende nach unten (ms) – wie schnell die Absenkung greift.</summary>
    public double DuckAttackMs { get; set; } = 30;
    /// <summary>Dauer der Blende zurück (ms) – wie langsam es wieder lauter wird.</summary>
    public double DuckReleaseMs { get; set; } = 500;
    /// <summary>So lange bleibt es nach dem letzten Wort noch unten (ms), gegen Pumpen in Sprechpausen.</summary>
    public double DuckHoldMs { get; set; } = 300;

    /// <summary>Stimmenverzerrer: Tonhöhe → Roboter → Funk → Verzerrung, Mischung trocken/Effekt.</summary>
    public bool VoxEnabled { get; set; }
    public double VoxPitch { get; set; }
    public double VoxRobotHz { get; set; }
    public double VoxRobotMix { get; set; } = 1;
    public bool VoxRadio { get; set; }
    public double VoxDrive { get; set; }
    public double VoxMix { get; set; } = 1;

    public DynamicsSettings Clone() => (DynamicsSettings)MemberwiseClone();

    public void CopyFrom(DynamicsSettings o)
    {
        foreach (var prop in typeof(DynamicsSettings).GetProperties())
            if (prop.CanWrite) prop.SetValue(this, prop.GetValue(o));
    }

    /// <summary>Standardwerte eines Bereichs (Doppelklick im Editor); der An/Aus-Zustand bleibt.</summary>
    public void ResetGate() { var d = new DynamicsSettings(); GateThresholdDb = d.GateThresholdDb; GateRangeDb = d.GateRangeDb; GateAttackMs = d.GateAttackMs; GateHoldMs = d.GateHoldMs; GateReleaseMs = d.GateReleaseMs; }
    public void ResetCompressor() { var d = new DynamicsSettings(); ThresholdDb = d.ThresholdDb; Ratio = d.Ratio; KneeDb = d.KneeDb; AttackMs = d.AttackMs; ReleaseMs = d.ReleaseMs; MakeupDb = d.MakeupDb; }
    public void ResetLimiter() { var d = new DynamicsSettings(); LimiterCeilingDb = d.LimiterCeilingDb; LimiterReleaseMs = d.LimiterReleaseMs; }
    public void ResetDuck() { var d = new DynamicsSettings(); DuckThresholdDb = d.DuckThresholdDb; DuckAmountDb = d.DuckAmountDb; DuckAttackMs = d.DuckAttackMs; DuckReleaseMs = d.DuckReleaseMs; DuckHoldMs = d.DuckHoldMs; }
    public void ResetVox() => ApplyVoxPreset(VoxPresets.All[0]);

    public void ApplyDuckTempo(DuckTempo t) { DuckAttackMs = t.AttackMs; DuckHoldMs = t.HoldMs; DuckReleaseMs = t.ReleaseMs; }

    public void ApplyVoxPreset(VoxPreset p)
    {
        VoxPitch = p.Pitch; VoxRobotHz = p.RobotHz; VoxRobotMix = p.RobotMix; VoxRadio = p.Radio; VoxDrive = p.Drive; VoxMix = 1;
    }

    /// <summary>Name der passenden Tempo-Stufe oder „Eigen“.</summary>
    public string DuckTempoName => DuckTempo.All.FirstOrDefault(t => t.Matches(this))?.Name ?? "Eigen";
    public string VoxPresetName => VoxPresets.All.FirstOrDefault(p => p.Matches(this))?.Name ?? "Eigen";
}

/// <summary>Tempo-Stufen fürs Ducking: wie hart/schnell es greift und wie weich es zurückblendet.</summary>
public sealed record DuckTempo(string Name, double AttackMs, double HoldMs, double ReleaseMs)
{
    public static readonly DuckTempo[] All =
    [
        new("Hart", 5, 100, 150),
        new("Mittel", 30, 300, 500),
        new("Weich", 150, 500, 1200),
        new("Sehr weich", 400, 800, 2500),
    ];
    public bool Matches(DynamicsSettings d) => Math.Abs(d.DuckAttackMs - AttackMs) < 0.5 && Math.Abs(d.DuckHoldMs - HoldMs) < 0.5 && Math.Abs(d.DuckReleaseMs - ReleaseMs) < 0.5;
    public DuckTempo Next => All[(Array.IndexOf(All, this) + 1) % All.Length];
    public static DuckTempo NextAfter(DynamicsSettings d) => All.FirstOrDefault(t => t.Matches(d))?.Next ?? All[0];
}

/// <summary>Voreinstellungen des Stimmenverzerrers.</summary>
public sealed record VoxPreset(string Name, double Pitch, double RobotHz, double RobotMix, bool Radio, double Drive)
{
    public bool Matches(DynamicsSettings d) =>
        Math.Abs(d.VoxPitch - Pitch) < 0.01 && Math.Abs(d.VoxRobotHz - RobotHz) < 0.01 && (RobotHz == 0 || Math.Abs(d.VoxRobotMix - RobotMix) < 0.01)
        && d.VoxRadio == Radio && Math.Abs(d.VoxDrive - Drive) < 0.01;
}

public static class VoxPresets
{
    public static readonly VoxPreset[] All =
    [
        new("Normal", 0, 0, 1, false, 0),
        new("Tief", -5, 0, 1, false, 0),
        new("Monster", -10, 0, 1, false, 0.35),
        new("Hoch", 6, 0, 1, false, 0),
        new("Roboter", 0, 60, 1, false, 0.15),
        new("Alien", 4, 30, 0.6, false, 0),
        new("Funk", 0, 0, 1, true, 0.4),
    ];
    /// <summary>Nächster Effekt beim Durchschalten („Normal“ wird übersprungen, nach dem letzten kommt wieder der erste).</summary>
    public static VoxPreset NextAfter(DynamicsSettings d)
    {
        var i = Array.FindIndex(All, p => p.Matches(d));
        return i < 1 || i >= All.Length - 1 ? All[1] : All[i + 1];
    }
}

/// <summary>Abgriff des Sidetones (eigene Stimme hören, Masterplan Kap. 4.1).</summary>
public enum SidetoneTap { Clean, Processed, FollowFader }

/// <summary>Eigene Stimme hören: privater Pfad Mikrofon → Monitor, nie in öffentliche Mixe.</summary>
public sealed class SidetoneSettings
{
    public bool Enabled { get; set; }
    public double GainDb { get; set; } = -6;  // deutlich hörbar, aber leiser als das Mikrofon selbst
    /// <summary>Standard: folgt dem Kanalfader – Fader und Mute des Mics wirken auch aufs Mithören.</summary>
    public SidetoneTap Tap { get; set; } = SidetoneTap.FollowFader;
    /// <summary>Auch in "Stream Preview" einblenden (Vorschau ist dann nicht mehr exakt).</summary>
    public bool InStreamPreview { get; set; }
}

/// <summary>Was der Monitor-Ausgang wiedergibt (Masterplan Kap. 3.1).</summary>
public enum MonitorSource { Personal, StreamPreview }

/// <summary>Kanalzug, Bus, VCA oder Master. Entspricht NodeDesc/VcaDesc der Engine.</summary>
/// <summary>Ein VST3-Effekt im Kanalzug (nach dem eingebauten DSP, vor dem Fader). State: Base64 vom Host.</summary>
public sealed record PluginInsert
{
    public string Slot { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public string Uid { get; init; } = "";
    public bool Bypass { get; init; }
    public string State { get; init; } = "";
}

public sealed class StripModel
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required StripKind Kind { get; init; }
    public required string Name { get; set; }
    /// <summary>Technische Rolle (GasRoles), unabhängig vom Namen. Leer = benutzerdefiniert.</summary>
    public string Role { get; set; } = "";
    public string ColorHex { get; set; } = "#4A90FF";
    public string Icon { get; set; } = "";  // Segoe Fluent Icons Glyph
    public bool Stereo { get; set; } = true;
    public string Source { get; set; } = "";
    public string Output { get; set; } = "";
    /// <summary>Gerätebindung eines Eingangs im Host, z. B. "capture:default". Leer = Stille.</summary>
    public string InputBinding { get; set; } = "";
    /// <summary>Gerätebindung eines Busses im Host, z. B. "render:default". Leer = kein Ausgang.</summary>
    public string OutputBinding { get; set; } = "";
    public double TrimDb { get; set; }
    public double FaderDb { get; set; }
    public double Pan { get; set; }
    /// <summary>Stereobreite (M/S) 0..2, 1 = neutral (XY-Pad Y im Stereo-Modus).</summary>
    public double Width { get; set; } = 1;
    /// <summary>Klang -1..+1 (warm..hell), XY-Pad Y bei Mono-Kanälen; wirkt in der Engine (Tilt ±6 dB).</summary>
    public double Tone { get; set; }
    public bool Mute { get; set; }
    public bool Solo { get; set; }
    public bool SoloSafe { get; set; }
    public bool RecordArm { get; set; }
    public bool Polarity { get; set; }
    public bool Hidden { get; set; }
    public bool Locked { get; set; }
    public List<Guid> VcaMembers { get; } = [];  // nur Kind == Vca
    public List<EqBand> Eq { get; set; } = [.. EqMath.DefaultBands()];
    public bool EqEnabled { get; set; }
    public DynamicsSettings Dynamics { get; } = new();
    public SidetoneSettings Sidetone { get; } = new();
    /// <summary>VST3-Effekte in Reihenfolge.</summary>
    public List<PluginInsert> Inserts { get; } = [];

    /// <summary>Trägt dieser Strip Audio (VCA ist reine Steuerung)?</summary>
    public bool CarriesAudio => Kind != StripKind.Vca;
}

public sealed class RouteModel
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid Source { get; init; }
    public required Guid Target { get; init; }
    public Tap Tap { get; set; } = Tap.PostFader;
    public double GainDb { get; set; }
    public double Pan { get; set; }
    public bool Enabled { get; set; } = true;
}

/// <summary>Eigener Reiter im Mischpult: zeigt die gewählten Kanäle in eigener Reihenfolge. Ändert kein Audio.</summary>
public sealed class MixerTabModel
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Name { get; set; }
    public List<Guid> Strips { get; } = [];
}

/// <summary>
/// Komplette Mischpult-Einrichtung = Profil: Kanäle (Reihenfolge = Anzeige), Routing, Pegel,
/// eigene Reiter. Wird automatisch gespeichert und beim Start geladen.
/// </summary>
public sealed class SessionModel
{
    public const int SchemaVersion = 5;
    public string ProfileName { get; set; } = "Standard";
    /// <summary>MAIN spielt deinen eigenen Mix (MON am MAIN-Zug).</summary>
    public bool MainHearsPersonal { get; set; } = true;
    /// <summary>MAIN spielt zusätzlich bzw. stattdessen den Stream-Mix (STR am MAIN-Zug). Unabhängig von MON.</summary>
    public bool MainHearsStream { get; set; }
    /// <summary>Kurzform: Personal = nur eigener Mix, StreamPreview = nur Stream-Mix.</summary>
    public MonitorSource MonitorSource
    {
        get => MainHearsStream && !MainHearsPersonal ? MonitorSource.StreamPreview : MonitorSource.Personal;
        set { MainHearsPersonal = value == MonitorSource.Personal; MainHearsStream = value == MonitorSource.StreamPreview; }
    }
    // --- Live-Zustand (nicht gespeichert) ---------------------------------------------
    /// <summary>Räuspern: Mikrofone sind für Stream, VOD, Aufnahme und OBS stumm; Mithören bleibt.</summary>
    public bool CoughActive { get; set; }
    /// <summary>Piep-Taste: wie Räuspern, dazu ein Piepton an Stelle der Stimme.</summary>
    public bool BleepActive { get; set; }
    /// <summary>Räuspern/Piep gelten auch für Voice (Chat Mic, und Discord über die Windows-Stummschaltung).</summary>
    public bool CoughMutesVoice { get; set; }

    /// <summary>Solo hört nach (AFL) oder vor dem Fader (PFL). Wirkt nur auf den Monitor.</summary>
    public SoloMode SoloMode { get; set; } = SoloMode.Afl;

    /// <summary>Panic aktiv: Ziele bleiben stumm, bis ausdrücklich entsperrt wird (auch nach Neustart).</summary>
    public bool PanicActive { get; set; }
    /// <summary>Panic-Ziele (Kanal-IDs). Leer = Standard: alle öffentlichen Ausgänge.</summary>
    public List<Guid> PanicTargets { get; } = [];
    public List<StripModel> Strips { get; } = [];
    public List<RouteModel> Routes { get; } = [];
    public List<MixerTabModel> Tabs { get; } = [];

    public StripModel? Find(Guid id) => Strips.FirstOrDefault(s => s.Id == id);
    public StripModel? FindRole(string role) => role.Length == 0 ? null : Strips.FirstOrDefault(s => s.Role == role);

    /// <summary>Wirksame Panic-Ziele: eigene Auswahl oder alle öffentlichen Ausgänge.</summary>
    public IEnumerable<StripModel> EffectivePanicTargets() =>
        PanicTargets.Count > 0
            ? PanicTargets.Select(Find).OfType<StripModel>()
            : Strips.Where(s => s.Kind == StripKind.Master && GasRoles.IsPublicOutput(s.Role));
    public StripModel Get(string name) => Strips.First(s => s.Name == name);
    public IEnumerable<StripModel> OfKind(StripKind kind) => Strips.Where(s => s.Kind == kind);
    public IEnumerable<RouteModel> RoutesFrom(Guid id) => Routes.Where(r => r.Source == id);
    public IEnumerable<RouteModel> RoutesTo(Guid id) => Routes.Where(r => r.Target == id);
    public RouteModel? FindRoute(Guid source, Guid target, Tap? tap = null) =>
        Routes.FirstOrDefault(r => r.Source == source && r.Target == target && (tap is null || r.Tap == tap));

    /// <summary>Was würde das Löschen eines Strips entfernen? (Vorschau für Bestätigungsdialog)</summary>
    public (IReadOnlyList<RouteModel> Routes, IReadOnlyList<StripModel> Vcas) PreviewRemove(Guid id) =>
        (Routes.Where(r => r.Source == id || r.Target == id).ToList(),
         Strips.Where(s => s.Kind == StripKind.Vca && s.VcaMembers.Contains(id)).ToList());

    public void Remove(Guid id)
    {
        Routes.RemoveAll(r => r.Source == id || r.Target == id);
        foreach (var vca in OfKind(StripKind.Vca)) vca.VcaMembers.Remove(id);
        foreach (var tab in Tabs) tab.Strips.Remove(id);
        PanicTargets.Remove(id);
        Strips.RemoveAll(s => s.Id == id);
    }
}
