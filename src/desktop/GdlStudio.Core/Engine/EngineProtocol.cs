using System.Text.Json;
using System.Text.Json.Nodes;
using GdlStudio.Core.Session;
using GdlStudio.Core.Audio;

namespace GdlStudio.Core.Engine;

/// <summary>
/// Nachrichtenaufbau für das Host-Protokoll (zeilenweises JSON, Version 1, docs/ipc-protokoll.md).
/// dB-Werte -∞ werden als null übertragen.
/// </summary>
public static class EngineProtocol
{
    public const int Version = 1;

    public static JsonObject Request(string cmd) => new() { ["v"] = Version, ["cmd"] = cmd };

    public static JsonNode? Db(double db) => double.IsNegativeInfinity(db) || double.IsNaN(db) ? null : JsonValue.Create(db);

    public static string Kind(StripKind k) => k switch
    {
        StripKind.Input => "input",
        StripKind.Subgroup => "subgroup",
        StripKind.Aux => "aux",
        StripKind.Fx => "fx",
        StripKind.Master => "master",
        _ => throw new ArgumentOutOfRangeException(nameof(k), "VCA ist kein Audioknoten"),
    };

    public static string TapName(Tap t) => t switch
    {
        Tap.PreDsp => "pre-dsp",
        Tap.PreFader => "pre-fader",
        _ => "post-fader",
    };

    /// <summary>
    /// Vollständiger Graph für den Host. VCAs gehen als Steuergruppen mit. Zusätzlich werden die
    /// Sicherheits- und Abhörfunktionen in den Graph übersetzt (das Profil selbst bleibt unverändert):
    ///  - Panic: Zielausgänge stumm nach der Summierung (eigener Latch, unabhängig vom Benutzer-Mute).
    ///  - Monitor "Stream Preview": Monitor bekommt statt seines eigenen Mixes den fertigen Stream-Bus.
    ///  - Sidetone: privater Pfad Mikrofon → Monitor, nie in andere Busse.
    /// </summary>
    public static JsonObject ApplyGraph(SessionModel s)
    {
        var compiled = Compile(s);
        var nodes = new JsonArray();
        var vcas = new JsonArray();
        foreach (var st in s.Strips)
        {
            if (st.Kind == StripKind.Vca)
            {
                var members = new JsonArray();
                foreach (var m in st.VcaMembers) members.Add(m.ToString());
                vcas.Add(new JsonObject
                {
                    ["id"] = st.Id.ToString(), ["name"] = st.Name, ["gainDb"] = Db(st.FaderDb),
                    ["mute"] = st.Mute, ["members"] = members,
                });
                continue;
            }
            var n = new JsonObject
            {
                ["id"] = st.Id.ToString(), ["kind"] = Kind(st.Kind), ["name"] = st.Name,
                ["channels"] = st.Stereo ? 2 : 1, ["trimDb"] = st.TrimDb, ["faderDb"] = Db(st.FaderDb),
                ["pan"] = st.Pan, ["width"] = st.Width, ["tone"] = st.Tone, ["mute"] = st.Mute || compiled.PanicMuted.Contains(st.Id), ["polarity"] = st.Polarity,
            };
            n["dsp"] = Dsp(st, s);
            if (st.Kind == StripKind.Input && st.InputBinding.Length > 0) n["input"] = st.InputBinding;
            if (st.Kind != StripKind.Input && st.OutputBinding.Length > 0) n["output"] = st.OutputBinding;
            nodes.Add(n);
        }
        // Tongenerator der Piep-Taste: immer im Graph (kein Umbau beim Drücken), Ton nur bei aktivem Piep.
        nodes.Add(new JsonObject
        {
            ["id"] = BleepNodeId.ToString(), ["kind"] = "subgroup", ["name"] = "Piep", ["channels"] = 2, ["faderDb"] = 0,
            ["dsp"] = new JsonObject { ["toneOn"] = s.BleepActive, ["toneHz"] = BleepHz, ["toneDb"] = BleepDb },
        });
        var routes = new JsonArray();
        foreach (var r in compiled.Routes)
        {
            var o = new JsonObject
            {
                ["id"] = r.Id.ToString(), ["source"] = r.Source.ToString(), ["target"] = r.Target.ToString(),
                ["tap"] = TapName(r.Tap), ["gainDb"] = Db(r.GainDb), ["pan"] = r.Pan, ["enabled"] = r.Enabled,
            };
            // Kanal-Limiter gilt auch nach dem Send-Pegel: ein lauter gezogener Send (Faderebene „dein Pegel“/
            // „Stream-Pegel“) kommt trotzdem nicht über die eingestellte Grenze.
            if (r.Tap == Tap.PostFader && s.Find(r.Source) is { Dynamics.LimiterEnabled: true } src)
                o["limitDb"] = Math.Clamp(src.Dynamics.LimiterCeilingDb, -60, 0);
            routes.Add(o);
        }
        var req = Request("applyGraph");
        req["nodes"] = nodes;
        req["routes"] = routes;
        req["vcas"] = vcas;
        return req;
    }

