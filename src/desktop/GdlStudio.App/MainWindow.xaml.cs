using System.Diagnostics;
using System.Security.Principal;
using GdlStudio.App.Services;
using GdlStudio.App.Views;
using GdlStudio.Core.Engine;
using GdlStudio.Core.Session;
using GdlStudio.Core.Settings;
using GdlStudio.Core.Theming;
using GdlStudio.Core.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GdlStudio.App;

public sealed partial class MainWindow : Window
{
    private readonly MixerViewModel _mixer;
    private readonly DemoMeterSource? _demoMeters;
    private readonly DispatcherQueueTimer _meterTimer;
    private readonly DispatcherQueueTimer _saveTimer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly HostLauncher _host = new();
    private readonly EngineSink? _sink;
    private AppSettings _settings;
    private string _savedSessionJson = "";
    private double _lastTick;
    private EngineConnection? _engine;
    private EngineProtocol.MeterFrame? _latestFrame;
    private DispatcherQueueTimer? _memTimer;
    private bool _closing, _reconnecting;
    private static readonly Dictionary<Guid, (double L, double R)> NoMeters = [];

    public MainWindow()
    {
        InitializeComponent();
        // Eigene dunkle Titelleiste (CONSOLE V2): Inhalt bis oben, Ziehfläche = Titelbereich.
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleDragArea);
        AppWindow.TitleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        _settings = SettingsStore.Load(SettingsStore.DefaultPath);
        AppLog.Write($"Start: Einstellungen geladen");

        // Sitzung: letzte gespeicherte (falls gültig), sonst Standard.
        var session = (_settings.RestoreSession ? SessionStore.Load(SessionStore.DefaultPath) : null) ?? DefaultSession.Create();
        // Ältere Profile auf den GAS-Standard heben (Rollen, Monitor/Voice, AUX IN/OUT, GAS-Geräte).
        // Vor der ersten Migration legt SessionStore.Load eine unveränderte Sicherung an.
        var migration = GasMigration.Upgrade(session);
        foreach (var change in migration.Changes) AppLog.Write("Migration: " + change);
        DefaultSession.EnsureAuxBuses(session);        // ältere Profile: AUX-Busse bis 10 ergänzen
        DefaultSession.ApplyDefaultBindings(session);  // Kanäle ohne Zuordnung an ihr GAS-Gerät binden
        AppLog.Write($"Start: Sitzung bereit: {session.Strips.Count} Kanäle");

        // Läuft ein GDL-Host für diesen Benutzer, arbeitet die Oberfläche mit der echten Engine.
        // Sonst wird er (falls eingestellt) gestartet. Ohne Host: ausdrücklich gekennzeichneter Demo-Modus.
        string? startMessage = null;
        _engine = Connect(TimeSpan.FromMilliseconds(500));
        if (_engine is null && _settings.AutoStartHost)
        {
            if (_host.Start(_settings)) _engine = Connect(TimeSpan.FromSeconds(6));
            startMessage = _engine is null ? (_host.LastError ?? "Host gestartet, aber keine Verbindung – siehe host.log") : null;
        }

        if (_engine is not null)
        {
            _sink = new EngineSink(_engine);
            _mixer = new MixerViewModel(session, MixerMode.Engine, _sink);
            _sink.GraphRejected += msg => DispatcherQueue.TryEnqueue(() => _mixer.ReportMessage("Host lehnt Routing ab: " + msg));
            AttachEngine(_engine, blocking: true);
        }
        else
        {
            _mixer = new MixerViewModel(session, MixerMode.Demo);
            _demoMeters = new DemoMeterSource(session);
        }
        if (startMessage is not null) _mixer.ReportMessage(startMessage);
        _mixer.SourceProvider = LoadSourcesAsync;
        _soundboard = new SoundboardViewModel(_mixer, _settings.Soundboard, _sink is null ? null : req => _sink.SendAsync(req));
        _soundboard.SettingsChanged += (_, _) => { _settings.Soundboard = _soundboard.Settings; SaveSettings(); ApplyHotkeys(); };
        _mixer.RoutingChanged += (_, _) => _soundboard.RefreshChannel();
        ApplyHotkeys();
        Root.DataContext = _mixer;
        _mixer.SyncFaderLayer();
        AppLog.Write($"Start: Mischpult gebunden");

        _mixer.CurrentTheme = ThemeCatalog.Find(_settings.ThemeId);
        ThemeService.Apply(_mixer.CurrentTheme, Root);
        _mixer.ThemeChanged += (_, _) =>
        {
            ThemeService.Apply(_mixer.CurrentTheme, Root);
            if (_matrixWindow?.Content is FrameworkElement popRoot) ThemeService.Apply(_mixer.CurrentTheme, popRoot);
            if (_fatWindow?.Content is FrameworkElement fatRoot) ThemeService.Apply(_mixer.CurrentTheme, fatRoot);
            RestylePanic();
            RestyleMonitorSource();
            RestyleEngineDot();
            _settings.ThemeId = _mixer.CurrentTheme.Id;
            SaveSettings();
        };
        _mixer.ApplyMeterSettings(_settings.MeterDecayDbPerSecond, _settings.PeakHoldSeconds);
        _mixer.SubButtonCount = _settings.SubButtonCount;
        _mixer.SubButtonCountChanged += (_, _) =>
        {
            if (_settings.SubButtonCount == _mixer.SubButtonCount) return;
            _settings.SubButtonCount = _mixer.SubButtonCount;
            SaveSettings();
        };

