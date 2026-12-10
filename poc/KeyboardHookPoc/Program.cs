using System.Diagnostics;
using System.Runtime.InteropServices;
using static Native;

// PoC da Fase 0: hook WH_KEYBOARD_LL para "Win sozinha" (spec: Tecla Win / KeyboardHook).
// Uso: KeyboardHookPoc [segundos]   (padrao 60; Ctrl+C encerra)
// Nao grava nem envia teclas: so marca flags de Win/outra tecla.

const int WH_KEYBOARD_LL = 13;
const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
const uint LLKHF_INJECTED = 0x10;
const ushort VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_NEUTRAL = 0xE8;

int seconds = args.Length > 0 && int.TryParse(args[0], out var s) ? s : 60;

bool winDown = false, winAlone = false;
long lastEventTicks = Stopwatch.GetTimestamp();
int fired = 0;
bool stop = false;
IntPtr hook = IntPtr.Zero;
HookProc proc = Callback;   // mantem referencia para o GC nao coletar

hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
if (hook == IntPtr.Zero) { Console.WriteLine($"Falha ao instalar hook: {Marshal.GetLastWin32Error()}"); return 1; }
Console.WriteLine($"Hook instalado. Aperte e solte a tecla Win sozinha (Iniciar NAO deve abrir). Win+E deve funcionar normal. Encerra em {seconds}s.");

var end = Stopwatch.StartNew();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop = true; };
var lastWatchdog = Stopwatch.StartNew();

while (!stop && end.Elapsed.TotalSeconds < seconds)
{
    // loop de mensagens proprio (necessario para o hook LL)
    while (PeekMessage(out var msg, IntPtr.Zero, 0, 0, 1)) { TranslateMessage(ref msg); DispatchMessage(ref msg); }
    // watchdog (RNF-06): reinstala se ficar silencioso por muito tempo NAO e testavel aqui sem teclar; so reporta.
    Thread.Sleep(5);
}
UnhookWindowsHookEx(hook);
Console.WriteLine($"Encerrado. Disparos de 'Win sozinha': {fired}");
return 0;

IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
{
    if (code >= 0)
    {
        var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
        lastEventTicks = Stopwatch.GetTimestamp();
        if ((k.flags & LLKHF_INJECTED) == 0)   // ignora o que nos mesmos injetamos
        {
            int m = (int)wParam;
            bool down = m == WM_KEYDOWN || m == WM_SYSKEYDOWN;
            bool up = m == WM_KEYUP || m == WM_SYSKEYUP;
            bool isWin = k.vkCode == VK_LWIN || k.vkCode == VK_RWIN;

            if (isWin && down) { if (!winDown) { winDown = true; winAlone = true; } }
            else if (!isWin && down && winDown) winAlone = false;
            else if (isWin && up)
            {
                bool alone = winDown && winAlone;
                winDown = false; winAlone = false;
                if (alone)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    InjectNeutralKey();   // impede o Iniciar de abrir
                    fired++;
                    double us = (Stopwatch.GetTimestamp() - t0) * 1e6 / Stopwatch.Frequency;
                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] WIN SOZINHA -> abriria o Spot (SendInput em {us:F0} us)");
                }
            }
        }
    }
    return CallNextHookEx(hook, code, wParam, lParam);
}

static void InjectNeutralKey()
{
    var inputs = new INPUT[2];
    inputs[0].type = 1; inputs[0].ki.wVk = VK_NEUTRAL;
    inputs[1].type = 1; inputs[1].ki.wVk = VK_NEUTRAL; inputs[1].ki.dwFlags = 2; // KEYEVENTF_KEYUP
    SendInput(2, inputs, Marshal.SizeOf<INPUT>());
}

delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

[StructLayout(LayoutKind.Sequential)]
struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

[StructLayout(LayoutKind.Sequential)]
struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

[StructLayout(LayoutKind.Sequential)]
struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

[StructLayout(LayoutKind.Explicit)]
struct INPUT
{
    [FieldOffset(0)] public uint type;
    [FieldOffset(8)] public KEYBDINPUT ki;
    [FieldOffset(8)] public MOUSEINPUT mi;
}

[StructLayout(LayoutKind.Sequential)]
struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

static partial class Native
{
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint tid);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] public static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] public static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("kernel32.dll")] public static extern IntPtr GetModuleHandle(string? name);
}
