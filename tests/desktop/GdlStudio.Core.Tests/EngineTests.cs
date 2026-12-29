using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using GdlStudio.Core.Engine;
using GdlStudio.Core.Session;
using GdlStudio.Core.ViewModels;

namespace GdlStudio.Core.Tests;

public static class EngineProtocolTests
{
    [Test("Protokoll: applyGraph enthält Knoten, Routen, VCAs und Gerätebindungen")]
    public static void ApplyGraphShape()
    {
        var s = DefaultSession.Create();
        var json = EngineProtocol.ApplyGraph(s).ToJsonString();
        // Fixture für den C++-Vertragstest (tests/ipc) erzeugen: GDL_FIXTURE_OUT=Pfad
        if (Environment.GetEnvironmentVariable("GDL_FIXTURE_OUT") is { Length: > 0 } fixture) File.WriteAllText(fixture, json);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("v").GetInt32());
        Assert.Equal("applyGraph", root.GetProperty("cmd").GetString());
        var nodes = root.GetProperty("nodes").EnumerateArray().ToList();
        Assert.Equal(s.Strips.Count(x => x.Kind != StripKind.Vca) + 1, nodes.Count);   // + Piep-Tongenerator
        Assert.True(nodes.Any(n => n.GetProperty("id").GetString() == EngineProtocol.BleepNodeId.ToString()));
        Assert.Equal(s.Routes.Count, root.GetProperty("routes").GetArrayLength());
        Assert.Equal(2, root.GetProperty("vcas").GetArrayLength());
        var mic = nodes.First(n => n.GetProperty("name").GetString() == "Mic 1");
        Assert.Equal("capture:default", mic.GetProperty("input").GetString());
        Assert.Equal(1, mic.GetProperty("channels").GetInt32());
        var hp = nodes.First(n => n.GetProperty("name").GetString() == "MAIN");
        Assert.Equal("render:default", hp.GetProperty("output").GetString());
        Assert.True(nodes.Count(n => n.TryGetProperty("output", out _)) == 10, "Monitor + 9 virtuelle Ausgänge (Stream, Recording, Chat Mic, VOD, AUX 1–5 OUT)");
        Assert.True(!nodes.Any(n => n.GetProperty("kind").GetString() == "vca"), "VCA ist kein Audioknoten");
    }

    [Test("Protokoll: -∞ dB wird als null übertragen, Zahlen mit Punkt")]
    public static void DbEncoding()
    {
        var s = DefaultSession.Create();
        s.Strips.First(x => x.Name == "Media").FaderDb = double.NegativeInfinity;
        s.Strips.First(x => x.Name == "Game").FaderDb = -6.5;
        var json = EngineProtocol.ApplyGraph(s).ToJsonString();
        Assert.True(json.Contains("\"faderDb\":null"), "null für -inf");
        Assert.True(json.Contains("\"faderDb\":-6.5"), "Punkt statt Komma");
    }

    [Test("Protokoll: Meter-Ereignis wird gelesen, ungültige Einträge übersprungen")]
    public static void ParseMeters()
    {
        var id = Guid.NewGuid();
        using var doc = JsonDocument.Parse($$"""{"v":1,"event":"meters","seq":42,"m":[{"n":"{{id}}","l":0.5,"r":0.25,"c":0},{"n":"kaputt","l":1}]}""");
        var f = EngineProtocol.ParseMeters(doc.RootElement);
        Assert.True(f is not null);
        Assert.Equal(42UL, f!.Seq);
        Assert.Equal(1, f.Peaks.Count);
        Assert.Equal((0.5, 0.25), f.Peaks[id]);
        using var other = JsonDocument.Parse("""{"v":1,"id":3,"ok":true}""");
        Assert.True(EngineProtocol.ParseMeters(other.RootElement) is null);
    }
}

