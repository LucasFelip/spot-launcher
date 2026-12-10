using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Spot.Core;

namespace Spot.App;

/// <summary>Roda um comando num pseudo-console (ConPTY) e entrega a saida em tempo real, com codigo de saida e duracao.</summary>
internal sealed class ConPtyProcess : IDisposable
{
    public event Action<string>? Output;
    public event Action<int, TimeSpan>? Exited;
    public bool IsRunning { get; private set; }

    private IntPtr _pty;
    private IntPtr _process, _thread;
    private int _pid;
    private SafeFileHandle? _inWrite, _outRead;
    private readonly Stopwatch _clock = new();

    /// <summary>pwsh (PowerShell 7) se existir; senao o Windows PowerShell.</summary>
    public static string ResolveShell()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try { var p = Path.Combine(dir.Trim(), "pwsh.exe"); if (File.Exists(p)) return p; } catch { }
        }
        return Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
    }

    public void Start(string command, string workingDir, TerminalShell shell = TerminalShell.PowerShell, short cols = 80, short rows = 24)
    {
        CreatePipe(out var inRead, out var inWrite, IntPtr.Zero, 0);
        CreatePipe(out var outRead, out var outWrite, IntPtr.Zero, 0);
        _inWrite = inWrite; _outRead = outRead;

        var hr = CreatePseudoConsole(new COORD { X = cols, Y = rows }, inRead, outWrite, 0, out _pty);
        if (hr != 0) throw new InvalidOperationException($"CreatePseudoConsole falhou (0x{hr:X8})");
        inRead.Dispose(); outWrite.Dispose();   // o ConPTY ja tem as suas copias

        var attrSize = IntPtr.Zero;
        InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attrSize);
        var attrs = Marshal.AllocHGlobal(attrSize);
        InitializeProcThreadAttributeList(attrs, 1, 0, ref attrSize);
        UpdateProcThreadAttribute(attrs, 0, (IntPtr)0x00020016 /* PSEUDOCONSOLE */, _pty, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero);

        var si = new STARTUPINFOEX { StartupInfo = { cb = Marshal.SizeOf<STARTUPINFOEX>() }, lpAttributeList = attrs };
        var cmdLine = new StringBuilder(BuildCommandLine(command, shell));
        if (!CreateProcess(null, cmdLine, IntPtr.Zero, IntPtr.Zero, false, 0x00080000 /* EXTENDED_STARTUPINFO_PRESENT */,
                IntPtr.Zero, workingDir, ref si, out var pi))
        {
            var err = Marshal.GetLastWin32Error();
            DeleteProcThreadAttributeList(attrs); Marshal.FreeHGlobal(attrs);
            Cleanup();
            throw new InvalidOperationException($"CreateProcess falhou ({err})");
        }
        DeleteProcThreadAttributeList(attrs); Marshal.FreeHGlobal(attrs);
        _process = pi.hProcess; _thread = pi.hThread; _pid = pi.dwProcessId;
        IsRunning = true;
        _clock.Restart();

        new Thread(ReadLoop) { IsBackground = true, Name = "Spot.ConPty" }.Start();
    }

    /// <summary>RF-24: PowerShell, cmd e WSL. O comando vai como argumento, nunca por stdin (nada roda sem Enter).</summary>
    public static string BuildCommandLine(string command, TerminalShell shell) => shell switch
    {
        TerminalShell.Cmd => $"\"{Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe"}\" /d /s /c \"{command}\"",
        TerminalShell.Wsl => $"wsl.exe -e bash -lc {Quote(command)}",
        _ => $"\"{ResolveShell()}\" -NoLogo -NoProfile -Command {Quote(command)}",
    };

    private static string Quote(string c) => "\"" + c.Replace("\"", "\\\"") + "\"";

    private void ReadLoop()
    {
        var decoder = Encoding.UTF8.GetDecoder();
        var buf = new byte[8192];
        var chars = new char[8192];
        var waiter = new Thread(() =>
        {
            WaitForSingleObject(_process, 0xFFFFFFFF);
            // processo terminou: fecha o pseudo-console para o ReadFile sair com o resto da saida
            ClosePseudoConsole(_pty); _pty = IntPtr.Zero;
        }) { IsBackground = true };
        waiter.Start();

        while (ReadFile(_outRead!, buf, buf.Length, out var n, IntPtr.Zero) && n > 0)
        {
            var c = decoder.GetChars(buf, 0, (int)n, chars, 0);
            if (c > 0) Output?.Invoke(new string(chars, 0, c));
        }
        waiter.Join(2000);
        GetExitCodeProcess(_process, out var code);
        _clock.Stop();
        IsRunning = false;
        Exited?.Invoke((int)code, _clock.Elapsed);
    }

    /// <summary>Ctrl+C: o ConPTY converte 0x03 em CTRL_C_EVENT para o processo.</summary>
    public void Interrupt()
    {
        if (_inWrite is null || !IsRunning) return;
        var b = new byte[] { 0x03 };
        WriteFile(_inWrite, b, 1, out _, IntPtr.Zero);
    }

    /// <summary>Encerra o processo e os filhos (taskkill /T), pois TerminateProcess so mataria o shell.</summary>
    public void Kill()
    {
        if (!IsRunning || _pid == 0) return;
        try
        {
            using var k = Process.Start(new ProcessStartInfo("taskkill.exe", $"/PID {_pid} /T /F") { CreateNoWindow = true, UseShellExecute = false });
            k?.WaitForExit(3000);
        }
        catch { if (_process != IntPtr.Zero) TerminateProcess(_process, 1); }
    }

    /// <summary>Ctrl+C e, se o processo ignorar (shell em modo cru), encerra apos <paramref name="graceMs"/>.</summary>
    public void InterruptOrKill(int graceMs = 1200)
    {
        Interrupt();
        Task.Delay(graceMs).ContinueWith(_ => { if (IsRunning) Kill(); });
    }

    private void Cleanup()
    {
        if (_pty != IntPtr.Zero) { ClosePseudoConsole(_pty); _pty = IntPtr.Zero; }
        _inWrite?.Dispose(); _outRead?.Dispose();
    }

    public void Dispose()
    {
        Kill();
        if (_pty != IntPtr.Zero) { ClosePseudoConsole(_pty); _pty = IntPtr.Zero; }
        _inWrite?.Dispose();
        if (_process != IntPtr.Zero) CloseHandle(_process);
        if (_thread != IntPtr.Zero) CloseHandle(_thread);
    }

    [StructLayout(LayoutKind.Sequential)] private struct COORD { public short X, Y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb; public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)] private struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public IntPtr lpAttributeList; }
    [StructLayout(LayoutKind.Sequential)] private struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CreatePipe(out SafeFileHandle r, out SafeFileHandle w, IntPtr attrs, int size);
    [DllImport("kernel32.dll")] private static extern int CreatePseudoConsole(COORD size, SafeFileHandle input, SafeFileHandle output, uint flags, out IntPtr hPC);
    [DllImport("kernel32.dll")] private static extern void ClosePseudoConsole(IntPtr hPC);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attr, IntPtr value, IntPtr size, IntPtr prev, IntPtr ret);
    [DllImport("kernel32.dll")] private static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcess(string? app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string? dir, ref STARTUPINFOEX si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadFile(SafeFileHandle h, byte[] buf, int n, out uint read, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool WriteFile(SafeFileHandle h, byte[] buf, int n, out uint written, IntPtr ov);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(IntPtr h, uint code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
}