    /// <summary>Graph, wie er an die Engine geht (Routen nach Monitor-Modus/Sidetone, Panic-Mutes).</summary>
    public sealed record CompiledGraph(IReadOnlyList<RouteModel> Routes, IReadOnlySet<Guid> PanicMuted,
        IReadOnlyList<Guid> SidetoneConflicts);

    /// <summary>Feste ID des Piep-Tongenerators (unsichtbarer Knoten).</summary>
    public static readonly Guid BleepNodeId = DerivedId(Guid.Empty, Guid.Empty, "bleep");
    public const double BleepHz = 1000, BleepDb = -14;

    /// <summary>DSP-Block des Piep-Generators für setDsp.</summary>
    public static JsonObject BleepDsp(bool on) => new() { ["toneOn"] = on, ["toneHz"] = BleepHz, ["toneDb"] = BleepDb };

    public static CompiledGraph Compile(SessionModel s)
    {
        var routes = new List<RouteModel>();
        var monitor = s.FindRole(GasRoles.Monitor);
        var stream = s.FindRole(GasRoles.Stream);
        // MAIN: eigener Mix (MON) und Stream-Mix (STR) unabhängig zuschaltbar.
        var both = monitor is not null && stream is not null;
        var hearStream = both && s.MainHearsStream;
        var preview = hearStream && !s.MainHearsPersonal;   // nur Stream: eigener Mix ruht

        foreach (var r in s.Routes)
        {
            // Stream Preview: eigener Monitor-Mix ruht, er wird nicht summiert (keine Doppelsumme).
            if (preview && r.Target == monitor!.Id) continue;
            routes.Add(r);
        }
        if (both && !s.MainHearsPersonal && !hearStream)
            routes.RemoveAll(r => r.Target == monitor!.Id);  // beides aus: MAIN still
        if (preview)
            routes.Add(new RouteModel { Id = DerivedId(stream!.Id, monitor!.Id, "preview"), Source = stream.Id, Target = monitor.Id, Tap = Tap.PostFader });
        else if (hearStream)
        {
            // Eigener Mix + Stream zusammen: nicht zwei Busse summieren (alles Gemeinsame wäre doppelt so laut),
            // sondern nur die Quellen dazunehmen, die im Stream sind und auf MAIN noch fehlen – jede genau einmal.
            // Mikrofone mit Mithören bleiben außen vor (die eigene Stimme kommt schon über das Mithören).
            var sidetoneMics = s.Strips.Where(x => x.Kind == StripKind.Input && x.Sidetone.Enabled).Select(x => x.Id).ToList();
            bool HeardOnMain(Guid node) =>
                GraphRules.Reaches(s, node, monitor!.Id) || sidetoneMics.Any(m => m == node || GraphRules.Reaches(s, m, node));
            bool UpstreamOnMain(Guid node) =>
                s.Routes.Where(r => r.Enabled && r.Target == node).Any(r => GraphRules.Reaches(s, r.Source, monitor!.Id) || sidetoneMics.Contains(r.Source) || UpstreamOnMain(r.Source));
            foreach (var r in s.Routes.Where(r => r.Enabled && r.Target == stream!.Id).ToList())
            {
                if (HeardOnMain(r.Source) || UpstreamOnMain(r.Source)) continue;
                routes.Add(new RouteModel { Id = DerivedId(r.Source, monitor!.Id, "streamfill"), Source = r.Source, Target = monitor!.Id, Tap = r.Tap, GainDb = r.GainDb, Pan = r.Pan });
            }
        }

        // Räuspern / Piep: Mikrofone gehen nicht mehr in Stream, VOD, Aufnahme, OBS … – nur MAIN (und Mithören) bleibt.
        // Gleiche Routen-IDs mit −∞ dB: die Engine blendet weich aus und wieder ein, ohne Graphumbau-Knacken.
        if (s.CoughActive || s.BleepActive)
        {
            var chat = s.FindRole(GasRoles.ChatMic);
            var bleepTargets = new HashSet<Guid>();
            foreach (var mic in s.Strips.Where(x => x.Kind == StripKind.Input && GasRoles.IsMic(x.Role)))
            {
                for (int i = 0; i < routes.Count; i++)
                {
                    var r = routes[i];
                    if (r.Source != mic.Id || !r.Enabled) continue;
                    if (monitor is not null && r.Target == monitor.Id) continue;
                    var voice = chat is not null && (r.Target == chat.Id || GraphRules.Reaches(s, r.Target, chat.Id));
                    if (voice && !s.CoughMutesVoice)
                    {
                        if (r.Target == chat!.Id) continue;  // direkt auf Voice: bleibt
                        // Über eine Gruppe auf Voice: Voice bekommt das Mic direkt, die Gruppe (Stream …) nicht mehr.
                        routes.Add(new RouteModel { Id = DerivedId(mic.Id, chat.Id, "coughvoice"), Source = mic.Id, Target = chat.Id, Tap = r.Tap, GainDb = r.GainDb });
                    }
                    routes[i] = new RouteModel { Id = r.Id, Source = r.Source, Target = r.Target, Tap = r.Tap, GainDb = double.NegativeInfinity, Pan = r.Pan };
                    bleepTargets.Add(r.Target);
                }
            }
            if (s.BleepActive)
                foreach (var t in bleepTargets)
                    if (s.CoughMutesVoice || chat is null || t != chat.Id)
                        routes.Add(new RouteModel { Id = DerivedId(BleepNodeId, t, "bleep"), Source = BleepNodeId, Target = t, Tap = Tap.PostFader });
        }

        var conflicts = new List<Guid>();
        if (monitor is not null)
        {
            foreach (var mic in s.Strips.Where(x => x.Kind == StripKind.Input && x.Sidetone.Enabled))
            {
                if (mic.Mute) continue;                                       // Mute wird respektiert
                if (!s.MainHearsPersonal && !mic.Sidetone.InStreamPreview) continue;  // eigener Mix aus: Vorschau bleibt exakt
                if (GraphRules.Reaches(s, mic.Id, monitor.Id))
                {
                    conflicts.Add(mic.Id);  // Mikrofon kommt schon (direkt oder über eine Gruppe) auf MAIN: nicht doppelt addieren
                    continue;
                }
                routes.Add(new RouteModel
                {
                    Id = DerivedId(mic.Id, monitor.Id, "sidetone"), Source = mic.Id, Target = monitor.Id,
                    Tap = mic.Sidetone.Tap switch
                    {
                        SidetoneTap.Clean => Tap.PreDsp,
                        SidetoneTap.FollowFader => Tap.PostFader,
                        _ => Tap.PreFader,
                    },
                    GainDb = mic.Sidetone.GainDb,
                });
            }
        }

        // Solo (nur Monitor): sobald ein Kanal auf Solo steht, hört der Monitor ausschließlich die Solo-Kanäle –
        // AFL nach deren Fader, PFL vor dem Fader. Stream, Recording, VOD usw. bleiben unverändert.
        var soloed = s.Strips.Where(x => x.Solo && x.CarriesAudio && x.Kind != StripKind.Master).ToList();
        if (monitor is not null && soloed.Count > 0)
        {
            routes.RemoveAll(r => r.Target == monitor.Id);
            foreach (var x in soloed)
                routes.Add(new RouteModel { Id = DerivedId(x.Id, monitor.Id, "solo"), Source = x.Id, Target = monitor.Id,
                    Tap = s.SoloMode == SoloMode.Pfl ? Tap.PreFader : Tap.PostFader });
        }

        var panic = s.PanicActive ? s.EffectivePanicTargets().Where(x => x.CarriesAudio).Select(x => x.Id).ToHashSet() : [];
        return new CompiledGraph(routes, panic, conflicts);
    }

