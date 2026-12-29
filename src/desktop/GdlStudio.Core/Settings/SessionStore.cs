using System.Text.Json;
using System.Text.Json.Serialization;
using GdlStudio.Core.Audio;
using GdlStudio.Core.Session;

namespace GdlStudio.Core.Settings;

/// <summary>
/// Speichert und lädt die Mischpult-Sitzung (Kanäle, Routing, Pegel, VCA, EQ, Dynamics) als
/// versioniertes JSON. Ungültige oder beschädigte Dateien führen zur Standardsitzung, nie zu
/// einem halb geladenen Zustand.
/// </summary>
public static class SessionStore
{
    public const int CurrentSchema = SessionModel.SchemaVersion;
    public static string DefaultPath => Path.Combine(SettingsStore.DefaultDirectory, "session.json");

    public sealed class Dto
    {
        public int Schema { get; set; } = CurrentSchema;
        public string? ProfileName { get; set; }
        public MonitorSource MonitorSource { get; set; }
        public bool? MainPersonal { get; set; }
        public bool? MainStream { get; set; }
        public bool PanicActive { get; set; }
        public SoloMode SoloMode { get; set; }
        public List<Guid> PanicTargets { get; set; } = [];
        public List<StripDto> Strips { get; set; } = [];
        public List<RouteDto> Routes { get; set; } = [];
        public List<TabDto> Tabs { get; set; } = [];
    }

