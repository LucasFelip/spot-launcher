using System.Runtime.InteropServices;

namespace Spot.App;

/// <summary>Icone na bandeja por Shell_NotifyIcon, com janela message-only na thread de entrada.</summary>
internal sealed class TrayIcon : IDisposable
{
    public event Action? OpenRequested;
    public event Action? ExitRequested;
    public event Action? ClipboardUpdated;

    private const uint WM_TRAY = 0x0401, WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_COMMAND = 0x0111;
    private const uint NIM_ADD = 0, NIM_DELETE = 2, NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4;
    private readonly string _tip;
    private readonly WndProc _proc;
    private IntPtr _hwnd;
    private uint _taskbarCreated;

    public TrayIcon(string tip) { _tip = tip; _proc = Proc; }

    /// <summary>Deve ser chamado na thread que roda o loop de mensagens.</summary>
    public void Create()
    {
        var cls = new WNDCLASS { lpfnWndProc = _proc, hInstance = Native.GetModuleHandle(null), lpszClassName = "Spot.TrayWindow" };
        RegisterClass(ref cls);
        _hwnd = CreateWindowEx(0, cls.lpszClassName, "Spot", 0, 0, 0, 0, 0, new IntPtr(-3) /* HWND_MESSAGE */, IntPtr.Zero, cls.hInstance, IntPtr.Zero);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        Add();
        AddClipboardFormatListener(_hwnd);
    }

    private void Add()
    {
        var nid = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = _hwnd, uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP, uCallbackMessage = WM_TRAY,
            hIcon = AppIcon(), szTip = _tip,
        };
        Shell_NotifyIcon(NIM_ADD, ref nid);
    }

    private IntPtr Proc(IntPtr h, uint msg, IntPtr w, IntPtr l)
    {
        if (msg == WM_TRAY)
        {
            var ev = (uint)(l.ToInt64() & 0xFFFF);
            if (ev == WM_LBUTTONUP) OpenRequested?.Invoke();
            else if (ev == WM_RBUTTONUP) ShowMenu();
        }
        else if (msg == WM_COMMAND)
        {
            var id = (int)(w.ToInt64() & 0xFFFF);
            if (id == 1) OpenRequested?.Invoke(); else if (id == 2) ExitRequested?.Invoke();
        }
        else if (msg == 0x031D /* WM_CLIPBOARDUPDATE */) ClipboardUpdated?.Invoke();
        else if (msg == _taskbarCreated && _taskbarCreated != 0) Add();   // Explorer reiniciou
        return DefWindowProc(h, msg, w, l);
    }

    private void ShowMenu()
    {
        var m = CreatePopupMenu();
        AppendMenu(m, 0, 1, "Abrir Spot");
        AppendMenu(m, 0, 2, "Sair");
        GetCursorPos(out var pt);
        SetForegroundWindow(_hwnd);           // exigido para o menu fechar ao clicar fora
        TrackPopupMenu(m, 0, pt.x, pt.y, 0, _hwnd, IntPtr.Zero);
        DestroyMenu(m);
    }

    public void Dispose()
    {
        var nid = new NOTIFYICONDATA { cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = _hwnd, uID = 1 };
        Shell_NotifyIcon(NIM_DELETE, ref nid);
        if (_icon != IntPtr.Zero) { DestroyIcon(_icon); _icon = IntPtr.Zero; }
        if (_hwnd != IntPtr.Zero) { RemoveClipboardFormatListener(_hwnd); DestroyWindow(_hwnd); }
    }

    private delegate IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASS
    {
        public uint style; public WndProc lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName; public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize; public IntPtr hWnd; public uint uID, uFlags, uCallbackMessage; public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClass(ref WNDCLASS c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string s);
    private IntPtr _icon;

    /// <summary>Icone do proprio exe (ApplicationIcon); se falhar, o icone padrao do sistema.</summary>
    private IntPtr AppIcon()
    {
        if (Environment.ProcessPath is { } exe && ExtractIconEx(exe, 0, IntPtr.Zero, out _icon, 1) > 0 && _icon != IntPtr.Zero) return _icon;
        return LoadIcon(IntPtr.Zero, new IntPtr(32512) /* IDI_APPLICATION */);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint ExtractIconEx(string file, int index, IntPtr large, out IntPtr small, uint count);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);

    [DllImport("user32.dll")] private static extern IntPtr LoadIcon(IntPtr inst, IntPtr name);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr m, uint flags, uint id, string text);
    [DllImport("user32.dll")] private static extern bool TrackPopupMenu(IntPtr m, uint flags, int x, int y, int r, IntPtr h, IntPtr rc);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr m);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint msg, ref NOTIFYICONDATA d);
}