    /// <summary>Stabile ID für erzeugte Routen, damit die Engine Parameter beim Neuaufbau übernimmt.</summary>
    public static Guid DerivedId(Guid a, Guid b, string purpose)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{a:N}|{b:N}|{purpose}"));
        return new Guid(bytes.AsSpan(0, 16));
    }

    private static string EqTypeName(EqBandType t) => t switch
    {
        EqBandType.LowShelf => "lowshelf", EqBandType.HighShelf => "highshelf",
        EqBandType.HighPass => "highpass", EqBandType.LowPass => "lowpass", _ => "bell",
    };

    /// <summary>startRecording: eine Spur je Kanal (Name = Kanalname), Abgriff vor oder nach dem Fader.</summary>
    public static JsonObject StartRecording(string folder, string session, bool postFader, IEnumerable<StripModel> tracks, string format = "wav32f")
    {
        var arr = new JsonArray();
        foreach (var t in tracks) arr.Add(new JsonObject { ["node"] = t.Id.ToString(), ["name"] = t.Name });
        var r = Request("startRecording");
        r["folder"] = folder;
        r["session"] = session;
        r["tap"] = postFader ? "post-fader" : "pre-fader";
        r["format"] = format;
        r["tracks"] = arr;
        return r;
    }

    /// <summary>Soundboard-Pad drücken: lädt bei Bedarf und spielt (Modus once/toggle/loop/hold).</summary>
    public static JsonObject SoundPress(GdlStudio.Core.Soundboard.SoundPad pad)
    {
        var r = Request("sbPress");
        r["pad"] = pad.Id.ToString();
        r["path"] = pad.Path;
        r["gainDb"] = pad.GainDb;
        r["mode"] = pad.Mode;
        r["exclusive"] = pad.Exclusive;
        return r;
    }

    /// <summary>Soundboard: sbLoad (vorladen), sbRelease, sbStop, sbUnload, sbGain, sbStopAll.</summary>
    public static JsonObject Sound(string cmd, Guid? pad = null, string? path = null, double? gainDb = null)
    {
        var r = Request(cmd);
        if (pad is { } p) r["pad"] = p.ToString();
        if (path is not null) r["path"] = path;
        if (gainDb is { } g) r["gainDb"] = g;
        return r;
    }

    /// <summary>VST3-Befehle: vstScan, vstAdd, vstRemove, vstBypass, vstMove, vstEditor, vstStates, vstClear, vstList.</summary>
    public static JsonObject Vst(string cmd, Guid? node = null, PluginInsert? insert = null)
    {
        var r = Request(cmd);
        if (node is { } n) r["node"] = n.ToString();
        if (insert is not null)
        {
            r["slot"] = insert.Slot;
            if (cmd == "vstAdd")
            {
                r["path"] = insert.Path;
                r["uid"] = insert.Uid;
                r["bypass"] = insert.Bypass;
                if (insert.State.Length > 0) r["state"] = insert.State;
            }
            if (cmd == "vstBypass") r["bypass"] = insert.Bypass;
        }
        return r;
    }

    /// <summary>Marker in der laufenden Aufnahme (leerer Name = „Marker N“).</summary>
    public static JsonObject AddMarker(string label = "")
    {
        var r = Request("addMarker");
        if (label.Length > 0) r["label"] = label;
        return r;
    }

    /// <summary>DSP-Block eines Kanals (Gate → EQ → Kompressor → Stimmenverzerrer → Ducking) für applyGraph und setDsp.</summary>
    public static JsonObject Dsp(StripModel st, SessionModel? session = null)
    {
        var d = st.Dynamics;
        var bands = new JsonArray();
        foreach (var b in st.Eq.Take(8))
            bands.Add(new JsonObject { ["t"] = EqTypeName(b.Type), ["f"] = b.FrequencyHz, ["g"] = b.GainDb, ["q"] = b.Q, ["on"] = b.Enabled });
        var duckSrc = d.DuckSource is { } src && src != st.Id && (session is null || session.Strips.Any(x => x.Id == src && x.CarriesAudio)) ? src : (Guid?)null;
        var o = new JsonObject
        {
            ["eqOn"] = st.EqEnabled, ["bands"] = bands,
            ["gateOn"] = d.GateEnabled, ["gateThr"] = d.GateThresholdDb, ["gateRange"] = d.GateRangeDb,
            ["gateAtt"] = d.GateAttackMs, ["gateHold"] = d.GateHoldMs, ["gateRel"] = d.GateReleaseMs,
            ["compOn"] = d.CompressorEnabled, ["compThr"] = d.ThresholdDb, ["compRatio"] = d.Ratio, ["compKnee"] = d.KneeDb,
            ["compAtt"] = d.AttackMs, ["compRel"] = d.ReleaseMs, ["compMakeup"] = d.MakeupDb,
            ["duckOn"] = d.DuckEnabled && duckSrc is not null, ["duckThr"] = d.DuckThresholdDb, ["duckAmt"] = d.DuckAmountDb,
            ["duckAtt"] = d.DuckAttackMs, ["duckRel"] = d.DuckReleaseMs, ["duckHold"] = d.DuckHoldMs,
            ["voxOn"] = d.VoxEnabled, ["voxPitch"] = d.VoxPitch, ["voxRobot"] = d.VoxRobotHz, ["voxRobotMix"] = d.VoxRobotMix,
            ["voxRadio"] = d.VoxRadio, ["voxDrive"] = d.VoxDrive, ["voxMix"] = d.VoxMix,
            ["limOn"] = d.LimiterEnabled, ["limThr"] = d.LimiterCeilingDb, ["limRel"] = d.LimiterReleaseMs,
        };
        if (duckSrc is { } ds) o["duckSrc"] = ds.ToString();
        return o;
    }

    public sealed record MeterFrame(ulong Seq, IReadOnlyDictionary<Guid, (double L, double R)> Peaks, string Audio = "running")
    {
        /// <summary>Absenkung durch Kompressor, Gate und Ducking in dB (≥ 0) je Kanal; fehlt = 0.</summary>
        public IReadOnlyDictionary<Guid, (double Comp, double Gate, double Duck, double Lim)> Reduction { get; init; } =
            new Dictionary<Guid, (double, double, double, double)>();
        /// <summary>Laufende Aufnahme in Sekunden; &lt; 0 = keine Aufnahme.</summary>
        public double RecordingSeconds { get; init; } = -1;
        /// <summary>Lautheit der Ausgänge in LUFS für dieses Meterfenster; fehlt = still.</summary>
        public IReadOnlyDictionary<Guid, double> Loudness { get; init; } = new Dictionary<Guid, double>();
        /// <summary>Dateien, die der Host gerade noch in MP3/AAC umwandelt.</summary>
        public int Converting { get; init; }
        /// <summary>Einmalige Meldung: Aufnahme nach Absturz gerettet (sonst null).</summary>
        public RecoveredRecording? Recovered { get; init; }
        /// <summary>Geschätzte Restlaufzeit der Aufnahme bis die Platte voll ist (Sekunden); &lt; 0 = unbekannt.</summary>
        public double RecordSecondsLeft { get; init; } = -1;
        /// <summary>Spielende Soundboard-Pads: Position und Länge in Sekunden.</summary>
        public IReadOnlyDictionary<Guid, (double Position, double Length)> Soundboard { get; init; } = new Dictionary<Guid, (double, double)>();
        /// <summary>Im Audio-Thread abgestürzte VST3-Plugins (Kanal, Slot) – schon abgeschaltet.</summary>
        public IReadOnlyList<(Guid Node, string Slot)> VstFaults { get; init; } = [];
        /// <summary>Einmalige Meldung: der Host hat die Aufnahme selbst beendet (z. B. Platte voll) – Ergebnis wie stopRecording.</summary>
        public JsonElement? RecordStopped { get; init; }
    }

    /// <summary>Vom Host nach einem Absturz gerettete Aufnahme.</summary>
    public sealed record RecoveredRecording(string Directory, int Files, double Seconds, string Error);

    /// <summary>Liest ein Meter-Ereignis; null, wenn die Zeile kein gültiges Meter-Ereignis ist.</summary>
    public static MeterFrame? ParseMeters(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (!root.TryGetProperty("event", out var ev) || ev.GetString() != "meters") return null;
        if (!root.TryGetProperty("m", out var m) || m.ValueKind != JsonValueKind.Array) return null;
        var peaks = new Dictionary<Guid, (double, double)>();
        var red = new Dictionary<Guid, (double, double, double, double)>();
        var loud = new Dictionary<Guid, double>();
        foreach (var e in m.EnumerateArray())
        {
            if (!e.TryGetProperty("n", out var n) || !Guid.TryParse(n.GetString(), out var id)) continue;
            var l = e.TryGetProperty("l", out var lv) && lv.ValueKind == JsonValueKind.Number ? lv.GetDouble() : 0;
            var r = e.TryGetProperty("r", out var rv) && rv.ValueKind == JsonValueKind.Number ? rv.GetDouble() : 0;
            peaks[id] = (l, r);
            double G(string k) => e.TryGetProperty(k, out var g) && g.ValueKind == JsonValueKind.Number ? g.GetDouble() : 0;
            var gc = G("gc"); var gg = G("gg"); var gd = G("gd"); var gl = G("gl");
            if (gc > 0 || gg > 0 || gd > 0 || gl > 0) red[id] = (gc, gg, gd, gl);
            if (e.TryGetProperty("k", out var kv) && kv.ValueKind == JsonValueKind.Number) loud[id] = kv.GetDouble();
        }
        var seq = root.TryGetProperty("seq", out var sq) && sq.ValueKind == JsonValueKind.Number ? sq.GetUInt64() : 0;
        var audio = root.TryGetProperty("audio", out var au) && au.ValueKind == JsonValueKind.String ? au.GetString() ?? "running" : "running";
        var rec = root.TryGetProperty("rec", out var rv2) && rv2.ValueKind == JsonValueKind.Number ? rv2.GetDouble() : -1;
        var conv = root.TryGetProperty("conv", out var cv) && cv.ValueKind == JsonValueKind.Number ? cv.GetInt32() : 0;
        RecoveredRecording? recovered = null;
        if (root.TryGetProperty("recovered", out var rc) && rc.ValueKind == JsonValueKind.Object)
        {
            string S(string k) => rc.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            double D(string k) => rc.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
            recovered = new RecoveredRecording(S("dir"), (int)D("files"), D("seconds"), S("error"));
        }
        var left = root.TryGetProperty("recLeft", out var lf) && lf.ValueKind == JsonValueKind.Number ? lf.GetDouble() : -1;
        var sb = new Dictionary<Guid, (double, double)>();
        if (root.TryGetProperty("sb", out var sbv) && sbv.ValueKind == JsonValueKind.Array)
            foreach (var e in sbv.EnumerateArray())
                if (e.TryGetProperty("p", out var pv) && Guid.TryParse(pv.GetString(), out var pid))
                    sb[pid] = (e.TryGetProperty("t", out var tv) && tv.ValueKind == JsonValueKind.Number ? tv.GetDouble() : 0,
                               e.TryGetProperty("d", out var dv) && dv.ValueKind == JsonValueKind.Number ? dv.GetDouble() : 0);
        var faults = new List<(Guid, string)>();
        if (root.TryGetProperty("vstFault", out var vf) && vf.ValueKind == JsonValueKind.Array)
            foreach (var e in vf.EnumerateArray())
                if (e.TryGetProperty("node", out var nv) && Guid.TryParse(nv.GetString(), out var nid) && e.TryGetProperty("slot", out var sv))
                    faults.Add((nid, sv.GetString() ?? ""));
        JsonElement? stopped = root.TryGetProperty("recStop", out var rs) && rs.ValueKind == JsonValueKind.Object ? rs.Clone() : null;
        return new MeterFrame(seq, peaks, audio)
        {
            Reduction = red, RecordingSeconds = rec, Loudness = loud, Converting = conv, Recovered = recovered,
            RecordSecondsLeft = left, RecordStopped = stopped, Soundboard = sb, VstFaults = faults,
        };
    }
}

