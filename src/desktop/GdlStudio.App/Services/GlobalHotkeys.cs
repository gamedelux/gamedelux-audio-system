using System.Runtime.InteropServices;
using GdlStudio.Core.Settings;
using Microsoft.UI.Dispatching;

namespace GdlStudio.App.Services;

/// <summary>
/// Systemweite Hotkeys über einen Low-Level-Tastaturhook: funktioniert auch, wenn ein Spiel im Vordergrund ist,
/// und meldet Drücken UND Loslassen (für „solange gehalten“ bei Räuspern und Piep). Gefundene Kombinationen werden
/// geschluckt, damit sie nicht zusätzlich im Spiel landen. AltGr (deutsche Tastatur) löst nichts aus.
/// Stream Deck: dessen Hotkey-Aktion sendet normale Tastendrücke und funktioniert damit ebenso.
/// Der Hook läuft auf einem eigenen Thread mit eigener Nachrichtenschleife: hängt die Oberfläche kurz,
/// bleibt die Tastatur im Spiel trotzdem verzögerungsfrei.
/// </summary>
internal sealed class GlobalHotkeys : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x100, WmKeyUp = 0x101, WmSysKeyDown = 0x104, WmSysKeyUp = 0x105;
    private const int VkLControl = 0xA2, VkRControl = 0xA3, VkLMenu = 0xA4, VkRMenu = 0xA5, VkShift = 0x10, VkLWin = 0x5B, VkRWin = 0x5C;

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode, ScanCode, Flags, Time;
        public nint ExtraInfo;
    }

    private delegate nint HookProc(int code, nint wParam, nint lParam);

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static extern nint SetWindowsHookEx(int idHook, HookProc fn, nint hMod, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vk);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint Hwnd;
        public uint Message;
        public nint WParam, LParam;
        public uint Time;
        public int X, Y;
    }

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out Msg msg, nint hwnd, uint min, uint max);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessageW(uint threadId, uint msg, nint wParam, nint lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private const uint WmQuit = 0x12;
    private Thread? _thread;
    private uint _threadId;
    private readonly ManualResetEventSlim _started = new();

    private readonly HookProc _proc;   // Feld hält den Delegaten am Leben (sonst sammelt ihn der GC ein)
    private readonly DispatcherQueue _ui;
    private nint _hook;
    private volatile Dictionary<HotkeyCombo, string> _map = [];
    private readonly Dictionary<int, string> _held = [];

    /// <summary>Aktion gedrückt (auf dem UI-Thread).</summary>
    public event Action<string>? Pressed;
    /// <summary>Aktion losgelassen (auf dem UI-Thread).</summary>
    public event Action<string>? Released;

    /// <summary>Während ein Hotkey neu belegt wird: nichts auslösen, nichts schlucken.</summary>
    public bool Suspended { get => _suspended; set => _suspended = value; }
    private volatile bool _suspended;

    public GlobalHotkeys(DispatcherQueue ui)
    {
        _ui = ui;
        _proc = Callback;
    }

    public bool IsActive => _hook != 0;

    /// <summary>Belegung übernehmen (Aktion → „Ctrl+Alt+C“). Der Hook startet beim ersten Aufruf mit Belegung.</summary>
    public void Apply(IReadOnlyDictionary<string, string> bindings)
    {
        var map = new Dictionary<HotkeyCombo, string>();
        foreach (var (action, text) in bindings)
            if (HotkeyCombo.TryParse(text, out var c)) map.TryAdd(c, action);
        _map = map;
        if (map.Count > 0 && _thread is null)
        {
            _thread = new Thread(HookThread) { IsBackground = true, Name = "GAS Hotkeys" };
            _thread.Start();
            _started.Wait(TimeSpan.FromSeconds(2));
        }
    }

    private void HookThread()
    {
        _threadId = GetCurrentThreadId();
        _hook = SetWindowsHookEx(WhKeyboardLl, _proc, GetModuleHandle(null), 0);
        _started.Set();
        if (_hook == 0) return;
        while (GetMessageW(out _, 0, 0, 0) > 0) { }   // Hook-Rückrufe laufen über diese Schleife
        UnhookWindowsHookEx(_hook);
        _hook = 0;
    }

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private nint Callback(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && !Suspended)
        {
            var k = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
            var vk = (int)k.VkCode;
            var msg = (int)wParam;
            if (msg is WmKeyDown or WmSysKeyDown)
            {
                if (_held.ContainsKey(vk)) return 1;   // Tastenwiederholung: einmal auslösen, Rest schlucken
                if (!HotkeyCombo.IsModifierKey(vk) && !Down(VkRMenu))   // AltGr = Strg + rechtes Alt → nie auslösen
                {
                    var combo = new HotkeyCombo(Down(VkLControl) || Down(VkRControl), Down(VkLMenu), Down(VkShift), Down(VkLWin) || Down(VkRWin), vk);
                    if (_map.TryGetValue(combo, out var action))
                    {
                        _held[vk] = action;
                        _ui.TryEnqueue(() => Pressed?.Invoke(action));
                        return 1;
                    }
                }
            }
            else if (msg is WmKeyUp or WmSysKeyUp && _held.Remove(vk, out var action))
            {
                _ui.TryEnqueue(() => Released?.Invoke(action));
                return 1;
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_thread is not null && _threadId != 0) PostThreadMessageW(_threadId, WmQuit, 0, 0);
        _thread?.Join(TimeSpan.FromSeconds(1));
        _thread = null;
        _started.Dispose();
    }
}
