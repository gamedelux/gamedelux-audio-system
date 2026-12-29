using GdlStudio.App.Services;
using Microsoft.UI.Xaml;

namespace GdlStudio.App;

public partial class App : Application
{
    private MainWindow? _window;
    private Mutex? _instance;
    private EventWaitHandle? _showEvent, _exitEvent;

    /// <summary>Signale zwischen Instanzen und von Skripten: „zeigen“ und „sauber beenden“.</summary>
    public const string ShowEventName = @"Local\GdlAudioStudio.Show", ExitEventName = @"Local\GdlAudioStudio.Exit";

    public App()
    {
        InitializeComponent();
        AppLog.Write("Start " + typeof(App).Assembly.GetName().Version);
        UnhandledException += (_, e) =>
        {
            AppLog.Write("UNBEHANDELT: " + e.Exception);
            e.Handled = true;  // protokollieren statt Absturz ohne Spur
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Write("Task-Fehler: " + e.Exception);
            e.SetObserved();
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Nur eine GAS-Instanz: ein zweiter Start (Verknüpfung, Autostart) holt die laufende nach vorn.
        _instance = new Mutex(true, @"Local\GdlAudioStudio.Instance", out var first);
        if (!first)
        {
            AppLog.Write("GAS läuft schon – hole es nach vorn");
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); }
            catch (WaitHandleCannotBeOpenedException) { }
            Exit();
            return;
        }
        var tray = Environment.GetCommandLineArgs().Any(a => string.Equals(a, WindowsAutostart.TrayArgument, StringComparison.OrdinalIgnoreCase));
        AppLog.Write("Fenster wird erstellt" + (tray ? " (Start im Infobereich)" : ""));
        _window = new MainWindow();
        AppLog.Write("Fenster erstellt, aktiviere");
        _window.Activate();
        if (tray) _window.HideToTray(quiet: true);
        AppLog.Write("Fenster aktiviert");
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        var win = _window;
        ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => win.DispatcherQueue.TryEnqueue(win.ShowFromTray), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(_exitEvent, (_, _) => win.DispatcherQueue.TryEnqueue(win.ExitApp), null, -1, true);
        // Wächter: meldet, wenn der UI-Thread länger als 3 s nicht antwortet (Hänger-Diagnose).
        var dq = _window.DispatcherQueue;
        var t = new Thread(() =>
        {
            while (true)
            {
                using var done = new ManualResetEventSlim();
                dq.TryEnqueue(() => done.Set());
                var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                if (!done.Wait(3000))
                {
                    AppLog.Write("WARNUNG: UI-Thread antwortet seit 3 s nicht");
                    done.Wait();
                    AppLog.Write($"UI-Thread wieder frei nach {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalSeconds:0.0} s");
                }
                else Thread.Sleep(2000);
            }
        }) { IsBackground = true, Name = "UiWatchdog" };
        t.Start();
    }
}