public sealed record DeviceOption(string Id, string Name, bool IsDefault)
{
    public override string ToString() => Name;
}

/// <summary>Programm mit Audio-Session, das als Quelle abgegriffen werden kann.</summary>
public sealed record AppSource(string Exe, string Name, bool Active);

/// <summary>Auswahl für die Quelle eines Kanalzugs (Antwort auf listSources).</summary>
public sealed record SourceCatalog(IReadOnlyList<AppSource> Apps, IReadOnlyList<string> Capture, IReadOnlyList<string> Render)
{
    public static SourceCatalog Parse(JsonElement root)
    {
        var apps = new List<AppSource>();
        var capture = new List<string>();
        var render = new List<string>();
        if (root.TryGetProperty("sources", out var src) && src.ValueKind == JsonValueKind.Object)
        {
            if (src.TryGetProperty("apps", out var a) && a.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in a.EnumerateArray())
                {
                    var exe = e.TryGetProperty("exe", out var x) ? x.GetString() : null;
                    if (string.IsNullOrEmpty(exe)) continue;
                    var name = e.TryGetProperty("name", out var n) ? n.GetString() : null;
                    var active = e.TryGetProperty("active", out var ac) && ac.ValueKind == JsonValueKind.True;
                    apps.Add(new AppSource(exe, string.IsNullOrEmpty(name) ? exe : name, active));
                }
            }
            void Names(string key, List<string> list)
            {
                if (!src.TryGetProperty(key, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
                foreach (var e in arr.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } s) list.Add(s);
            }
            Names("capture", capture);
            Names("render", render);
        }
        return new SourceCatalog(apps, capture, render);
    }
}

