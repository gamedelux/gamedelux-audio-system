using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GdlStudio.Core.Settings;

namespace GdlStudio.Core.Engine;

/// <summary>
/// Schlanker Client für obs-websocket 5 (in OBS 28+ eingebaut, Standard ws://127.0.0.1:4455).
/// Meldet die aktive Programm-Szene und die Szenenliste; verbindet sich bei Abbruch alle 5 s neu.
/// Ereignisse kommen auf einem Hintergrund-Thread.
/// </summary>
public sealed class ObsClient : IAsyncDisposable
{
    private readonly string _host;
    private readonly int _port;
    private readonly string _password;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;
    private ClientWebSocket? _ws;
    private int _requestId;

    public ObsClient(string host, int port, string password)
    {
        _host = host;
        _port = port;
        _password = password;
    }

    /// <summary>Neue Programm-Szene (auch direkt nach dem Verbinden).</summary>
    public event Action<string>? SceneChanged;
    /// <summary>Szenenliste nach dem Verbinden und bei Änderungen.</summary>
    public event Action<IReadOnlyList<string>>? ScenesListed;
    /// <summary>Verbindungsstatus für die Anzeige („verbunden“, „getrennt – …“).</summary>
    public event Action<bool, string>? StatusChanged;

    public string? CurrentScene { get; private set; }
    public IReadOnlyList<string> Scenes { get; private set; } = [];

    public void Start() => _loop ??= Task.Run(() => RunAsync(_cts.Token));

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await SessionAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is WebSocketException or IOException or JsonException or InvalidOperationException or ObsAuthException)
            {
                StatusChanged?.Invoke(false, ex is ObsAuthException ? "Passwort falsch" : "nicht erreichbar");
                if (ex is ObsAuthException)
                {
                    // Falsches Passwort: nicht im 5-s-Takt weiterprobieren (OBS protokolliert jeden Versuch).
                    try { await Task.Delay(TimeSpan.FromSeconds(60), ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
                    continue;
                }
            }
            try { await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
        }
    }

    private sealed class ObsAuthException : Exception
    {
        public ObsAuthException() : base("OBS-Anmeldung abgelehnt") { }
    }

    private async Task SessionAsync(CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        _ws = ws;
        using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connectCts.CancelAfter(TimeSpan.FromSeconds(4));
            await ws.ConnectAsync(new Uri($"ws://{_host}:{_port}"), connectCts.Token).ConfigureAwait(false);
        }
        // Hello (op 0) → Identify (op 1) → Identified (op 2)
        var hello = await ReceiveAsync(ws, ct).ConfigureAwait(false) ?? throw new InvalidOperationException("Kein Hello");
        var identify = new JsonObject { ["rpcVersion"] = 1, ["eventSubscriptions"] = 1 << 2 };   // Scenes
        if (hello["d"]?["authentication"] is JsonObject auth)
        {
            var challenge = auth["challenge"]?.GetValue<string>() ?? "";
            var salt = auth["salt"]?.GetValue<string>() ?? "";
            identify["authentication"] = ObsAuth.Compute(_password, salt, challenge);
        }
        await SendAsync(ws, new JsonObject { ["op"] = 1, ["d"] = identify }, ct).ConfigureAwait(false);
        var ident = await ReceiveAsync(ws, ct).ConfigureAwait(false);
        if (ident is null || ident["op"]?.GetValue<int>() != 2)
        {
            if (ws.CloseStatus is { } cs && (int)cs == 4009) throw new ObsAuthException();
            throw new InvalidOperationException("Anmeldung fehlgeschlagen");
        }
        StatusChanged?.Invoke(true, "verbunden");
        await RequestAsync(ws, "GetSceneList", ct).ConfigureAwait(false);

        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            var msg = await ReceiveAsync(ws, ct).ConfigureAwait(false);
            if (msg is null) break;
            var op = msg["op"]?.GetValue<int>();
            var d = msg["d"];
            if (op == 5)   // Event
            {
                var type = d?["eventType"]?.GetValue<string>();
                var data = d?["eventData"];
                if (type == "CurrentProgramSceneChanged" && data?["sceneName"]?.GetValue<string>() is { } name)
                {
                    CurrentScene = name;
                    SceneChanged?.Invoke(name);
                }
                else if (type is "SceneListChanged" or "SceneCreated" or "SceneRemoved" or "SceneNameChanged")
                {
                    await RequestAsync(ws, "GetSceneList", ct).ConfigureAwait(false);
                }
            }
            else if (op == 7 && d?["requestType"]?.GetValue<string>() == "GetSceneList" && d["responseData"] is JsonObject rd)
            {
                var list = (rd["scenes"] as JsonArray ?? [])
                    .Select(x => x?["sceneName"]?.GetValue<string>()).OfType<string>().Reverse().ToList();   // OBS liefert von unten nach oben
                Scenes = list;
                ScenesListed?.Invoke(list);
                var cur = rd["currentProgramSceneName"]?.GetValue<string>();
                if (cur is not null && cur != CurrentScene)
                {
                    CurrentScene = cur;
                    SceneChanged?.Invoke(cur);
                }
            }
        }
        StatusChanged?.Invoke(false, "getrennt");
    }

    private Task RequestAsync(ClientWebSocket ws, string type, CancellationToken ct) =>
        SendAsync(ws, new JsonObject
        {
            ["op"] = 6,
            ["d"] = new JsonObject { ["requestType"] = type, ["requestId"] = "gas" + Interlocked.Increment(ref _requestId) },
        }, ct);

    private static async Task SendAsync(ClientWebSocket ws, JsonObject msg, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(msg.ToJsonString());
        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
    }

    private static async Task<JsonNode?> ReceiveAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        while (true)
        {
            var r = await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buffer, 0, r.Count);
            if (ms.Length > 4 * 1024 * 1024) throw new InvalidOperationException("Nachricht zu groß");
            if (r.EndOfMessage) break;
        }
        return JsonNode.Parse(ms.ToArray());
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { _ws?.Abort(); } catch (ObjectDisposedException) { }
        if (_loop is not null)
        {
            try { await _loop.ConfigureAwait(false); } catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { }
        }
        _cts.Dispose();
    }

    /// <summary>Regel für eine Szene (Groß-/Kleinschreibung egal); null = keine Regel.</summary>
    public static ObsSceneRule? RuleFor(IEnumerable<ObsSceneRule> rules, string scene) =>
        rules.FirstOrDefault(r => string.Equals(r.Scene.Trim(), scene.Trim(), StringComparison.OrdinalIgnoreCase));
}
