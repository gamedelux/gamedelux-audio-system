using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using GdlStudio.Core.Session;
using GdlStudio.Core.ViewModels;

namespace GdlStudio.Core.Engine;

public sealed record EngineReply(bool Ok, JsonElement Root, string? ErrorCode, string? ErrorMessage);

public sealed record EngineHello(double SampleRate, int BufferFrames, string OutputDevice, string InputDevice);

/// <summary>
/// Verbindung zum Host über Named Pipe. Antworten werden per Anfrage-ID zugeordnet,
/// Ereignisse (Meter) kommen über <see cref="MetersReceived"/> auf einem Hintergrund-Thread.
/// </summary>
public sealed class EngineConnection : IAsyncDisposable
{
    private readonly NamedPipeClientStream _pipe;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;
    // Ein einziger Schreiber hält die Reihenfolge der Befehle ein (Faderzüge!).
    private readonly Channel<string> _outbox = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly ConcurrentDictionary<long, TaskCompletionSource<EngineReply>> _pending = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _readLoop;
    private readonly Task _writeLoop;
    private long _nextId;

    public event Action<EngineProtocol.MeterFrame>? MetersReceived;
    public event Action<string>? Disconnected;
    /// <summary>Diagnosemeldungen (z. B. übersprungene Zeilen) für das Protokoll.</summary>
    public event Action<string>? Diagnostic;
    private long _meterFrames, _badLines;
    /// <summary>Empfangene Meter-Frames seit Verbindungsbeginn (Hänger-Erkennung).</summary>
    public long MeterFrames => Interlocked.Read(ref _meterFrames);
    /// <summary>Befehle, die noch auf Antwort warten bzw. noch nicht gesendet sind.</summary>
    public int PendingCount => _pending.Count;
    public bool IsConnected => _pipe.IsConnected && !_cts.IsCancellationRequested;

    private EngineConnection(NamedPipeClientStream pipe)
    {
        _pipe = pipe;
        var utf8 = new UTF8Encoding(false);
        _reader = new StreamReader(pipe, utf8, false, 64 * 1024, leaveOpen: true);
        _writer = new StreamWriter(pipe, utf8, 64 * 1024, leaveOpen: true) { NewLine = "\n", AutoFlush = false };
        _readLoop = Task.Run(ReadLoopAsync);
        _writeLoop = Task.Run(WriteLoopAsync);
    }

    /// <summary>Verbindet sich mit dem Host; null, wenn innerhalb des Zeitlimits keiner läuft.</summary>
    public static async Task<EngineConnection?> TryConnectAsync(string pipeName, TimeSpan timeout)
    {
        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            using var cts = new CancellationTokenSource(timeout);
            await pipe.ConnectAsync(cts.Token).ConfigureAwait(false);
            return new EngineConnection(pipe);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or IOException or UnauthorizedAccessException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            return null;
        }
    }

    public async Task<EngineReply> SendAsync(JsonObject request, TimeSpan? timeout = null)
    {
        var id = Interlocked.Increment(ref _nextId);
        request["id"] = id;
        var tcs = new TaskCompletionSource<EngineReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        // Synchrones Einreihen: die Aufrufreihenfolge ist die Sendereihenfolge.
        if (_cts.IsCancellationRequested || !_outbox.Writer.TryWrite(request.ToJsonString()))
        {
            _pending.TryRemove(id, out _);
            return new EngineReply(false, default, "DISCONNECTED", "Keine Verbindung zum Host");
        }
        var done = await Task.WhenAny(tcs.Task, Task.Delay(timeout ?? TimeSpan.FromSeconds(5))).ConfigureAwait(false);
        if (done != tcs.Task)
        {
            _pending.TryRemove(id, out _);
            return new EngineReply(false, default, "TIMEOUT", "Keine Antwort vom Host");
        }
        return await tcs.Task.ConfigureAwait(false);
    }

    /// <summary>Für Parameteränderungen im Fader-Takt: senden, nicht auf die Antwort warten.</summary>
    public void Post(JsonObject request) => _ = SendAsync(request);

    public async Task<EngineHello?> HelloAsync()
    {
        var r = await SendAsync(EngineProtocol.Request("hello")).ConfigureAwait(false);
        if (!r.Ok) return null;
        var root = r.Root;
        return new EngineHello(
            root.TryGetProperty("sampleRate", out var sr) ? sr.GetDouble() : 0,
            root.TryGetProperty("bufferFrames", out var bf) ? bf.GetInt32() : 0,
            root.TryGetProperty("outputDevice", out var od) ? od.GetString() ?? "" : "",
            root.TryGetProperty("inputDevice", out var id) ? id.GetString() ?? "" : "");
    }

    private async Task WriteLoopAsync()
    {
        try
        {
            while (await _outbox.Reader.WaitToReadAsync(_cts.Token).ConfigureAwait(false))
            {
                while (_outbox.Reader.TryRead(out var line)) await _writer.WriteLineAsync(line).ConfigureAwait(false);
                await _writer.FlushAsync(_cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException ex) { Fail("Schreiben fehlgeschlagen: " + ex.Message); }
        catch (ObjectDisposedException) { }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var line = await _reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
                if (line is null) break;
                if (line.Length == 0) continue;
                JsonDocument doc;
                try { doc = JsonDocument.Parse(line); }
                catch (JsonException) { continue; }
                using (doc)
                {
                    // Meter (30×/s) direkt aus dem Dokument lesen – ohne Kopie. Ein Fehler in einer Zeile
                    // (unerwarteter Wert, Fehler im Empfänger) darf die Leseschleife nie beenden: sonst
                    // läuft der Ton weiter, aber die Anzeige bleibt für immer stehen.
                    try
                    {
                        if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("event", out _))
                        {
                            if (EngineProtocol.ParseMeters(doc.RootElement) is { } frame)
                            {
                                Interlocked.Increment(ref _meterFrames);
                                MetersReceived?.Invoke(frame);
                            }
                            continue;
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        if (Interlocked.Increment(ref _badLines) <= 5) Diagnostic?.Invoke("Meterzeile übersprungen: " + ex.Message);
                        continue;
                    }
                    var root = doc.RootElement.Clone();
                    if (!root.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.Number) continue;
                    if (!_pending.TryRemove(idEl.GetInt64(), out var tcs)) continue;
                    var ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                    string? code = null, msg = null;
                    if (!ok && root.TryGetProperty("error", out var err))
                    {
                        code = err.TryGetProperty("code", out var c) ? c.GetString() : null;
                        msg = err.TryGetProperty("message", out var m) ? m.GetString() : null;
                    }
                    tcs.TrySetResult(new EngineReply(ok, root, code, msg));
                }
            }
            Fail("Host hat die Verbindung beendet");
        }
        catch (OperationCanceledException) { }
        catch (IOException ex) { Fail(ex.Message); }
        catch (Exception ex) { Fail("Lesefehler: " + ex.Message); }
    }

    /// <summary>Verbindung absichtlich trennen (z. B. Host liefert keine Pegel mehr); löst Disconnected aus.</summary>
    public void Abort(string reason) => Fail(reason);

    private void Fail(string reason)
    {
        if (_cts.IsCancellationRequested) return;
        _cts.Cancel();
        _outbox.Writer.TryComplete();
        foreach (var kv in _pending)
            kv.Value.TrySetResult(new EngineReply(false, default, "DISCONNECTED", reason));
        _pending.Clear();
        Disconnected?.Invoke(reason);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _outbox.Writer.TryComplete();
        try { _pipe.Dispose(); } catch (IOException) { }
        try { await Task.WhenAll(_readLoop, _writeLoop).ConfigureAwait(false); } catch (Exception) { }
        _cts.Dispose();
    }
}