    public sealed class TabDto
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public List<Guid> Strips { get; set; } = [];
    }

    public sealed class StripDto
    {
        public Guid Id { get; set; }
        public StripKind Kind { get; set; }
        public string Name { get; set; } = "";
        public string Role { get; set; } = "";
        public string ColorHex { get; set; } = "#4A90FF";
        public string Icon { get; set; } = "";
        public bool Stereo { get; set; } = true;
        public string Source { get; set; } = "";
        public string Output { get; set; } = "";
        public string InputBinding { get; set; } = "";
        public string OutputBinding { get; set; } = "";
        public double TrimDb { get; set; }
        public double? FaderDb { get; set; }  // null = -∞
        public double Pan { get; set; }
        public double Width { get; set; } = 1;
        public double Tone { get; set; }
        public bool Mute { get; set; }
        public bool Polarity { get; set; }
        public bool Hidden { get; set; }
        public bool Locked { get; set; }
        public List<Guid> VcaMembers { get; set; } = [];
        public bool EqEnabled { get; set; }
        public List<EqBand> Eq { get; set; } = [];
        public DynamicsSettings? Dynamics { get; set; }
        public SidetoneSettings? Sidetone { get; set; }
        public List<PluginInsert>? Inserts { get; set; }
    }

    public sealed class RouteDto
    {
        public Guid Id { get; set; }
        public Guid Source { get; set; }
        public Guid Target { get; set; }
        public Tap Tap { get; set; }
        public double? GainDb { get; set; }
        public double Pan { get; set; }
        public bool Enabled { get; set; } = true;
    }

    private static double? Db(double v) => double.IsNegativeInfinity(v) ? null : v;
    private static double FromDb(double? v) => v is { } d && double.IsFinite(d) ? FaderScale.ClampDb(d) : double.NegativeInfinity;

    public static string Serialize(SessionModel s)
    {
        var dto = new Dto { ProfileName = s.ProfileName, MonitorSource = s.MonitorSource, MainPersonal = s.MainHearsPersonal, MainStream = s.MainHearsStream, PanicActive = s.PanicActive, SoloMode = s.SoloMode, PanicTargets = [.. s.PanicTargets] };
        foreach (var t in s.Tabs) dto.Tabs.Add(new TabDto { Id = t.Id, Name = t.Name, Strips = [.. t.Strips] });
        foreach (var x in s.Strips)
        {
            dto.Strips.Add(new StripDto
            {
                Id = x.Id, Kind = x.Kind, Name = x.Name, Role = x.Role, ColorHex = x.ColorHex, Icon = x.Icon, Stereo = x.Stereo,
                Source = x.Source, Output = x.Output, InputBinding = x.InputBinding, OutputBinding = x.OutputBinding,
                TrimDb = x.TrimDb, FaderDb = Db(x.FaderDb), Pan = x.Pan, Width = x.Width, Tone = x.Tone, Mute = x.Mute, Polarity = x.Polarity,
                Hidden = x.Hidden, Locked = x.Locked, VcaMembers = [.. x.VcaMembers], EqEnabled = x.EqEnabled,
                Eq = [.. x.Eq], Dynamics = x.Dynamics, Sidetone = x.Sidetone,
                Inserts = x.Inserts.Count > 0 ? [.. x.Inserts] : null,
            });
        }
        foreach (var r in s.Routes)
            dto.Routes.Add(new RouteDto { Id = r.Id, Source = r.Source, Target = r.Target, Tap = r.Tap, GainDb = Db(r.GainDb), Pan = r.Pan, Enabled = r.Enabled });
        return JsonSerializer.Serialize(dto, SessionJsonContext.Default.Dto);
    }

    /// <summary>
    /// Liest eine Sitzung (Schema 1 oder 2); null bei beschädigter Datei, unbekanntem Schema oder ungültigem
    /// Routing. Ältere Schemata werden unverändert gelesen – die Umstellung macht <see cref="GasMigration"/>.
    /// </summary>
    public static SessionModel? Deserialize(string json)
    {
        Dto? dto;
        try { dto = JsonSerializer.Deserialize(json, SessionJsonContext.Default.Dto); }
        catch (JsonException) { return null; }
        if (dto is null || dto.Schema < 1 || dto.Schema > CurrentSchema || dto.Strips.Count == 0) return null;

        var s = new SessionModel();
        if (!string.IsNullOrWhiteSpace(dto.ProfileName)) s.ProfileName = dto.ProfileName.Trim();
        s.MonitorSource = Enum.IsDefined(dto.MonitorSource) ? dto.MonitorSource : MonitorSource.Personal;
        if (dto.MainPersonal is { } mp) s.MainHearsPersonal = mp;
        if (dto.MainStream is { } ms) s.MainHearsStream = ms;
        s.PanicActive = dto.PanicActive;
        s.SoloMode = Enum.IsDefined(dto.SoloMode) ? dto.SoloMode : SoloMode.Afl;
        var ids = new HashSet<Guid>();
        foreach (var d in dto.Strips)
        {
            if (d.Id == Guid.Empty || !ids.Add(d.Id) || !Enum.IsDefined(d.Kind)) return null;
            var st = new StripModel
            {
                Id = d.Id, Kind = d.Kind, Name = string.IsNullOrWhiteSpace(d.Name) ? "Kanal" : d.Name, Role = d.Role ?? "", ColorHex = d.ColorHex,
                Icon = d.Icon, Stereo = d.Stereo, Source = d.Source, Output = d.Output, InputBinding = d.InputBinding,
                OutputBinding = d.OutputBinding, TrimDb = Math.Clamp(d.TrimDb, -24, 24), FaderDb = FromDb(d.FaderDb),
                Pan = Math.Clamp(d.Pan, -1, 1), Width = double.IsFinite(d.Width) ? Math.Clamp(d.Width, 0, 2) : 1, Tone = double.IsFinite(d.Tone) ? Math.Clamp(d.Tone, -1, 1) : 0, Mute = d.Mute, Polarity = d.Polarity, Hidden = d.Hidden, Locked = d.Locked,
                EqEnabled = d.EqEnabled,
            };
            if (d.Eq.Count is >= 1 and <= 8) st.Eq = [.. d.Eq];
            if (d.Dynamics is { } dyn)
            {
                st.Dynamics.CopyFrom(dyn);  // ältere Profile: fehlende Felder behalten Standardwerte
            }
            if (d.Inserts is { } ins)
                st.Inserts.AddRange(ins.Where(i => i is not null && i.Path.Length > 0 && i.Uid.Length > 0)
                                       .GroupBy(i => i.Slot).Select(g => g.First()).Take(16));
            if (d.Sidetone is { } side)
            {
                st.Sidetone.Enabled = side.Enabled;
                st.Sidetone.GainDb = double.IsFinite(side.GainDb) ? Math.Clamp(side.GainDb, -60, 6) : -20;
                st.Sidetone.Tap = Enum.IsDefined(side.Tap) ? side.Tap : SidetoneTap.FollowFader;
                // Bis Schema 3 hörte man sich vor dem Fader: der Mic-Fader änderte das Mithören nicht.
                if (dto.Schema < 4 && st.Sidetone.Tap == SidetoneTap.Processed) st.Sidetone.Tap = SidetoneTap.FollowFader;
                st.Sidetone.InStreamPreview = side.InStreamPreview;
            }
            // Schema 5: der Abhörausgang heißt MAIN (Rolle bleibt „monitor“); eigene Namen bleiben.
            if (dto.Schema < 5 && st.Role == GasRoles.Monitor && st.Name == "Monitor") st.Name = "MAIN";
            st.VcaMembers.AddRange(d.VcaMembers.Where(ids.Contains));
            s.Strips.Add(st);
        }
        // VCA-Mitglieder, die nach dem VCA definiert wurden, nachtragen.
        foreach (var (d, st) in dto.Strips.Zip(s.Strips))
        {
            foreach (var m in d.VcaMembers) if (!st.VcaMembers.Contains(m) && ids.Contains(m)) st.VcaMembers.Add(m);
        }
        foreach (var r in dto.Routes)
        {
            if (!ids.Contains(r.Source) || !ids.Contains(r.Target)) return null;
            s.Routes.Add(new RouteModel { Id = r.Id, Source = r.Source, Target = r.Target, Tap = r.Tap, GainDb = FromDb(r.GainDb), Pan = Math.Clamp(r.Pan, -1, 1), Enabled = r.Enabled });
        }
        foreach (var id in dto.PanicTargets) if (ids.Contains(id) && !s.PanicTargets.Contains(id)) s.PanicTargets.Add(id);
        // Reiter: unbekannte Kanäle und doppelte Einträge fallen still weg, der Reiter bleibt.
        var tabIds = new HashSet<Guid>();
        foreach (var t in dto.Tabs)
        {
            if (string.IsNullOrWhiteSpace(t.Name)) continue;
            var tab = new MixerTabModel { Id = t.Id == Guid.Empty || !tabIds.Add(t.Id) ? Guid.NewGuid() : t.Id, Name = t.Name.Trim() };
            foreach (var id in t.Strips) if (ids.Contains(id) && !tab.Strips.Contains(id)) tab.Strips.Add(id);
            s.Tabs.Add(tab);
        }
        return GraphRules.Validate(s).Any(i => i.Severity == RuleSeverity.Error) ? null : s;
    }

    public static SessionModel? Load(string path)
    {
        if (!File.Exists(path)) return null;
        string text;
        try { text = File.ReadAllText(path); }
        catch (IOException) { return null; }
        var s = Deserialize(text);
        if (s is null)
        {
            AtomicJsonFile.Quarantine(path);
            return null;
        }
        // Vor der ersten Migration eine unveränderte Sicherung anlegen (einmalig, wird nie überschrieben).
        if (SchemaOf(text) < CurrentSchema)
        {
            var backup = BackupPathFor(path, SchemaOf(text));
            try { if (!File.Exists(backup)) File.Copy(path, backup); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return s;
    }

    /// <summary>Pfad der Sicherung vor einer Migration, z. B. "session.schema1.backup.json".</summary>
    public static string BackupPathFor(string path, int schema) =>
        Path.Combine(Path.GetDirectoryName(path) ?? "", $"{Path.GetFileNameWithoutExtension(path)}.schema{schema}.backup.json");

    /// <summary>Schema-Version einer gespeicherten Sitzung (0 = unlesbar).</summary>
    public static int SchemaOf(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("Schema", out var v) && v.TryGetInt32(out var n) ? n : 0;
        }
        catch (JsonException) { return 0; }
    }

    public static void Save(string path, SessionModel s) => AtomicJsonFile.Write(path, Serialize(s));
}

[JsonSerializable(typeof(SessionStore.Dto))]
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
internal sealed partial class SessionJsonContext : JsonSerializerContext;