        BusSelector.SelectedIndex = 0;
        BuildTabBar();
        _mixer.Tabs.CollectionChanged += (_, _) => BuildTabBar();
        _mixer.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MixerViewModel.CurrentTab)) RestyleTabs(); };
        _mixer.PanicChanged += (_, _) => RestylePanic();
        _mixer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MixerViewModel.MonitorSource) or nameof(MixerViewModel.MainHearsPersonal) or nameof(MixerViewModel.MainHearsStream) or "" or null) RestyleMonitorSource();
            if (e.PropertyName is nameof(MixerViewModel.PanicActive)) RestylePanic();
            if (e.PropertyName is nameof(MixerViewModel.SelectedStrip) && _fatWindow is not null) _fatWindow.Title = "Fat Channel – " + _mixer.FatChannel.Title;
            if (e.PropertyName is nameof(MixerViewModel.EngineStatusText) or "" or null) RestyleEngineDot();
            if (e.PropertyName is nameof(MixerViewModel.IsRecording) or "" or null) RestyleRecord();
        };
        _mixer.FatChannelRequested += (_, _) => OpenFatChannel();
        Root.Loaded += (_, _) => AddUndoAccelerators();
        VersionText.Text = "GAS CONSOLE v" + (typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "");
        // Testhilfe: GAS_SNAPSHOT_DIR gesetzt → Oberfläche selbst als PNG ablegen und beenden.
        if (Environment.GetEnvironmentVariable("GAS_SNAPSHOT_DIR") is { Length: > 0 } snapDir)
            Root.Loaded += async (_, _) => await UiSnapshot.RunAsync(this, snapDir);
        RestylePanic();
        RestyleMonitorSource();
        RestyleEngineDot();
        PlaceWindow();
        AppLog.Write($"Start: Fenster platziert");

        // Meter-Aktualisierung mit ~30 Hz.
        _meterTimer = DispatcherQueue.CreateTimer();
        _meterTimer.Interval = TimeSpan.FromMilliseconds(33);
        _meterTimer.Tick += (_, _) => Timed("Meter", OnMeterTick);
        _meterTimer.Start();

        // Sitzung alle 3 s speichern, wenn sich etwas geändert hat (Fader, Routing, EQ …).
        // Fehlt die Datei noch, wird sie beim ersten Takt geschrieben.
        _savedSessionJson = File.Exists(SessionStore.DefaultPath) ? SessionStore.Serialize(_mixer.Session) : "";
        _saveTimer = DispatcherQueue.CreateTimer();
        _saveTimer.Interval = TimeSpan.FromSeconds(3);
        _saveTimer.Tick += (_, _) => Timed("Speichern", SaveSessionIfChanged);
        _saveTimer.Start();

        // Diagnose: Speicher und Garbage Collection alle 5 Minuten ins Log (Hänger-/Leck-Suche).
        _memTimer = DispatcherQueue.CreateTimer();
        _memTimer.Interval = TimeSpan.FromMinutes(1);
        _memTimer.Tick += (_, _) =>
        {
            var info = GC.GetGCMemoryInfo();
            using var me = Process.GetCurrentProcess();
            AppLog.Write($"Speicher: verwaltet {GC.GetTotalMemory(false) / 1048576.0:0} MB, Heap {info.HeapSizeBytes / 1048576.0:0} MB, " +
                         $"Arbeitssatz {me.WorkingSet64 / 1048576.0:0} MB, GC0/1/2 {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}, Pause {info.PauseDurations[0].TotalMilliseconds:0} ms, Finalizer wartend {info.FinalizationPendingCount}, Meter-Frames {_engine?.MeterFrames ?? 0}, offen {_engine?.PendingCount ?? 0}");
        };
        _memTimer.Start();

        InitTray();
        InitLive();
        InitMidi();
        InitUpdates();
        InitPlugins();

        Closed += (_, _) =>
        {
            _closing = true;
            DisposeLive();
            DisposeMidi();
            FlushPluginStates();
            DisposeTray();
            _matrixWindow?.Close();
            _fatWindow?.Close();
            _meterTimer.Stop();
            _saveTimer.Stop();
            SaveSessionIfChanged();
            if (_engine is not null) _ = _engine.DisposeAsync();
            if (_settings.StopHostOnExit) _host.Stop();
            _host.Dispose();
        };
    }

    /// <summary>Pipe des Hosts: pro Benutzer, damit andere Konten nicht zugreifen können.</summary>
    private static string PipeName() => "GdlAudioStudio." + (WindowsIdentity.GetCurrent().User?.Value ?? "unbekannt");

    private static EngineConnection? Connect(TimeSpan timeout) =>
        Task.Run(() => EngineConnection.TryConnectAsync(PipeName(), timeout)).GetAwaiter().GetResult();

    // --- Routing-Matrix als eigenes Fenster --------------------------------------

    private Window? _matrixWindow;

    private void OnRoutingClick(object sender, RoutedEventArgs e) => OpenRoutingWindow();

    // --- Mehrspur-Aufnahme ------------------------------------------------------------

    private bool _recordBusy;

    private void RestyleRecord()
    {
        var res = Application.Current.Resources;
        RecordButton.Background = _mixer.IsRecording ? new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xC8, 0x1E, 0x1E)) : (Microsoft.UI.Xaml.Media.Brush)res["Gdl.StripBody"];
        RecordText.Foreground = _mixer.IsRecording ? new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White) : (Microsoft.UI.Xaml.Media.Brush)res["Gdl.TextPrimary"];
    }

    private async void OnRecordClick(object sender, RoutedEventArgs e)
    {
        if (_recordBusy) return;
        if (_sink is null || _engine is null || !_mixer.IsEngineConnected)
        {
            _mixer.ReportMessage("Aufnahme braucht den Audio-Host (Demo-Modus).");
            return;
        }
        _recordBusy = true;
        RecordButton.IsEnabled = false;
        try
        {
            if (_mixer.IsRecording)
            {
                var r = await _sink.StopRecordingAsync();
                AppLog.Write($"Aufnahme Stopp: ok={r.Ok} {r.ErrorCode} {r.ErrorMessage}");
                _mixer.SetRecordingSeconds(-1);
                if (!r.Ok) { _mixer.ReportMessage("Aufnahme beenden fehlgeschlagen: " + r.ErrorMessage); return; }
                await ShowRecordingResultAsync(r.Root);
            }
            else
            {
                var tracks = _mixer.ArmedStrips;
                if (tracks.Count == 0)
                {
                    _mixer.ReportMessage("Keine Spur scharf: am Kanal „REC“ einschalten (oder Zahnrad ▸ Aufnahme scharf), dann hier starten.");
                    return;
                }
                var folder = _settings.RecordingFolder;
                try { Directory.CreateDirectory(folder); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    _mixer.ReportMessage($"Aufnahme-Ordner nicht nutzbar ({folder}): {ex.Message} – Einstellungen ▸ Aufnahme.");
                    return;
                }
                var session = "GAS " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture);
                var format = RecordFormats.Find(_settings.RecordFormat);
                var r = await _sink.StartRecordingAsync(folder, session, _settings.RecordPostFader, tracks, format.Id);
                AppLog.Write($"Aufnahme Start: ok={r.Ok} {r.ErrorCode} {r.ErrorMessage} Spuren={tracks.Count} Format={format.Id}");
                if (!r.Ok) { _mixer.ReportMessage("Aufnahme konnte nicht starten: " + r.ErrorMessage); return; }
                _mixer.SetRecordingSeconds(0);
                _mixer.ReportMessage($"Aufnahme läuft ({format.Extension.TrimStart('.').ToUpperInvariant()}): {tracks.Count} Spur(en) → {Path.Combine(folder, session)}");
            }
        }
        catch (Exception ex)
        {
            _mixer.ReportMessage("Aufnahme: " + ex.Message);
        }
        finally
        {
            _recordBusy = false;
            RecordButton.IsEnabled = true;
            RestyleRecord();
        }
    }

    private void OnMarkerClick(object sender, RoutedEventArgs e) => _ = AddMarkerAsync();

    // --- Soundboard ----------------------------------------------------------------------

    private SoundboardViewModel? _soundboard;
    private Window? _soundboardWindow;

    private void OnSoundboardClick(object sender, RoutedEventArgs e) => OpenSoundboard();

    private void OpenSoundboard()
    {
        if (_soundboard is null) return;
        if (_soundboardWindow is not null) { _soundboardWindow.Activate(); return; }
        var view = new SoundboardView(_soundboard) { SuspendHotkeys = on => { if (_hotkeys is not null) _hotkeys.Suspended = on; } };
        _soundboardWindow = OpenToolWindow("GameDeLux Audio System – Soundboard", view, 1100, 760);
        view.OwnerHwnd = WinRT.Interop.WindowNative.GetWindowHandle(_soundboardWindow);
        _soundboardWindow.Closed += (_, _) => _soundboardWindow = null;
        AppLog.Write("Soundboard: Fenster geöffnet");
    }

    private void OnSoloModeClick(object sender, RoutedEventArgs e)
    {
        _mixer.ToggleSoloMode();
        _mixer.ReportMessage(_mixer.IsPfl ? "Solo PFL: vor dem Fader – du hörst den Kanal unabhängig von der Fader-Stellung." : "Solo AFL: nach dem Fader – so laut wie im Mix.");
    }

    private void OnClearSoloClick(object sender, RoutedEventArgs e) => _mixer.ClearSolo();

    /// <summary>Marker in der laufenden Aufnahme (Knopf, Hotkey, Stream Deck, MIDI).</summary>
    private async Task AddMarkerAsync(string label = "")
    {
        if (_sink is null || !_mixer.IsRecording) { _mixer.ReportMessage("Marker gehen nur während einer Aufnahme."); return; }
        try
        {
            var r = await _sink.AddMarkerAsync(label);
            if (!r.Ok) { _mixer.ReportMessage("Marker nicht gesetzt: " + r.ErrorMessage); return; }
            var sec = r.Root.TryGetProperty("seconds", out var s) ? s.GetDouble() : 0;
            var name = r.Root.TryGetProperty("label", out var l) ? l.GetString() : "Marker";
            _mixer.ReportMessage($"{name} bei {TimeSpan.FromSeconds(sec).ToString(@"hh\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture)}");
        }
        catch (Exception ex) { _mixer.ReportMessage("Marker: " + ex.Message); }
    }

    private int _diskWarnLevel;

    /// <summary>Speicherplatz während der Aufnahme: je einmal bei 10 und 2 Minuten Restplatz warnen.</summary>
    private void WatchDiskSpace(double left)
    {
        if (left < 0) { if (!_mixer.IsRecording) _diskWarnLevel = 0; return; }
        var level = left < 120 ? 2 : left < 600 ? 1 : 0;
        if (level > _diskWarnLevel)
        {
            _mixer.ReportMessage(level == 2
                ? "Speicherplatz fast voll – die Aufnahme wird gleich gesichert beendet. Platz schaffen oder anderen Ordner wählen."
                : $"Speicherplatz knapp: {_mixer.DiskLeftText}. GAS beendet die Aufnahme rechtzeitig und gesichert.");
            AppLog.Write($"Aufnahme: Speicherplatz knapp, Rest {left:0} s");
        }
        _diskWarnLevel = level;
    }

    private Task ShowRecordingResultAsync(System.Text.Json.JsonElement root) => ShowRecordingResultAsync(root, null);

    private async Task ShowRecordingResultAsync(System.Text.Json.JsonElement root, string? reason)
    {
        string Str(string k) => root.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? "" : "";
        double Num(string k) => root.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetDouble() : 0;
        var dir = Str("dir");
        var files = root.TryGetProperty("files", out var f) && f.ValueKind == System.Text.Json.JsonValueKind.Array
            ? f.EnumerateArray().Select(x => Path.GetFileName(x.GetString() ?? "")).ToList() : [];
        var secs = TimeSpan.FromSeconds(Num("seconds"));
        var dropped = Num("dropped");
        var writeError = root.TryGetProperty("writeError", out var we) && we.ValueKind == System.Text.Json.JsonValueKind.True;
        var converting = root.TryGetProperty("converting", out var cv) && cv.ValueKind == System.Text.Json.JsonValueKind.True;
        var markers = (int)Num("markers");
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var nl = Environment.NewLine;
        var text = $"{files.Count} Spur(en), Länge {secs.ToString(@"hh\:mm\:ss", inv)}{nl}{dir}{nl}{nl}" + string.Join(nl, files);
        if (reason == "disk") text = $"Das Ziellaufwerk war fast voll – GAS hat die Aufnahme gesichert beendet. Alles bis hierhin ist gespeichert.{nl}{nl}" + text;
        if (markers > 0) text += $"{nl}{nl}{markers} Marker: Marker.txt (Audacity), Marker.csv und als Cue-Punkte in den WAV-Dateien.";
        if (dropped > 0) text += $"{nl}{nl}Warnung: {dropped / 2 / 48000.0:0.00} s Audio verworfen (Festplatte zu langsam?).";
        if (writeError) text += $"{nl}{nl}Fehler beim Schreiben – Speicherplatz prüfen.";
        if (converting) text += $"{nl}{nl}Die Dateien werden jetzt im Hintergrund umgewandelt (dauert etwa ein Zehntel der Aufnahmelänge). Bis dahin liegt die Aufnahme als WAV im Ordner – nichts geht verloren, auch wenn GAS jetzt geschlossen wird.";
        _mixer.ReportMessage($"Aufnahme gespeichert: {files.Count} Spur(en), {secs.ToString(@"hh\:mm\:ss", inv)} → {dir}");
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme, Title = reason == "disk" ? "Aufnahme beendet – Speicherplatz voll" : "Aufnahme gespeichert",
            Content = new ScrollViewer { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }, MaxHeight = 360 },
            PrimaryButtonText = "Ordner öffnen", CloseButtonText = "OK", DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && Directory.Exists(dir))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    private int _lastConverting;

    /// <summary>Der Host hat eine durch Absturz unterbrochene Aufnahme repariert.</summary>
    private async Task ShowRecoveredAsync(EngineProtocol.RecoveredRecording rec)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var len = TimeSpan.FromSeconds(rec.Seconds).ToString(@"hh\:mm\:ss", inv);
        AppLog.Write($"Aufnahme gerettet: {rec.Directory} Dateien={rec.Files} Länge={len} Fehler={rec.Error}");
        _mixer.ReportMessage($"Aufnahme nach Absturz gerettet: {rec.Files} Datei(en), {len} → {rec.Directory}");
        var nl = Environment.NewLine;
        var text = $"Die letzte Aufnahme wurde nicht sauber beendet (Absturz oder Stromausfall). GAS hat sie repariert:{nl}{nl}" +
                   $"{rec.Files} Datei(en), Länge {len}{nl}{rec.Directory}";
        if (!string.IsNullOrEmpty(rec.Error)) text += $"{nl}{nl}Hinweis: {rec.Error}";
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme, Title = "Aufnahme gerettet",
                Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
                PrimaryButtonText = "Ordner öffnen", CloseButtonText = "OK", DefaultButton = ContentDialogButton.Primary,
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary && Directory.Exists(rec.Directory))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{rec.Directory}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // schon ein Dialog offen: die Statuszeile reicht
        }
    }

    // Zugriffe für die Testaufnahme (UiSnapshot)
    internal MixerViewModel Mixer => _mixer;
    internal FrameworkElement RootElement => Root;
    internal FrameworkElement? RoutingRoot => _matrixWindow?.Content as FrameworkElement;
    internal FrameworkElement? FatRoot => _fatWindow?.Content as FrameworkElement;
    internal void OpenRoutingForTest() => OpenRoutingWindow();
    internal void CloseToolWindows() { _matrixWindow?.Close(); _fatWindow?.Close(); }

    /// <summary>Routing nur noch als eigenes Fenster (CONSOLE V2, Kap. 10).</summary>
    private void OpenRoutingWindow()
    {
        if (_matrixWindow is not null)
        {
            _matrixWindow.Activate();
            return;
        }
        var view = new RoutingMatrixView { DataContext = _mixer.Matrix, IsPoppedOut = true };
        view.PopoutRequested += (_, _) => _matrixWindow?.Close();
        _matrixWindow = OpenToolWindow("GameDeLux Audio System – Routing", view, 1500, 820);
        _matrixWindow.Closed += (_, _) => _matrixWindow = null;
        AppLog.Write("Routing: Fenster geöffnet");
    }

    private Window? _fatWindow;

    private void OnFatChannelClick(object sender, RoutedEventArgs e)
    {
        if (_mixer.SelectedStrip is { } s) _mixer.RequestFatChannel(s);
        else _mixer.ReportMessage("Zuerst einen Kanal antippen (Kanalkopf), dann den Fat Channel öffnen.");
    }

    /// <summary>Fat Channel als Popup-Fenster; folgt dem gewählten Kanal.</summary>
    private void OpenFatChannel()
    {
        if (_fatWindow is not null)
        {
            _fatWindow.Title = "Fat Channel – " + _mixer.FatChannel.Title;
            _fatWindow.Activate();
            return;
        }
        var view = new FatChannelView { DataContext = _mixer.FatChannel };
        _fatWindow = OpenToolWindow("Fat Channel – " + _mixer.FatChannel.Title, view, 1140, 900);
        _fatWindow.Closed += (_, _) => _fatWindow = null;
    }

    /// <summary>Eigenes Werkzeugfenster im aktuellen Theme, mittig auf dem Bildschirm des Hauptfensters.</summary>
    private Window OpenToolWindow(string title, UIElement content, int width, int height)
    {
        var root = new Grid { Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Gdl.Background"], Padding = new Thickness(10) };
        root.Children.Add(content);
        var win = new Window { Title = title, Content = root };
        ThemeService.Apply(_mixer.CurrentTheme, root);
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest)?.WorkArea;
        // AppWindow rechnet in Bildschirmpixeln: bei 125 % / 150 % Skalierung entsprechend größer.
        var scale = Root.XamlRoot?.RasterizationScale ?? 1.0;
        int w = (int)(width * scale), h = (int)(height * scale);
        if (area is { } wa && wa.Width > 0)
        {
            w = Math.Min(w, (int)(wa.Width * 0.94));
            h = Math.Min(h, (int)(wa.Height * 0.9));
            win.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2, w, h));
        }
        else
        {
            win.AppWindow.Resize(new Windows.Graphics.SizeInt32(w, h));
        }
        win.Activate();
        return win;
    }

    private void OnWarningsClick(object sender, RoutedEventArgs e)
    {
        if (_mixer.HasWarnings) WarningsButton.Flyout?.ShowAt(WarningsButton);
        else _mixer.ReportMessage("Keine Routing-Warnungen.");
    }

    // --- Panic, Reconnect, Monitor-Quelle --------------------------------------

    private void OnPanicClick(object sender, RoutedEventArgs e)
    {
        _mixer.SetPanic(!_mixer.PanicActive);
        AppLog.Write(_mixer.PanicActive ? "PANIC aktiviert" : "PANIC entsperrt");
    }

    private void RestylePanic()
    {
        var res = Application.Current.Resources;
        var on = _mixer.PanicActive;
        // Immer rot hinterlegt (wie im Entwurf); aktiv zusätzlich mit Warnrahmen und Text "PANIC AKTIV".
        PanicButton.Background = (Microsoft.UI.Xaml.Media.Brush)res["Gdl.MuteActive"];
        PanicButton.BorderBrush = (Microsoft.UI.Xaml.Media.Brush)res[on ? "Gdl.Warning" : "Gdl.MuteActive"];
        PanicButton.BorderThickness = new Thickness(on ? 2 : 1);
        PanicText.Text = on ? "PANIC AKTIV" : "Panic";
        PanicText.Foreground = (Microsoft.UI.Xaml.Media.Brush)res["Gdl.TextPrimary"];
        PanicIcon.Foreground = (Microsoft.UI.Xaml.Media.Brush)res["Gdl.TextPrimary"];
    }

    private async void OnReconnectClick(object sender, RoutedEventArgs e)
    {
        if (_sink is null || _engine is null)
        {
            _mixer.ReportMessage("Keine Verbindung zum Audio-Host (Demo-Modus) – Reconnect nicht möglich.");
            return;
        }
        ReconnectButton.IsEnabled = false;
        _mixer.ReportMessage("Audio wird neu verbunden …");
        try
        {
            var reply = await _sink.ReconnectAsync();
            AppLog.Write("Reconnect: " + (reply.Ok ? "ok" : reply.ErrorCode + " " + reply.ErrorMessage));
            if (reply.Ok)
            {
                await _sink.CommitAsync(_mixer.Session);
                var hello = await _engine.HelloAsync();
                _mixer.SetEngineStatus(true, hello?.SampleRate ?? 0, hello?.BufferFrames ?? 0, hello?.OutputDevice, hello?.InputDevice);
                _mixer.ReportMessage("Audio neu verbunden" + (hello?.OutputDevice is { } d ? $" – Monitor: {d}" : "") + ".");
            }
            else
            {
                _mixer.ReportMessage($"Reconnect fehlgeschlagen: {reply.ErrorMessage} – kein Wechsel auf andere Lautsprecher.");
            }
        }
        catch (Exception ex)
        {
            _mixer.ReportMessage("Reconnect fehlgeschlagen: " + ex.Message);
        }
        finally
        {
            ReconnectButton.IsEnabled = true;
        }
    }

    // Personal / Stream (OBS): unabhängig an/aus – genau wie MON und STR am MAIN-Zug.
    private void OnPersonalClick(object sender, RoutedEventArgs e) => _mixer.SelectListen(false);

    private void OnStreamPreviewClick(object sender, RoutedEventArgs e) => _mixer.SelectListen(true);

    private void OnFaderLayerClick(object sender, RoutedEventArgs e) => _mixer.IsChannelFaderLayer = !_mixer.IsChannelFaderLayer;

    private void RestyleMonitorSource()
    {
        var res = Application.Current.Resources;
        var p = _mixer.MainHearsPersonal;
        var st = _mixer.MainHearsStream;
        PersonalButton.Background = (Microsoft.UI.Xaml.Media.Brush)res[p ? "Gdl.Accent" : "Gdl.FaderTrack"];
        StreamPreviewButton.Background = (Microsoft.UI.Xaml.Media.Brush)res[st ? "Gdl.Accent" : "Gdl.FaderTrack"];
        ((TextBlock)PersonalButton.Content).Foreground = (Microsoft.UI.Xaml.Media.Brush)res[p ? "Gdl.AccentText" : "Gdl.TextSecondary"];
        ((TextBlock)StreamPreviewButton.Content).Foreground = (Microsoft.UI.Xaml.Media.Brush)res[st ? "Gdl.AccentText" : "Gdl.TextSecondary"];
    }

    private void RestyleEngineDot()
    {
        var ok = _mixer.IsEngineConnected && _mixer.EngineStatusText == "Engine: verbunden";
        var brush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[ok ? "Gdl.MeterLow" : "Gdl.Warning"];
        EngineDot.Fill = brush;
        HeaderDot.Fill = brush;
        AudioDot.Fill = brush;
        AudioText.Text = ok ? "Audio: OK" : _mixer.IsDemoMode ? "Audio: Demo" : "Audio: eingeschränkt";
        HeaderStatus.Text = _mixer.IsDemoMode ? "Demo" : !_mixer.IsEngineConnected ? "Disconnected" : ok ? "Connected" : "Limited";
        HeaderStatus.Foreground = brush;
    }

    // --- Layout-Modus -----------------------------------------------------------

    private void OnLayoutEditClick(object sender, RoutedEventArgs e) => _mixer.BeginLayoutEdit();

    private void OnLayoutSaveClick(object sender, RoutedEventArgs e)
    {
        _mixer.SaveLayoutEdit();
        SaveSessionIfChanged();
    }

    private void OnLayoutCancelClick(object sender, RoutedEventArgs e)
    {
        _mixer.CancelLayoutEdit();
        BuildTabBar();
    }

    /// <summary>Fenstergröße an den Bildschirm anpassen und mittig im Arbeitsbereich platzieren.</summary>
    private void PlaceWindow()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 1100;
            presenter.PreferredMinimumHeight = 700;
        }
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest)?.WorkArea;
        if (area is not { } wa || wa.Width <= 0 || wa.Height <= 0)
        {
            AppWindow.Resize(new Windows.Graphics.SizeInt32(1680, 1000));
            return;
        }
        var w = Math.Min(1680, (int)(wa.Width * 0.92));
        var h = Math.Min(1000, (int)(wa.Height * 0.92));
        if (!_settings.StartCentered)
        {
            AppWindow.Resize(new Windows.Graphics.SizeInt32(w, h));
            return;
        }
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2, w, h));
    }

    /// <summary>Verbindung einrichten: hello, Graph übertragen, Meter abonnieren.</summary>
    private void AttachEngine(EngineConnection engine, bool blocking)
    {
        engine.MetersReceived += frame =>
        {
            Interlocked.Exchange(ref _latestFrame, frame);
            // Einmalige Meldung (kann sonst vom nächsten Frame überschrieben werden): direkt an die Oberfläche
            if (frame.Recovered is { } rec) DispatcherQueue.TryEnqueue(() => _ = ShowRecoveredAsync(rec));
            if (frame.VstFaults.Count > 0) { var vf = frame.VstFaults; DispatcherQueue.TryEnqueue(() => _plugins?.ApplyFaults(vf)); }
            if (frame.RecordStopped is { } stopped) DispatcherQueue.TryEnqueue(() =>
            {
                AppLog.Write("Aufnahme: vom Host beendet (" + (stopped.TryGetProperty("reason", out var why) ? why.GetString() : "?") + ")");
                _mixer.SetRecordingSeconds(-1);
                RestyleRecord();
                _ = ShowRecordingResultAsync(stopped, stopped.TryGetProperty("reason", out var rr) ? rr.GetString() : null);
            });
        };
        engine.Diagnostic += AppLog.Write;
        engine.Disconnected += reason => DispatcherQueue.TryEnqueue(() =>
        {
            if (_closing || !ReferenceEquals(engine, _engine)) return;
            AppLog.Write("Verbindung verloren: " + reason);
            _mixer.SetEngineStatus(false);
            _mixer.ReportMessage("Verbindung zum Host verloren: " + reason);
            _ = ReconnectLoopAsync();
        });
        var setup = Task.Run(async () =>
        {
            var hello = await engine.HelloAsync().ConfigureAwait(false);
            var applied = await _sink!.CommitAsync(_mixer.Session).ConfigureAwait(false);
            await engine.SendAsync(EngineProtocol.Request("subscribeMeters")).ConfigureAwait(false);
            return (hello, applied);
        });
        void Finish((EngineHello? hello, EngineReply applied) r)
        {
            if (!r.applied.Ok) _mixer.ReportMessage($"Host lehnt den Graphen ab: {r.applied.ErrorCode} {r.applied.ErrorMessage}");
            _mixer.SetEngineStatus(true, r.hello?.SampleRate ?? 0, r.hello?.BufferFrames ?? 0, r.hello?.OutputDevice, r.hello?.InputDevice);
            // Pads vorladen (auch nach einem Host-Neustart), damit der erste Druck sofort klingt
            if (_soundboard is not null) _ = _soundboard.PreloadAsync();
            if (_plugins is not null) _ = _plugins.SyncAllAsync();
        }
        if (blocking) Finish(setup.GetAwaiter().GetResult());
        else setup.ContinueWith(t => DispatcherQueue.TryEnqueue(() => { if (t.IsCompletedSuccessfully) Finish(t.Result); }));
    }

    /// <summary>Nach Verbindungsverlust alle 2 s neu verbinden; startet den Host neu, wenn er von hier kam.</summary>
    private async Task ReconnectLoopAsync()
    {
        if (_reconnecting) return;
        _reconnecting = true;
        try
        {
            for (int attempt = 1; !_closing; attempt++)
            {
                if (attempt == 3 && _settings.AutoStartHost && !_host.StartedByUs && HostLauncher.FindHost() is not null)
                {
                    _host.Dispose();
                    _host.Start(_settings);
                }
                else if (attempt == 3 && _hostStalled && _host.StartedByUs)
                {
                    // Host läuft, nimmt aber keine Verbindung mehr an (hängt): neu starten.
                    AppLog.Write("Meter-Wächter: Host antwortet nicht – starte Audio-Host neu");
                    _mixer.ReportMessage("Audio-Host hing – wird neu gestartet.");
                    _host.Stop();
                    _host.Start(_settings);
                }
                var conn = await EngineConnection.TryConnectAsync(PipeName(), TimeSpan.FromSeconds(1));
                if (conn is not null)
                {
                    if (_closing) { await conn.DisposeAsync(); return; }
                    var old = _engine;
                    _engine = conn;
                    _sink!.Connection = conn;
                    AttachEngine(conn, blocking: false);
                    if (old is not null) _ = old.DisposeAsync();
                    _hostStalled = false;
                    _mixer.ReportMessage("Wieder mit dem Host verbunden.");
                    return;
                }
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
        }
        finally { _reconnecting = false; }
    }

    private double _cpuLastWall;
    private TimeSpan _cpuLastTotal;

    /// <summary>CPU-Last von gdl-host + Oberfläche (Anteil aller Kerne), einmal pro Sekunde.</summary>
    private void UpdateCpu(double now)
    {
        if (now - _cpuLastWall < 1.0) return;
        var total = TimeSpan.Zero;
        try
        {
            using (var me = Process.GetCurrentProcess()) total += me.TotalProcessorTime;
            foreach (var p in Process.GetProcessesByName("gdl-host")) using (p) total += p.TotalProcessorTime;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { return; }
        if (_cpuLastWall > 0)
        {
            var pct = (total - _cpuLastTotal).TotalSeconds / ((now - _cpuLastWall) * Environment.ProcessorCount) * 100;
            CpuText.Text = $"CPU: {Math.Max(0, pct):0.0} %";
        }
        _cpuLastWall = now;
        _cpuLastTotal = total;
    }

    /// <summary>Hänger-Diagnose: protokolliert UI-Takte, die länger als 150 ms dauern.</summary>
    private static void Timed(string what, Action a)
    {
        var t0 = Stopwatch.GetTimestamp();
        a();
        var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        if (ms > 150) AppLog.Write($"LANGSAM: {what} {ms:0} ms");
    }

    private void OnMeterTick()
    {
        var now = _clock.Elapsed.TotalSeconds;
        var c0 = Stopwatch.GetTimestamp();
        UpdateCpu(now);
        var cpuMs = Stopwatch.GetElapsedTime(c0).TotalMilliseconds;
        if (cpuMs > 150) AppLog.Write($"LANGSAM: CPU-Anzeige {cpuMs:0} ms");
        var dt = Math.Clamp(now - _lastTick, 0.001, 0.25);
        _lastTick = now;
        if (_demoMeters is not null)
        {
            _mixer.ApplyMeters(_demoMeters.Frame(now), dt);
        }
        else if (_mixer.IsEngineConnected)
        {
            // Nur echte Engine-Pegel; ohne neuen Frame bleibt die Anzeige stehen.
            if (Interlocked.Exchange(ref _latestFrame, null) is { } frame)
            {
                _mixer.SetAudioState(frame.Audio);
                _mixer.ApplyMeters(frame.Peaks, dt);
                _mixer.ApplyReduction(frame.Reduction, dt);
                _mixer.ApplyLoudness(frame.Loudness, dt);
                _soundboard?.ApplyState(frame.Soundboard);
                _mixer.SetRecordingSeconds(frame.RecordingSeconds, frame.RecordSecondsLeft);
                WatchDiskSpace(frame.RecordSecondsLeft);
                if (frame.Converting != _lastConverting)
                {
                    if (frame.Converting == 0 && _lastConverting > 0) _mixer.ReportMessage("Umwandlung fertig – die Aufnahme liegt im Aufnahme-Ordner.");
                    else if (frame.Converting > 0) _mixer.ReportMessage($"Aufnahme wird umgewandelt … noch {frame.Converting} Datei(en).");
                    _lastConverting = frame.Converting;
                }
            }
        }
        else
        {
            _mixer.ApplyMeters(NoMeters, dt);  // Verbindung weg: Meter fallen ab
        }
        WatchMeters(now);
        MidiFeedbackTick(now);
        MeterClock.Raise();
    }

    // Meter-Wächter: Kommen bei bestehender Verbindung 5 s lang keine Pegel, hängt die Verbindung oder der
    // Host. Dann neu verbinden (ReconnectLoopAsync startet einen hängenden Host notfalls neu), statt dass
    // die Anzeige für immer stehen bleibt, während der Ton weiterläuft.
    private EngineConnection? _wdEngine;
    private long _wdFrames = -1;
    private double _wdSince;

    private void WatchMeters(double now)
    {
        var eng = _engine;
        if (eng is null || !_mixer.IsEngineConnected || _demoMeters is not null || _reconnecting)
        {
            _wdEngine = null;
            return;
        }
        var n = eng.MeterFrames;
        if (!ReferenceEquals(eng, _wdEngine) || n != _wdFrames)
        {
            _wdEngine = eng;
            _wdFrames = n;
            _wdSince = now;
            return;
        }
        if (now - _wdSince < 5) return;
        AppLog.Write($"Meter-Wächter: seit {now - _wdSince:0} s keine Pegel vom Host (offen: {eng.PendingCount}) – verbinde neu");
        _wdSince = now;
        _hostStalled = true;
        eng.Abort("Host liefert keine Pegel mehr");
    }

    private bool _hostStalled;

    private void SaveSettings()
    {
        try { SettingsStore.Save(SettingsStore.DefaultPath, _settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _mixer.ReportMessage("Einstellungen konnten nicht gespeichert werden: " + ex.Message);
        }
    }

    private void SaveSessionIfChanged()
    {
        var json = SessionStore.Serialize(_mixer.Session);
        if (json == _savedSessionJson) return;
        try
        {
            AtomicJsonFile.Write(SessionStore.DefaultPath, json);
            _savedSessionJson = json;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _mixer.ReportMessage("Sitzung konnte nicht gespeichert werden: " + ex.Message);
        }
    }

    private bool _settingsOpen;

    private void OnSettingsClick(object sender, RoutedEventArgs e) => OpenSettings("audio");

    /// <summary>Einstellungen auf einem bestimmten Bereich öffnen (z. B. aus dem Tools-Menü).</summary>
    private async void OpenSettings(string page)
    {
        if (_settingsOpen) { AppLog.Write("Einstellungen: bereits offen, Klick ignoriert"); return; }
        _settingsOpen = true;
        try { await ShowSettingsAsync(page); }
        catch (Exception ex)
        {
            AppLog.Write("Einstellungen: Fehler " + ex);
            _mixer.ReportMessage("Einstellungen konnten nicht geöffnet werden: " + ex.Message);
        }
        finally { _settingsOpen = false; }
    }

    // Quellenauswahl am Kanalzug: aktuelle Programme und Geräte vom Host.
    private async Task<SourceCatalog?> LoadSourcesAsync()
    {
        var engine = _engine;
        if (engine is null || !_mixer.IsEngineConnected) return null;
        try
        {
            var r = await engine.SendAsync(EngineProtocol.Request("listSources"), TimeSpan.FromSeconds(5));
            if (!r.Ok)
            {
                AppLog.Write($"Quellen: listSources {r.ErrorCode} {r.ErrorMessage}");
                return null;
            }
            return SourceCatalog.Parse(r.Root);
        }
        catch (Exception ex)
        {
            AppLog.Write("Quellen: Fehler " + ex.Message);
            return null;
        }
    }

    private async Task ShowSettingsAsync(string page = "audio")
    {
        AppLog.Write("Einstellungen: öffnen");
        var vm = new SettingsViewModel(_settings);
        var engine = _engine;
        if (engine is not null && _mixer.IsEngineConnected)
        {
            var list = await engine.SendAsync(EngineProtocol.Request("listDevices"));
            AppLog.Write($"Einstellungen: listDevices ok={list.Ok} {list.ErrorCode}");
            if (list.Ok)
            {
                var (render, capture) = DeviceListParser.Parse(list.Root);
                vm.LoadDevices(render, capture);
                _settingsRenderDevices = render.Select(d => d.Name).ToList();
            }
            else vm.DeviceStatus = "Geräteliste nicht verfügbar: " + list.ErrorMessage;
        }
        else if (_demoMeters is not null)
        {
            vm.DeviceStatus = "Demo-Modus: kein Host verbunden. Die Auswahl wird beim nächsten Hoststart verwendet.";
        }

        var dialog = new SettingsDialog(vm, page) { XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme, OwnerHwnd = WinRT.Interop.WindowNative.GetWindowHandle(this) };
        dialog.FitTo(Root.ActualWidth, Root.ActualHeight);
        var live = BuildLiveSection();
        var obs = BuildObsSection();
        var start = BuildStartSection();
        var midi = BuildMidiSection();
        var update = BuildUpdateSection();
        dialog.SetPageContent("update", update.Content);
        dialog.SetPageContent("midi", midi.Content);
        dialog.SetPageContent("live", live.Content);
        dialog.SetPageContent("obs", obs.Content);
        dialog.SetPageContent("start", start.Content);
        AppLog.Write("Einstellungen: Dialog anzeigen");
        var result = await dialog.ShowAsync();
        live.Closed();
        midi.Closed();
        AppLog.Write("Einstellungen: Ergebnis " + result);
        if (result != ContentDialogResult.Primary) return;

        var audioChanged = vm.AudioChanged();
        var updated = vm.ToSettings();
        var previous = _settings;
        // Live, OBS und Start schreiben direkt in _settings (updated ist eine Kopie der bisherigen Werte).
        _settings = updated;
        if (_soundboard is not null) _settings.Soundboard = _soundboard.Settings;  // Pads gehören dem Soundboard-Fenster
        try { live.Apply(); obs.Apply(); start.Apply(); midi.Apply(); update.Apply(); }
        catch (Exception ex) { AppLog.Write("Einstellungen: Bereich übernehmen " + ex.Message); _mixer.ReportMessage("Teil der Einstellungen nicht übernommen: " + ex.Message); }
        if (_mixer.CurrentTheme.Id != updated.ThemeId) _mixer.CurrentTheme = ThemeCatalog.Find(updated.ThemeId);
        _mixer.ApplyMeterSettings(updated.MeterDecayDbPerSecond, updated.PeakHoldSeconds);
        _mixer.SubButtonCount = updated.SubButtonCount;
        SaveSettings();

        if (!audioChanged) return;
        if (engine is null || !_mixer.IsEngineConnected)
        {
            _mixer.ReportMessage("Audiogeräte gespeichert – sie gelten beim nächsten Hoststart.");
            return;
        }
        _mixer.ReportMessage("Wechsle Audiogeräte …");
        var r = await engine.SendAsync(vm.SetDevicesRequest(), TimeSpan.FromSeconds(10));
        AppLog.Write($"Einstellungen: setDevices ok={r.Ok} {r.ErrorCode} {r.ErrorMessage}");
        if (!r.Ok)
        {
            // Host ist bei der alten Auswahl geblieben – Einstellungen entsprechend zurücksetzen.
            _settings.OutputDeviceId = previous.OutputDeviceId;
            _settings.InputDeviceId = previous.InputDeviceId;
            _settings.InputDeviceName = previous.InputDeviceName;
            _settings.BufferMs = previous.BufferMs;
            SaveSettings();
            _mixer.ReportMessage($"Gerätewechsel fehlgeschlagen: {r.ErrorMessage}");
            return;
        }
        var hello = await engine.HelloAsync();
        _mixer.SetEngineStatus(true, hello?.SampleRate ?? 0, hello?.BufferFrames ?? 0, hello?.OutputDevice, hello?.InputDevice);
        _mixer.ReportMessage("Audiogeräte gewechselt.");
    }

    // --- Reiterleiste ------------------------------------------------------------

    private readonly List<Action> _tabStylers = [];

    // Reiter als eigene "Pillen" (Border statt Button): keine Zustände des Button-Templates,
    // die Hervorhebung des aktiven Reiters ist damit immer eindeutig.
    private void BuildTabBar()
    {
        TabBar.Children.Clear();
        _tabStylers.Clear();
        foreach (var tab in _mixer.Tabs)
        {
            var t = tab;
            var text = new TextBlock { Text = t.Name, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            FontIcon? icon = null;
            if (t.IsCustom)
            {
                icon = new FontIcon { Glyph = "\uE8A9", FontSize = 11 };
                content.Children.Add(icon);
            }
            content.Children.Add(text);
            var pill = new Border
            {
                Child = content,
                Padding = new Thickness(12, 5, 12, 5),
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(1),
                IsTabStop = true,
            };
            AutomationProperties.SetName(pill, "Reiter " + t.Name);
            var hover = false;
            void Style()
            {
                var res = Application.Current.Resources;
                var selected = ReferenceEquals(_mixer.CurrentTab, t);
                var fg = (Microsoft.UI.Xaml.Media.Brush)res[selected ? "Gdl.AccentText" : "Gdl.TextPrimary"];
                pill.Background = (Microsoft.UI.Xaml.Media.Brush)res[selected ? "Gdl.Accent" : hover ? "Gdl.Border" : "Gdl.SurfaceRaised"];
                pill.BorderBrush = (Microsoft.UI.Xaml.Media.Brush)res[selected ? "Gdl.Accent" : "Gdl.Border"];
                text.Foreground = fg;
                if (icon is not null) icon.Foreground = fg;
                text.Text = t.Name;
            }
            _tabStylers.Add(Style);
            Style();
            t.PropertyChanged += (_, _) => Style();
            pill.PointerEntered += (_, _) => { hover = true; Style(); };
            pill.PointerExited += (_, _) => { hover = false; Style(); };
            pill.Tapped += (_, _) => _mixer.CurrentTab = t;
            pill.KeyDown += (_, e) =>
            {
                if (e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Space) { _mixer.CurrentTab = t; e.Handled = true; }
            };
            if (t.Model is { } model)
            {
                ToolTipService.SetToolTip(pill, "Eigener Reiter · Rechtsklick: umbenennen, Kanäle wählen, verschieben, löschen");
                pill.RightTapped += (s, e) => { ShowTabMenu(model, (FrameworkElement)s); e.Handled = true; };
            }
            TabBar.Children.Add(pill);
        }
    }

    private void RestyleTabs()
    {
        foreach (var style in _tabStylers) style();
        var cur = _mixer.CurrentTab;
        ViewHint.Text = cur is null || ReferenceEquals(cur, _mixer.Tabs.FirstOrDefault()) ? "" : "Ansicht: " + cur.Name;
    }

    // --- Tools-Menü: nur Werkzeuge (Ansicht, Aufnahme, Routing, Sends on Fader, Rückgängig). Alle Einstellungen liegen in den Einstellungen. ---

    private void OnResetClipsClick(object sender, RoutedEventArgs e) => _mixer.ResetAllClips();

    private void OnToolsClick(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };

        var view = new MenuFlyoutSubItem { Text = "Ansicht", Icon = new FontIcon { Glyph = "\uE8A9" } };
        foreach (var tab in _mixer.Tabs)
        {
            var t = tab;
            var item = new ToggleMenuFlyoutItem { Text = t.Name, IsChecked = ReferenceEquals(_mixer.CurrentTab, t) };
            item.Click += (_, _) => _mixer.CurrentTab = t;
            view.Items.Add(item);
        }
        view.Items.Add(new MenuFlyoutSeparator());
        var addTab = new MenuFlyoutItem { Text = "Neuer Reiter", Icon = new FontIcon { Glyph = "\uE710" } };
        addTab.Click += (_, _) => _mixer.AddTabCommand.Execute(null);
        view.Items.Add(addTab);
        if (_mixer.CurrentTab?.Model is { } custom)
        {
            var edit = new MenuFlyoutItem { Text = $"Reiter „{custom.Name}“ bearbeiten …", Icon = new FontIcon { Glyph = "\uE70F" } };
            edit.Click += (_, _) => ShowTabMenu(custom, ToolsButton);
            view.Items.Add(edit);
        }
        menu.Items.Add(view);
        menu.Items.Add(new MenuFlyoutSeparator());

        var show = new MenuFlyoutItem
        {
            Text = _mixer.HiddenCount > 0 ? $"Kanäle anzeigen / ausblenden … ({_mixer.HiddenCount} ausgeblendet)" : "Kanäle anzeigen / ausblenden …",
            Icon = new FontIcon { Glyph = "\uE7B3" },
        };
        show.Click += async (_, _) => await ShowChannelVisibilityAsync();
        menu.Items.Add(show);
        menu.Items.Add(new MenuFlyoutSeparator());

        var clips = new MenuFlyoutItem { Text = _mixer.AnyClip ? $"Alle Clip-Anzeigen zurücksetzen ({_mixer.ClipCount})" : "Alle Clip-Anzeigen zurücksetzen", Icon = new FontIcon { Glyph = "\uE72C" } };
        clips.KeyboardAcceleratorTextOverride = "F9";
        clips.Click += (_, _) => _mixer.ResetAllClips();
        menu.Items.Add(clips);
        menu.Items.Add(new MenuFlyoutSeparator());

        var rec = new MenuFlyoutSubItem { Text = "Aufnahme (Mehrspur)", Icon = new FontIcon { Glyph = "\uE7C8" } };
        var armMics = new MenuFlyoutItem { Text = "Alle Mikrofone scharf schalten" };
        armMics.Click += (_, _) => { foreach (var s in _mixer.AllStrips.Where(x => x.Model.Role.StartsWith("mic", StringComparison.Ordinal))) s.RecordArm = true; };
        var armNone = new MenuFlyoutItem { Text = "Alle Spuren entschärfen" };
        armNone.Click += (_, _) => { foreach (var s in _mixer.AllStrips.Where(x => x.RecordArm)) s.RecordArm = false; };
        var openRec = new MenuFlyoutItem { Text = $"Aufnahme-Ordner öffnen ({_settings.RecordingFolder})" };
        openRec.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(_settings.RecordingFolder);
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_settings.RecordingFolder}\"") { UseShellExecute = true });
            }
            catch (Exception ex) { _mixer.ReportMessage("Ordner nicht verfügbar: " + ex.Message); }
        };
        var marker = new MenuFlyoutItem { Text = "Marker setzen", IsEnabled = _mixer.IsRecording, Icon = new FontIcon { Glyph = "\uE7C1" } };
        marker.KeyboardAcceleratorTextOverride = "Strg+Alt+K";
        marker.Click += (_, _) => _ = AddMarkerAsync();
        rec.Items.Add(marker);
        var recSettings = new MenuFlyoutItem { Text = "Format, Speicherort und Abgriff … (Einstellungen)", Icon = new FontIcon { Glyph = "\uE713" } };
        recSettings.Click += (_, _) => OpenSettings("recording");
        rec.Items.Add(armMics);
        rec.Items.Add(armNone);
        rec.Items.Add(new MenuFlyoutSeparator());
        rec.Items.Add(openRec);
        rec.Items.Add(recSettings);
        menu.Items.Add(rec);
        menu.Items.Add(new MenuFlyoutSeparator());

        var board = new MenuFlyoutItem { Text = "Soundboard (Pads) …", Icon = new FontIcon { Glyph = "\uE8A9" } };
        board.Click += (_, _) => OpenSoundboard();
        menu.Items.Add(board);
        var fat = new MenuFlyoutItem { Text = "Fat Channel des gewählten Kanals", Icon = new FontIcon { Glyph = "\uE9E9" } };
        fat.Click += OnFatChannelClick;
        menu.Items.Add(fat);
        var routing = new MenuFlyoutItem { Text = "Routing-Matrix", Icon = new FontIcon { Glyph = "\uE8B9" } };
        routing.Click += OnRoutingClick;
        menu.Items.Add(routing);
        var warn = new MenuFlyoutItem { Text = _mixer.HasWarnings ? $"Routing-Warnungen ({_mixer.WarningCountText})" : "Routing-Warnungen (keine)", Icon = new FontIcon { Glyph = "\uE7BA" } };
        warn.Click += OnWarningsClick;
        menu.Items.Add(warn);
        var sends = new MenuFlyoutSubItem { Text = "Sends on Fader", Icon = new FontIcon { Glyph = "\uE9E9" } };
        foreach (var bus in _mixer.Buses.Where(b => _mixer.EnterSendsOnFaderCommand.CanExecute(b)))
        {
            var b = bus;
            var item = new MenuFlyoutItem { Text = b.Name };
            item.Click += (_, _) => _mixer.EnterSendsOnFaderCommand.Execute(b);
            sends.Items.Add(item);
        }
        if (_mixer.IsSendsOnFader)
        {
            var exit = new MenuFlyoutItem { Text = "Sends on Fader beenden" };
            exit.Click += (_, _) => _mixer.ExitSendsOnFaderCommand.Execute(null);
            sends.Items.Add(new MenuFlyoutSeparator());
            sends.Items.Add(exit);
        }
        menu.Items.Add(sends);
        menu.Items.Add(new MenuFlyoutSeparator());

        var undo = new MenuFlyoutItem { Text = "Rückgängig" + (_mixer.Undo.UndoDescription is { } u ? $": {u}" : ""), IsEnabled = _mixer.UndoCommand.CanExecute(null), Icon = new FontIcon { Glyph = "\uE7A7" } };
        undo.KeyboardAcceleratorTextOverride = "Strg+Z";
        undo.Click += (_, _) => _mixer.UndoCommand.Execute(null);
        var redo = new MenuFlyoutItem { Text = "Wiederholen" + (_mixer.Undo.RedoDescription is { } r ? $": {r}" : ""), IsEnabled = _mixer.RedoCommand.CanExecute(null), Icon = new FontIcon { Glyph = "\uE7A6" } };
        redo.KeyboardAcceleratorTextOverride = "Strg+Y";
        redo.Click += (_, _) => _mixer.RedoCommand.Execute(null);
        menu.Items.Add(undo);
        menu.Items.Add(redo);
        menu.Items.Add(new MenuFlyoutSeparator());
        var midiItem = new MenuFlyoutItem { Text = "MIDI-Controller zuordnen … (Einstellungen)", Icon = new FontIcon { Glyph = "\uEC4F" } };
        midiItem.Click += (_, _) => OpenSettings("midi");
        menu.Items.Add(midiItem);
        var settings = new MenuFlyoutItem { Text = "Einstellungen …", Icon = new FontIcon { Glyph = "\uE713" } };
        settings.Click += (_, _) => OpenSettings("audio");
        menu.Items.Add(settings);
        var about = new MenuFlyoutItem { Text = "Über GameDeLux Audio System", Icon = new FontIcon { Glyph = "\uE946" } };
        about.Click += (_, _) => OpenSettings("about");
        menu.Items.Add(about);
        menu.ShowAt(ToolsButton);
    }

    /// <summary>Dialog „Kanäle anzeigen“: Häkchen = sichtbar, nach Bereichen gruppiert. Nur Anzeige, Audio läuft weiter.</summary>
    private async Task ShowChannelVisibilityAsync()
    {
        var boxes = new Dictionary<Guid, CheckBox>();
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(new TextBlock
        {
            Text = "Häkchen = im Pult sichtbar. Ausgeblendete Kanäle laufen ganz normal weiter (Ton, Routing, Pegel).",
            TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(0, 0, 0, 8),
        });
        string Area(StripViewModel s) => s.Kind switch
        {
            GdlStudio.Core.Session.StripKind.Input => GdlStudio.Core.Session.GasRoles.AreaOf(s.Model) == GdlStudio.Core.Session.StripArea.HardwareInput ? "Hardware Inputs" : "Virtual Inputs",
            GdlStudio.Core.Session.StripKind.Subgroup => "Subgroups",
            GdlStudio.Core.Session.StripKind.Aux => "AUX-Busse",
            GdlStudio.Core.Session.StripKind.Fx => "FX",
            GdlStudio.Core.Session.StripKind.Vca => "VCA",
            _ => "Ausgänge (Control Room)",
        };
        foreach (var group in _mixer.AllStrips.Where(x => !x.IsControlRoomMain).GroupBy(Area))
        {
            panel.Children.Add(new TextBlock { Text = group.Key.ToUpperInvariant(), FontWeight = Microsoft.UI.Text.FontWeights.Bold, FontSize = 12, Margin = new Thickness(0, 10, 0, 2) });
            var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 180 };
            foreach (var s in group)
            {
                var cb = new CheckBox { Content = s.Name, IsChecked = !s.Model.Hidden, MinWidth = 0 };
                boxes[s.Id] = cb;
                grid.Children.Add(cb);
            }
            panel.Children.Add(grid);
        }
        var all = new Button { Content = "Alle einblenden", Margin = new Thickness(0, 12, 0, 0) };
        all.Click += (_, _) => { foreach (var cb in boxes.Values) cb.IsChecked = true; };
        panel.Children.Add(all);
        var dlg = new ContentDialog
        {
            Title = "Kanäle anzeigen / ausblenden",
            Content = new ScrollViewer { Content = panel, MaxHeight = 560 },
            PrimaryButtonText = "Übernehmen",
            CloseButtonText = "Abbrechen",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Root.XamlRoot,
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        _mixer.SetHiddenMany(boxes.ToDictionary(kv => kv.Key, kv => kv.Value.IsChecked != true));
        AppLog.Write($"Sichtbarkeit geändert: {_mixer.HiddenCount} Kanäle ausgeblendet");
    }

    /// <summary>Strg+Z / Strg+Y (nicht in Textfeldern – dort gilt das Rückgängig des Felds).</summary>
    private void AddUndoAccelerators()
    {
        void Add(Windows.System.VirtualKey key, Action action)
        {
            var acc = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = key, Modifiers = Windows.System.VirtualKeyModifiers.Control };
            acc.Invoked += (_, a) =>
            {
                if (Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox) return;
                action();
                a.Handled = true;
            };
            Root.KeyboardAccelerators.Add(acc);
        }
        Add(Windows.System.VirtualKey.Z, () => { if (_mixer.UndoCommand.CanExecute(null)) _mixer.UndoCommand.Execute(null); });
        Add(Windows.System.VirtualKey.Y, () => { if (_mixer.RedoCommand.CanExecute(null)) _mixer.RedoCommand.Execute(null); });
        // F9: alle Clip-Anzeigen im Studio zurücksetzen
        var clip = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.F9 };
        clip.Invoked += (_, a) => { _mixer.ResetAllClips(); a.Handled = true; };
        Root.KeyboardAccelerators.Add(clip);
    }

    private void ShowTabMenu(GdlStudio.Core.Session.MixerTabModel tab, FrameworkElement anchor)
    {
        var menu = new MenuFlyout();
        var rename = new MenuFlyoutItem { Text = "Umbenennen …", Icon = new FontIcon { Glyph = "\uE8AC" } };
        rename.Click += async (_, _) =>
        {
            var name = await AskTextAsync("Reiter umbenennen", "Name", tab.Name, "Umbenennen");
            if (name is not null) _mixer.RenameTab(tab, name);
        };
        menu.Items.Add(rename);

        var channels = new MenuFlyoutSubItem { Text = "Kanäle", Icon = new FontIcon { Glyph = "\uE8FD" } };
        foreach (var group in _mixer.AllStrips.GroupBy(x => x.KindLabel))
        {
            var sub = new MenuFlyoutSubItem { Text = group.Key };
            foreach (var strip in group)
            {
                var st = strip;
                var item = new ToggleMenuFlyoutItem { Text = st.Name, IsChecked = _mixer.IsInTab(tab, st) };
                item.Click += (_, _) => _mixer.SetStripInTab(tab, st, item.IsChecked);
                sub.Items.Add(item);
            }
            channels.Items.Add(sub);
        }
        menu.Items.Add(channels);

        var index = _mixer.Session.Tabs.IndexOf(tab);
        var left = new MenuFlyoutItem { Text = "Nach links", Icon = new FontIcon { Glyph = "\uE72B" }, IsEnabled = index > 0 };
        left.Click += (_, _) => _mixer.MoveTab(tab, -1);
        var right = new MenuFlyoutItem { Text = "Nach rechts", Icon = new FontIcon { Glyph = "\uE72A" }, IsEnabled = index < _mixer.Session.Tabs.Count - 1 };
        right.Click += (_, _) => _mixer.MoveTab(tab, +1);
        menu.Items.Add(left);
        menu.Items.Add(right);
        menu.Items.Add(new MenuFlyoutSeparator());
        var delete = new MenuFlyoutItem { Text = "Reiter löschen", Icon = new FontIcon { Glyph = "\uE74D" } };
        delete.Click += (_, _) =>
        {
            _mixer.RemoveTab(tab);
            _mixer.ReportMessage($"Reiter „{tab.Name}“ gelöscht – Rückgängig holt ihn zurück. Kanäle und Audio bleiben unverändert.");
        };
        menu.Items.Add(delete);
        menu.ShowAt(anchor);
    }

    /// <summary>Einfacher Eingabedialog; null bei Abbruch oder leerer Eingabe.</summary>
    private async Task<string?> AskTextAsync(string title, string header, string value, string primary)
    {
        var box = new TextBox { Header = header, Text = value, MinWidth = 320 };
        box.Loaded += (_, _) => { box.Focus(FocusState.Programmatic); box.SelectAll(); };
        var dialog = new ContentDialog
        {
            Title = title,
            Content = box,
            PrimaryButtonText = primary,
            CloseButtonText = "Abbrechen",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Root.XamlRoot,
            RequestedTheme = Root.RequestedTheme,
        };
        var result = await dialog.ShowAsync();
        var text = box.Text.Trim();
        return result == ContentDialogResult.Primary && text.Length > 0 ? text : null;
    }

    // --- Profile -----------------------------------------------------------------

    private void OnProfileClick(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout();
        var save = new MenuFlyoutItem { Text = $"Speichern („{_mixer.ProfileName}“)", Icon = new FontIcon { Glyph = "\uE74E" } };
        save.Click += (_, _) => SaveProfile(_mixer.ProfileName);
        var saveAs = new MenuFlyoutItem { Text = "Speichern unter …", Icon = new FontIcon { Glyph = "\uE792" } };
        saveAs.Click += async (_, _) =>
        {
            var name = await AskTextAsync("Profil speichern", "Profilname", _mixer.ProfileName, "Speichern");
            if (name is not null) SaveProfile(name);
        };
        menu.Items.Add(save);
        menu.Items.Add(saveAs);

        var load = new MenuFlyoutSubItem { Text = "Laden", Icon = new FontIcon { Glyph = "\uE8E5" } };
        IReadOnlyList<ProfileInfo> profiles;
        try { profiles = ProfileStore.List(ProfileStore.DefaultDirectory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { profiles = []; }
        foreach (var p in profiles)
        {
            var info = p;
            var item = new MenuFlyoutItem { Text = (info.Name == _mixer.ProfileName ? "✓ " : "") + info.Name };
            item.Click += (_, _) => LoadProfileFile(info.Path, imported: false);
            load.Items.Add(item);
        }
        if (profiles.Count == 0) load.Items.Add(new MenuFlyoutItem { Text = "Noch keine gespeicherten Profile", IsEnabled = false });
        menu.Items.Add(load);
        var delete = new MenuFlyoutSubItem { Text = "Löschen", Icon = new FontIcon { Glyph = "\uE74D" }, IsEnabled = profiles.Count > 0 };
        foreach (var p in profiles)
        {
            var info = p;
            var item = new MenuFlyoutItem { Text = info.Name + (info.Name == _mixer.ProfileName ? " (gerade geladen)" : "") };
            item.Click += async (_, _) => await DeleteProfileAsync(info);
            delete.Items.Add(item);
        }
        menu.Items.Add(delete);
        menu.Items.Add(new MenuFlyoutSeparator());

        var export = new MenuFlyoutItem { Text = "Exportieren (Datei zum Weitergeben) …", Icon = new FontIcon { Glyph = "\uEDE1" } };
        export.Click += async (_, _) => await ExportProfileAsync();
        var import = new MenuFlyoutItem { Text = "Importieren …", Icon = new FontIcon { Glyph = "\uE8B5" } };
        import.Click += async (_, _) => await ImportProfileAsync();
        menu.Items.Add(export);
        menu.Items.Add(import);
        menu.Items.Add(new MenuFlyoutSeparator());
        var folder = new MenuFlyoutItem { Text = "Profilordner öffnen", Icon = new FontIcon { Glyph = "\uE838" } };
        folder.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(ProfileStore.DefaultDirectory);
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{ProfileStore.DefaultDirectory}\"") { UseShellExecute = true });
            }
            catch (Exception ex) { _mixer.ReportMessage("Profilordner nicht zu öffnen: " + ex.Message); }
        };
        menu.Items.Add(folder);
        var reset = new MenuFlyoutItem { Text = "Auf Standard zurücksetzen …", Icon = new FontIcon { Glyph = "\uE777" } };
        reset.Click += async (_, _) =>
        {
            if (!await ConfirmAsync("Auf Standard zurücksetzen?",
                    "Kanäle, Routing, Pegel und eigene Reiter werden auf den Standard gesetzt. Gespeicherte Profile bleiben erhalten. " +
                    "Tipp: vorher „Speichern unter …“.", "Zurücksetzen")) return;
            var fresh = DefaultSession.Create();
            ApplyProfileToMixer(fresh, "Standard geladen.");
        };
        menu.Items.Add(reset);
        menu.ShowAt(ProfileButton);
    }

    private async Task<bool> ConfirmAsync(string title, string text, string primary)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 },
            PrimaryButtonText = primary,
            CloseButtonText = "Abbrechen",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Root.XamlRoot,
            RequestedTheme = Root.RequestedTheme,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task DeleteProfileAsync(ProfileInfo info)
    {
        var active = info.Name == _mixer.ProfileName;
        if (!await ConfirmAsync($"Profil „{info.Name}“ löschen?",
                "Das Profil verschwindet aus der Liste. Die Datei wird in den Unterordner „Gelöscht“ im Profilordner verschoben und lässt sich dort zurückholen."
                + (active ? " Deine aktuelle Einstellung im Mixer bleibt, wie sie ist." : ""), "Löschen")) return;
        try
        {
            var moved = ProfileStore.Delete(info.Path);
            AppLog.Write($"Profil gelöscht: {info.Path} → {moved}");
            _mixer.ReportMessage($"Profil „{info.Name}“ gelöscht (liegt in „{ProfileStore.TrashFolder}“).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _mixer.ReportMessage("Profil konnte nicht gelöscht werden: " + ex.Message);
        }
    }

    private void SaveProfile(string name)
    {
        try
        {
            var path = ProfileStore.Save(ProfileStore.DefaultDirectory, name, _mixer.Session);
            _mixer.NotifyProfileName();
            SaveSessionIfChanged();
            AppLog.Write("Profil gespeichert: " + path);
            _mixer.ReportMessage($"Profil „{name}“ gespeichert.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _mixer.ReportMessage("Profil konnte nicht gespeichert werden: " + ex.Message);
        }
    }

    private void LoadProfileFile(string path, bool imported)
    {
        var profile = ProfileStore.Load(path);
        if (profile is null)
        {
            _mixer.ReportMessage("Profil ist beschädigt oder ungültig und wurde nicht geladen – die aktuelle Einrichtung bleibt.");
            return;
        }
        ProfileStore.PrepareImported(profile);
        ApplyProfileToMixer(profile, imported
            ? $"Profil „{profile.ProfileName}“ importiert. Programme und Geräte, die es hier nicht gibt, bleiben still, bis sie da sind."
            : $"Profil „{profile.ProfileName}“ geladen.");
        if (imported)
        {
            // Importiertes Profil gleich in die eigene Liste übernehmen.
            try { ProfileStore.Save(ProfileStore.DefaultDirectory, profile.ProfileName, _mixer.Session); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { AppLog.Write("Import: Kopie nicht gespeichert " + ex.Message); }
        }
    }

    private void ApplyProfileToMixer(GdlStudio.Core.Session.SessionModel profile, string message)
    {
        _mixer.ApplyProfile(profile);
        BusSelector.SelectedIndex = 0;
        SaveSessionIfChanged();
        AppLog.Write("Profil übernommen: " + profile.ProfileName);
        _mixer.ReportMessage(message);
    }

    private async Task ExportProfileAsync()
    {
        var picker = new Windows.Storage.Pickers.FileSavePicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
            SuggestedFileName = Path.GetFileNameWithoutExtension(ProfileStore.FileNameFor(_mixer.ProfileName)),
        };
        picker.FileTypeChoices.Add("GDL-Audio-Studio-Profil", [ProfileStore.Extension]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var file = await picker.PickSaveFileAsync();
        if (file is null) return;
        try
        {
            ProfileStore.Export(file.Path, _mixer.Session);
            AppLog.Write("Profil exportiert: " + file.Path);
            _mixer.ReportMessage($"Profil exportiert: {file.Name} – die Datei kannst du weitergeben.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _mixer.ReportMessage("Export fehlgeschlagen: " + ex.Message);
        }
    }

    private async Task ImportProfileAsync()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(ProfileStore.Extension);
        picker.FileTypeFilter.Add(".json");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;
        if (!await ConfirmAsync("Profil importieren?",
                $"„{file.Name}“ ersetzt die aktuelle Einrichtung (Kanäle, Routing, Pegel, Reiter). Speichere sie vorher, wenn du sie behalten willst.",
                "Importieren")) return;
        LoadProfileFile(file.Path, imported: true);
    }
}
