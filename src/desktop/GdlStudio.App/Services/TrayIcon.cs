using System.Runtime.InteropServices;

namespace GdlStudio.App.Services;

/// <summary>
/// Symbol im Infobereich (unten rechts neben der Uhr): Linksklick öffnet GAS, Rechtsklick zeigt ein Menü.
/// Läuft über ein unsichtbares Nachrichtenfenster auf dem UI-Thread (WinUI hat dafür nichts Eigenes).
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const uint WmApp = 0x8000, WmTray = WmApp + 1;
    private const uint WmLButtonUp = 0x0202, WmLButtonDblClk = 0x0203, WmRButtonUp = 0x0205, WmCommand = 0x0111;
    private const uint NimAdd = 0, NimModify = 1, NimDelete = 2;
    private const uint NifMessage = 1, NifIcon = 2, NifTip = 4, NifInfo = 0x10;
    private const uint MfString = 0, MfSeparator = 0x800, MfChecked = 8;
    private const uint TpmRightButton = 2, TpmReturnCmd = 0x100;
    private const int CmdOpen = 1, CmdCough = 2, CmdExit = 3;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int cbSize;
        public nint hWnd;
        public uint uID, uFlags, uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public int cbSize;
        public uint style;
        public WndProc lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    private delegate nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIconW(uint msg, ref NotifyIconData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassExW(ref WndClassEx wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool UnregisterClassW(string cls, nint hInstance);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hWnd);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint hWnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint LoadImageW(nint inst, string name, uint type, int cx, int cy, uint load);
    [DllImport("user32.dll")] private static extern nint LoadIconW(nint inst, nint name);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(nint menu, uint flags, nint id, string? text);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hWnd, nint tpm);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hWnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);

    private const string ClassName = "GasTrayWindow";
    private readonly WndProc _proc;   // Feld hält den Delegaten am Leben
    private readonly nint _hInst;
    private readonly uint _taskbarCreated;
    private nint _hwnd, _icon;
    private bool _added, _ownsIcon;
    private string _tip = "GameDeLux Audio System";

    /// <summary>Linksklick oder „GAS öffnen“.</summary>
    public event Action? OpenRequested;
    /// <summary>„Beenden“ im Menü.</summary>
    public event Action? ExitRequested;
    /// <summary>„Räuspern einrasten“ im Menü.</summary>
    public event Action? CoughToggleRequested;
    /// <summary>Häkchen für „Räuspern einrasten“.</summary>
    public Func<bool>? IsCoughLatched { get; set; }

    public TrayIcon(string? iconPath)
    {
        _proc = Proc;
        _hInst = GetModuleHandleW(null);
        _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
        var wc = new WndClassEx { cbSize = Marshal.SizeOf<WndClassEx>(), lpfnWndProc = _proc, hInstance = _hInst, lpszClassName = ClassName };
        RegisterClassExW(ref wc);
        // Normales (unsichtbares) Fenster statt Nur-Nachrichten-Fenster: nur so kommt „TaskbarCreated“ an.
        _hwnd = CreateWindowExW(0, ClassName, "GAS Tray", 0, 0, 0, 0, 0, 0, 0, _hInst, 0);
        if (iconPath is not null && File.Exists(iconPath))
        {
            _icon = LoadImageW(0, iconPath, 1 /*IMAGE_ICON*/, GetSystemMetrics(49 /*SM_CXSMICON*/), GetSystemMetrics(50), 0x10 /*LR_LOADFROMFILE*/);
            _ownsIcon = _icon != 0;
        }
        if (_icon == 0) _icon = LoadIconW(0, 32512 /*IDI_APPLICATION*/);
    }

    public bool IsVisible => _added;

    /// <summary>Symbol zeigen (idempotent).</summary>
    public void Show()
    {
        if (_hwnd == 0) return;
        var d = Data(NifMessage | NifIcon | NifTip);
        _added = Shell_NotifyIconW(_added ? NimModify : NimAdd, ref d) || _added;
    }

    public void Hide()
    {
        if (!_added) return;
        var d = Data(0);
        Shell_NotifyIconW(NimDelete, ref d);
        _added = false;
    }

    public void SetTip(string tip)
    {
        _tip = tip.Length > 127 ? tip[..127] : tip;
        if (!_added) return;
        var d = Data(NifTip);
        Shell_NotifyIconW(NimModify, ref d);
    }

    /// <summary>Kurzer Hinweis-Ballon am Symbol.</summary>
    public void Notify(string title, string text)
    {
        if (!_added) Show();
        var d = Data(NifInfo);
        d.szInfoTitle = title.Length > 63 ? title[..63] : title;
        d.szInfo = text.Length > 255 ? text[..255] : text;
        d.dwInfoFlags = 1;   // NIIF_INFO
        Shell_NotifyIconW(NimModify, ref d);
    }

    private NotifyIconData Data(uint flags) => new()
    {
        cbSize = Marshal.SizeOf<NotifyIconData>(), hWnd = _hwnd, uID = 1, uFlags = flags,
        uCallbackMessage = WmTray, hIcon = _icon, szTip = _tip, szInfo = "", szInfoTitle = "",
    };

    private nint Proc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WmTray)
        {
            switch ((uint)(lParam.ToInt64() & 0xFFFF))
            {
                case WmLButtonUp:
                case WmLButtonDblClk:
                    OpenRequested?.Invoke();
                    break;
                case WmRButtonUp:
                    ShowMenu();
                    break;
            }
            return 0;
        }
        if (msg == _taskbarCreated && _taskbarCreated != 0 && _added)
        {
            // Explorer neu gestartet: Symbol neu anmelden
            _added = false;
            Show();
            return 0;
        }
        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        try
        {
            AppendMenuW(menu, MfString, CmdOpen, "GAS öffnen");
            AppendMenuW(menu, MfString | (IsCoughLatched?.Invoke() == true ? MfChecked : 0), CmdCough, "Räuspern einrasten (Mic im Stream stumm)");
            AppendMenuW(menu, MfSeparator, 0, null);
            AppendMenuW(menu, MfString, CmdExit, "GAS beenden");
            GetCursorPos(out var p);
            SetForegroundWindow(_hwnd);   // sonst schließt sich das Menü beim Wegklicken nicht
            var cmd = TrackPopupMenuEx(menu, TpmRightButton | TpmReturnCmd, p.X, p.Y, _hwnd, 0);
            switch (cmd)
            {
                case CmdOpen: OpenRequested?.Invoke(); break;
                case CmdCough: CoughToggleRequested?.Invoke(); break;
                case CmdExit: ExitRequested?.Invoke(); break;
            }
        }
        finally { DestroyMenu(menu); }
    }

    public void Dispose()
    {
        Hide();
        if (_hwnd != 0) DestroyWindow(_hwnd);
        _hwnd = 0;
        UnregisterClassW(ClassName, _hInst);
        if (_ownsIcon && _icon != 0) DestroyIcon(_icon);
        _icon = 0;
    }
}