/// <summary>Leitet Bedienänderungen der Oberfläche an den Host weiter.</summary>
public sealed class EngineSink : IEngineSink
{
    private volatile EngineConnection _conn;
    public EngineSink(EngineConnection conn) => _conn = conn;

    /// <summary>Nach einer Neuverbindung auf die neue Pipe umschalten.</summary>
    public EngineConnection Connection { get => _conn; set => _conn = value; }

    /// <summary>Meldet abgelehnte Graphen (z. B. Validierungsfehler im Host).</summary>
    public event Action<string>? GraphRejected;

    private void Node(string cmd, Guid id, string key, JsonNode? value)
    {
        var r = EngineProtocol.Request(cmd);
        r["node"] = id.ToString();
        r[key] = value;
        _conn.Post(r);
    }

    public void SetFader(Guid strip, double db) => Node("setFader", strip, "db", EngineProtocol.Db(db));
    public void SetMute(Guid strip, bool mute) => Node("setMute", strip, "mute", mute);
    public void SetPan(Guid strip, double pan) => Node("setPan", strip, "pan", pan);
    public void SetWidth(Guid strip, double width) => Node("setWidth", strip, "width", width);
    public void SetTone(Guid strip, double tone) => Node("setTone", strip, "tone", tone);
    public void SetDsp(StripModel strip, SessionModel session) => Node("setDsp", strip.Id, "dsp", EngineProtocol.Dsp(strip, session));
    public void SetTrim(Guid strip, double db) => Node("setTrim", strip, "db", db);

    public void SetRouteGain(Guid route, double db)
    {
        var r = EngineProtocol.Request("setRouteGain");
        r["route"] = route.ToString();
        r["db"] = EngineProtocol.Db(db);
        _conn.Post(r);
    }

    public void SetRoutePan(Guid route, double pan)
    {
        var r = EngineProtocol.Request("setRoutePan");
        r["route"] = route.ToString();
        r["pan"] = pan;
        _conn.Post(r);
    }

    public void CommitGraph(SessionModel session) => _ = CommitAsync(session);

    public void SetCaptureMute(bool mute)
    {
        var r = EngineProtocol.Request("setCaptureMute");
        r["mute"] = mute;
        _conn.Post(r);
    }

    /// <summary>Reconnect Audio: Host öffnet alle Endpunkte neu; Graph, Pegel und Routen bleiben.</summary>
    public Task<EngineReply> StartRecordingAsync(string folder, string session, bool postFader, IEnumerable<StripModel> tracks, string format = "wav32f") =>
        _conn.SendAsync(EngineProtocol.StartRecording(folder, session, postFader, tracks, format), TimeSpan.FromSeconds(10));
    public Task<EngineReply> SendAsync(System.Text.Json.Nodes.JsonObject request, TimeSpan? timeout = null) =>
        _conn.SendAsync(request, timeout ?? TimeSpan.FromSeconds(5));
    public Task<EngineReply> AddMarkerAsync(string label = "") => _conn.SendAsync(EngineProtocol.AddMarker(label), TimeSpan.FromSeconds(3));
    public Task<EngineReply> StopRecordingAsync() => _conn.SendAsync(EngineProtocol.Request("stopRecording"), TimeSpan.FromSeconds(15));

    public Task<EngineReply> ReconnectAsync() => _conn.SendAsync(EngineProtocol.Request("reconnect"), TimeSpan.FromSeconds(10));

    public async Task<EngineReply> CommitAsync(SessionModel session)
    {
        var reply = await _conn.SendAsync(EngineProtocol.ApplyGraph(session)).ConfigureAwait(false);
        if (!reply.Ok) GraphRejected?.Invoke($"{reply.ErrorCode}: {reply.ErrorMessage}");
        return reply;
    }
}