public static class EngineConnectionTests
{
    // Test-Host: beantwortet jede Anfrage mit ok und schickt ein Meter-Ereignis.
    private static async Task FakeHostAsync(NamedPipeServerStream server, Guid meterId, List<string> received, CancellationToken ct)
    {
        await server.WaitForConnectionAsync(ct);
        var reader = new StreamReader(server, new UTF8Encoding(false));
        var writer = new StreamWriter(server, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line is null) break;
            using var doc = JsonDocument.Parse(line);
            var id = doc.RootElement.GetProperty("id").GetInt64();
            var cmd = doc.RootElement.GetProperty("cmd").GetString();
            lock (received) received.Add(cmd!);
            if (cmd == "hello")
                await writer.WriteLineAsync($$"""{"v":1,"id":{{id}},"ok":true,"rev":0,"sampleRate":48000,"bufferFrames":1056,"outputDevice":"Testausgang","inputDevice":"Testmikro"}""");
            else if (cmd == "setTrim")
                await writer.WriteLineAsync("{\"v\":1,\"id\":" + id + ",\"ok\":false,\"error\":{\"code\":\"UNKNOWN_NODE\",\"message\":\"weg\"}}");
            else
                await writer.WriteLineAsync($$"""{"v":1,"id":{{id}},"ok":true,"rev":1}""");
            if (cmd == "subscribeMeters")
                await writer.WriteLineAsync($$"""{"v":1,"event":"meters","seq":1,"m":[{"n":"{{meterId}}","l":0.7,"r":0.6,"c":0}]}""");
        }
    }

    [Test("Pipe-Client: hello, Fehlercodes, Meter-Ereignis, Befehlsreihenfolge, Trennung")]
    public static void RoundTrip()
    {
        var name = "gdl-test-" + Guid.NewGuid().ToString("N");
        var meterId = Guid.NewGuid();
        var received = new List<string>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var hostTask = FakeHostAsync(server, meterId, received, cts.Token);

        var conn = EngineConnection.TryConnectAsync(name, TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        Assert.True(conn is not null, "Verbindung");
        var hello = conn!.HelloAsync().GetAwaiter().GetResult();
        Assert.True(hello is not null && hello.BufferFrames == 1056 && hello.InputDevice == "Testmikro", "hello");

        var err = conn.SendAsync(EngineProtocol.Request("setTrim")).GetAwaiter().GetResult();
        Assert.True(!err.Ok && err.ErrorCode == "UNKNOWN_NODE", "Fehlercode");

        var meters = new TaskCompletionSource<EngineProtocol.MeterFrame>();
        conn.MetersReceived += f => meters.TrySetResult(f);
        var sub = conn.SendAsync(EngineProtocol.Request("subscribeMeters")).GetAwaiter().GetResult();
        Assert.True(sub.Ok);
        Assert.True(meters.Task.Wait(TimeSpan.FromSeconds(5)), "Meter empfangen");
        Assert.Equal((0.7, 0.6), meters.Task.Result.Peaks[meterId]);

        // Viele Posts hintereinander müssen in Aufrufreihenfolge ankommen.
        for (int i = 0; i < 50; i++) conn.Post(EngineProtocol.Request(i % 2 == 0 ? "setFader" : "setPan"));
        var last = conn.SendAsync(EngineProtocol.Request("ping")).GetAwaiter().GetResult();
        Assert.True(last.Ok);
        lock (received)
        {
            var tail = received.Skip(3).Take(50).ToList();
            Assert.Equal(50, tail.Count);
            for (int i = 0; i < 50; i++) Assert.Equal(i % 2 == 0 ? "setFader" : "setPan", tail[i], $"Reihenfolge {i}");
        }

        var lost = new TaskCompletionSource<string>();
        conn.Disconnected += r => lost.TrySetResult(r);
        server.Dispose();
        Assert.True(lost.Task.Wait(TimeSpan.FromSeconds(5)), "Trennung erkannt");
        var after = conn.SendAsync(EngineProtocol.Request("ping")).GetAwaiter().GetResult();
        Assert.True(!after.Ok && after.ErrorCode == "DISCONNECTED", "nach Trennung");
        conn.DisposeAsync().AsTask().GetAwaiter().GetResult();
        cts.Cancel();
        try { hostTask.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
    }

    [Test("Pipe-Client: kein Host → null statt Ausnahme")]
    public static void NoHost()
    {
        var conn = EngineConnection.TryConnectAsync("gdl-test-fehlt-" + Guid.NewGuid().ToString("N"), TimeSpan.FromMilliseconds(300)).GetAwaiter().GetResult();
        Assert.True(conn is null);
    }

    [Test("Engine-Modus: Gerätenamen und Status erscheinen im Mixer")]
    public static void MixerEngineStatus()
    {
        var m = new MixerViewModel(DefaultSession.Create(), MixerMode.Engine);
        Assert.True(!m.IsDemoMode);
        m.SetEngineStatus(true, 48000, 1056, "Voicemeeter Input", "Mikrofon (Razer Kraken V3 X)");
        Assert.Equal("SR: 48.0 kHz", m.SampleRateText);
        // Anzeige folgt dem Gebietsschema (deutsches Windows: "22,0 ms").
        Assert.Equal("Buffer: 1056 samples (22.0 ms)", m.BufferText);
        Assert.Equal("Mikrofon (Razer Kraken V3 X)", m.AllStrips.First(s => s.Name == "Mic 1").Source);
        Assert.Equal("Voicemeeter Input", m.AllStrips.First(s => s.Kind == StripKind.Master && s.Name == "MAIN").Source);
        m.SetEngineStatus(false);
        Assert.Equal("Engine: Verbindung verloren – verbinde neu …", m.EngineStatusText);
    }
}