/// <summary>Bindungen für Eingangsquellen, wie Host und Graph sie verstehen.</summary>
public static class InputBindings
{
    public const string MainMic = "capture:default";
    public const string None = "none";
    public static string App(string exe) => "app:" + exe;
    public static string Mic(string deviceName) => "mic:" + deviceName;
    public static string Loopback(string deviceName) => "loopback:" + StripDriverSuffix(deviceName);

    /// <summary>"GDL Game (GDL Audio Studio Virtual Audio)" → "GDL Game"; der Host findet beides.</summary>
    public static string StripDriverSuffix(string name)
    {
        var i = name.IndexOf(" (", StringComparison.Ordinal);
        return i > 0 && name.EndsWith(')') ? name[..i] : name;
    }
}

public static class OutputBindings
{
    public const string Default = "render:default";
    /// <summary>Frei gewähltes Wiedergabegerät; der Host öffnet es bei Bedarf.</summary>
    public static string Device(string deviceName) => "device:" + InputBindings.StripDriverSuffix(deviceName);
}

public static class DeviceListParser
{
    /// <summary>Liest die Antwort auf listDevices: {"devices":{"render":[...],"capture":[...]}}.</summary>
    public static (List<DeviceOption> Render, List<DeviceOption> Capture) Parse(JsonElement root)
    {
        List<DeviceOption> Read(string key)
        {
            var list = new List<DeviceOption>();
            if (!root.TryGetProperty("devices", out var d) || !d.TryGetProperty(key, out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
            foreach (var e in arr.EnumerateArray())
            {
                var id = e.TryGetProperty("id", out var i) ? i.GetString() : null;
                var name = e.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (string.IsNullOrEmpty(id)) continue;
                var def = e.TryGetProperty("default", out var df) && df.ValueKind == JsonValueKind.True;
                list.Add(new DeviceOption(id, string.IsNullOrEmpty(name) ? id : name, def));
            }
            return list;
        }
        return (Read("render"), Read("capture"));
    }
}
