using System.Text.Json;
using System.Text.Json.Nodes;
using GdlStudio.Core.Engine;
using GdlStudio.Core.Mvvm;
using GdlStudio.Core.Session;

namespace GdlStudio.Core.ViewModels;

public sealed record PluginInfo(string Path, string Uid, string Name, string Vendor, string Version, string Category)
{
    public string Title => Vendor.Length > 0 ? $"{Name} ({Vendor})" : Name;
}

/// <summary>
/// VST3-Effekte der Kanalzüge: hält das Sitzungsmodell (StripModel.Inserts) und den Host abgeglichen.
/// Der Host lädt die Plugins; hier liegt, was gespeichert wird (Datei, ID, Reihenfolge, Überbrückung, Zustand).
/// </summary>
public sealed class PluginsViewModel : ObservableObject
{
    private readonly MixerViewModel _mixer;
    private readonly Func<JsonObject, Task<EngineReply>>? _send;
    private string _status = "";
    private readonly HashSet<string> _faulted = [];
    private readonly HashSet<string> _loaded = [];

    public PluginsViewModel(MixerViewModel mixer, Func<JsonObject, Task<EngineReply>>? send)
    {
        _mixer = mixer;
        _send = send;
    }

    public string Status { get => _status; private set => Set(ref _status, value); }
    public IReadOnlyList<PluginInfo> Available { get; private set; } = [];
    public event EventHandler? Changed;

    public bool IsFaulted(PluginInsert i) => _faulted.Contains(i.Slot);
    public bool IsLoaded(PluginInsert i) => _loaded.Contains(i.Slot);
    public int TotalCount => _mixer.Session.Strips.Sum(s => s.Inserts.Count);

    private async Task<EngineReply?> SendAsync(JsonObject req, TimeSpan? _ = null)
    {
        if (_send is null) { Status = "VST3-Plugins brauchen den Audio-Host."; return null; }
        try
        {
            var r = await _send(req);
            if (!r.Ok) Status = r.ErrorCode == "NO_VST" ? "Der Audio-Host ist zu alt für VST3 – GAS neu installieren." : r.ErrorMessage ?? "Fehler";
            return r;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or OperationCanceledException)
        {
            Status = "VST3: " + ex.Message;
            return null;
        }
    }

