using System.Diagnostics;
using System.Runtime.InteropServices;
using static Spot.App.Native;

namespace Spot.App;

/// <summary>
/// Thread dedicada com loop de mensagens proprio: hook da tecla Win (RF-01/02), Alt+Space via RegisterHotKey (RF-04)
/// e watchdog que reinstala o hook se ele ficar surdo (RNF-06). O callback so marca flags e avisa a UI.
/// </summary>
internal sealed class InputThread : IDisposable
{
    public event Action? ToggleRequested;
    public event Action? ExitRequested;
    public event Action? ClipboardUpdated;
    private TrayIcon? _tray;
    public bool HookEnabled { get; }
    public bool HookInstalled => _hook != IntPtr.Zero;
    public int HookReinstalls { get; private set; }

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private uint _tid;
    private IntPtr _hook;
    private readonly HookProc _proc;
    private bool _winDown, _winAlone;
    private volatile bool _probeSeen = true;
    private bool _probePending;

    public InputThread(bool enableHook)
    {
        HookEnabled = enableHook;
        _proc = Callback;
        _thread = new Thread(Run) { IsBackground = true, Name = "Spot.Input" };
    }

    public void Start() { _thread.Start(); _ready.Wait(); }

    private void Run()
    {
        _tid = GetCurrentThreadId();
        RegisterHotKey(IntPtr.Zero, 1, MOD_ALT | MOD_NOREPEAT, VK_SPACE);
        if (HookEnabled) Install();
        SetTimer(IntPtr.Zero, UIntPtr.Zero, 5000, IntPtr.Zero);
        _tray = new TrayIcon(HookEnabled ? "Spot (tecla Win ou Alt+Espaço)" : "Spot (Alt+Espaço)");
        _tray.OpenRequested += () => ToggleRequested?.Invoke();
        _tray.ExitRequested += () => ExitRequested?.Invoke();
        _tray.ClipboardUpdated += () => ClipboardUpdated?.Invoke();
        _tray.Create();
        _ready.Set();

        while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == WM_HOTKEY)
            {
                // O Space do Alt+Space foi consumido pelo hotkey; sem outra tecla entre Alt-down e Alt-up o Windows
                // ativa o "modo menu" da janela e o foco sai da caixa de busca. A tecla neutra evita isso.
                SendKey(VK_NEUTRAL, up: false);
                SendKey(VK_NEUTRAL, up: true);
                ToggleRequested?.Invoke();
            }
            else if (msg.message == WM_TIMER) Watchdog();
            else { TranslateMessage(ref msg); DispatchMessage(ref msg); }
        }
        _tray?.Dispose();
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        UnregisterHotKey(IntPtr.Zero, 1);
    }

    private void Install() => _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);

    // RNF-06: a cada 5 s injeta uma tecla-sonda; se o hook nao a viu no ciclo anterior, reinstala.
    private void Watchdog()
    {
        if (!HookEnabled) return;
        if (_probePending && !_probeSeen)
        {
            if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
            Install();
            HookReinstalls++;
            Debug.WriteLine("[Spot] hook reinstalado pelo watchdog");
        }
        if (!_winDown)
        {
            _probeSeen = false;
            _probePending = true;
            SendKey(VK_NEUTRAL, up: true);
        }
    }

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var injected = (k.flags & LLKHF_INJECTED) != 0;
            if (injected)
            {
                if (k.vkCode == VK_NEUTRAL) _probeSeen = true;
            }
            else
            {
                var m = (int)wParam;
                var down = m == WM_KEYDOWN || m == WM_SYSKEYDOWN;
                var up = m == WM_KEYUP || m == WM_SYSKEYUP;
                var isWin = k.vkCode == VK_LWIN || k.vkCode == VK_RWIN;
                if (isWin && down) { if (!_winDown) { _winDown = true; _winAlone = true; } }
                else if (!isWin && down && _winDown) _winAlone = false;   // Win+E, Win+D...: segue para o Windows
                else if (isWin && up)
                {
                    var alone = _winDown && _winAlone;
                    _winDown = _winAlone = false;
                    if (alone)
                    {
                        // tecla neutra: o Windows entende como combinacao e nao abre o Iniciar
                        SendKey(VK_NEUTRAL, up: false);
                        SendKey(VK_NEUTRAL, up: true);
                        ToggleRequested?.Invoke();
                    }
                }
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose()
    {
        PostThreadMessage(_tid, 0x0012 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(1000);
    }
}