    public async Task<IReadOnlyList<PluginInfo>> ScanAsync(bool rescan)
    {
        var req = EngineProtocol.Vst("vstScan");
        if (rescan) req["rescan"] = true;
        var r = await SendAsync(req);
        if (r is not { Ok: true }) return Available;
        var list = new List<PluginInfo>();
        if (r.Root.TryGetProperty("plugins", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var p in arr.EnumerateArray())
            {
                string S(string k) => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                list.Add(new PluginInfo(S("path"), S("uid"), S("name"), S("vendor"), S("version"), S("category")));
            }
        Available = list;
        var errors = r.Root.TryGetProperty("errors", out var er) && er.ValueKind == JsonValueKind.Array ? er.GetArrayLength() : 0;
        Status = list.Count == 0 ? "Keine VST3-Effekte gefunden (Ordner: Gemeinsame Dateien\\VST3)." : $"{list.Count} VST3-Effekte gefunden" + (errors > 0 ? $", {errors} Datei(en) nicht ladbar." : ".");
        OnPropertyChanged(nameof(Available));
        return list;
    }

    /// <summary>Nach Verbindung, Host-Neustart oder Profilwechsel: alle Plugins aus der Sitzung neu laden.</summary>
    public async Task SyncAllAsync()
    {
        if (_send is null) return;
        await SendAsync(EngineProtocol.Vst("vstClear"));
        _loaded.Clear();
        _faulted.Clear();
        int failed = 0;
        foreach (var s in _mixer.Session.Strips.Where(s => s.Inserts.Count > 0).ToList())
            foreach (var i in s.Inserts.ToList())
            {
                var r = await SendAsync(EngineProtocol.Vst("vstAdd", s.Id, i));
                if (r is { Ok: true }) _loaded.Add(i.Slot); else failed++;
            }
        if (failed > 0) Status = $"{failed} Plugin(s) ließen sich nicht laden (deinstalliert oder verschoben?) – sie bleiben in der Liste und werden übersprungen.";
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<bool> AddAsync(StripModel strip, PluginInfo info)
    {
        if (strip.Inserts.Count >= 16) { Status = "Höchstens 16 Plugins je Kanal."; return false; }
        var ins = new PluginInsert { Name = info.Name, Path = info.Path, Uid = info.Uid };
        var r = await SendAsync(EngineProtocol.Vst("vstAdd", strip.Id, ins));
        if (r is not { Ok: true }) return false;
        strip.Inserts.Add(ins);
        _loaded.Add(ins.Slot);
        Status = $"„{info.Name}“ in {strip.Name} eingefügt.";
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public async Task RemoveAsync(StripModel strip, PluginInsert ins)
    {
        await SendAsync(EngineProtocol.Vst("vstRemove", strip.Id, ins));
        strip.Inserts.RemoveAll(x => x.Slot == ins.Slot);
        _loaded.Remove(ins.Slot);
        _faulted.Remove(ins.Slot);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task SetBypassAsync(StripModel strip, PluginInsert ins, bool bypass)
    {
        var i = strip.Inserts.FindIndex(x => x.Slot == ins.Slot);
        if (i < 0) return;
        strip.Inserts[i] = ins with { Bypass = bypass };
        await SendAsync(EngineProtocol.Vst("vstBypass", strip.Id, strip.Inserts[i]));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task MoveAsync(StripModel strip, PluginInsert ins, int delta)
    {
        var i = strip.Inserts.FindIndex(x => x.Slot == ins.Slot);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= strip.Inserts.Count) return;
        (strip.Inserts[i], strip.Inserts[j]) = (strip.Inserts[j], strip.Inserts[i]);
        var req = EngineProtocol.Vst("vstMove", strip.Id, ins);
        req["index"] = j;
        await SendAsync(req);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task OpenEditorAsync(StripModel strip, PluginInsert ins)
    {
        var req = EngineProtocol.Vst("vstEditor", strip.Id, ins);
        req["title"] = $"{ins.Name} – {strip.Name}";
        await SendAsync(req);
    }

    /// <summary>Aktuelle Plugin-Zustände vom Host holen (vor dem Speichern). Liefert true, wenn sich etwas geändert hat.</summary>
    public async Task<bool> RefreshStatesAsync()
    {
        if (_send is null || TotalCount == 0) return false;
        var r = await SendAsync(EngineProtocol.Vst("vstStates"));
        if (r is not { Ok: true } || !r.Root.TryGetProperty("states", out var arr) || arr.ValueKind != JsonValueKind.Array) return false;
        bool changed = false;
        foreach (var e in arr.EnumerateArray())
        {
            if (!e.TryGetProperty("node", out var nv) || !Guid.TryParse(nv.GetString(), out var node)) continue;
            var slot = e.TryGetProperty("slot", out var sv) ? sv.GetString() ?? "" : "";
            var state = e.TryGetProperty("state", out var st) ? st.GetString() ?? "" : "";
            if (_mixer.Session.Find(node) is not { } strip) continue;
            var i = strip.Inserts.FindIndex(x => x.Slot == slot);
            if (i < 0 || strip.Inserts[i].State == state) continue;
            strip.Inserts[i] = strip.Inserts[i] with { State = state };
            changed = true;
        }
        return changed;
    }

    /// <summary>Abgestürzte Plugins aus dem Meter-Ereignis: merken und melden.</summary>
    public void ApplyFaults(IReadOnlyList<(Guid Node, string Slot)> faults)
    {
        foreach (var (node, slot) in faults)
        {
            _faulted.Add(slot);
            var strip = _mixer.Session.Find(node);
            var name = strip?.Inserts.FirstOrDefault(x => x.Slot == slot)?.Name ?? "Ein Plugin";
            Status = $"{name} in „{strip?.Name}“ ist abgestürzt und wurde abgeschaltet – der Ton läuft ohne es weiter.";
            _mixer.ReportMessage(Status);
        }
        if (faults.Count > 0) Changed?.Invoke(this, EventArgs.Empty);
    }
}
