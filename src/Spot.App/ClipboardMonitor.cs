using System.Runtime.InteropServices;
using Spot.Core.Providers;
using Spot.Core.Storage;

namespace Spot.App;

/// <summary>
/// RF-17: guarda texto copiado (ate 200 itens). Ignora conteudo marcado por gerenciadores de senha com
/// ExcludeClipboardContentFromMonitorProcessing (e CanIncludeInClipboardHistory = 0). Respeita a pausa.
/// </summary>
internal sealed class ClipboardMonitor
{
    private const uint CF_UNICODETEXT = 13;
    private readonly LocalStore _store;
    private readonly uint _fmtExclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private readonly uint _fmtCanInclude = RegisterClipboardFormat("CanIncludeInClipboardHistory");

    public ClipboardMonitor(LocalStore store) { _store = store; }

    /// <summary>Chamado na thread da janela de mensagens quando a area de transferencia muda.</summary>
    public void OnClipboardUpdate()
    {
        if (ClipboardState.Paused) return;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (!OpenClipboard(IntPtr.Zero)) { Thread.Sleep(20); continue; }   // outro app esta usando
            try
            {
                if (IsFormatAvailable(_fmtExclude)) return;
                if (IsClipboardFormatAvailable(_fmtCanInclude) && ReadDword(_fmtCanInclude) == 0) return;
                var h = GetClipboardData(CF_UNICODETEXT);
                if (h == IntPtr.Zero) return;
                var p = GlobalLock(h);
                if (p == IntPtr.Zero) return;
                try
                {
                    var text = Marshal.PtrToStringUni(p);
                    if (!string.IsNullOrEmpty(text) && text.Length <= 100_000) _store.AddClip(text, DateTime.UtcNow);
                }
                finally { GlobalUnlock(h); }
                return;
            }
            finally { CloseClipboard(); }
        }
    }

    private static bool IsFormatAvailable(uint fmt) => fmt != 0 && IsClipboardFormatAvailable(fmt);

    private static uint ReadDword(uint fmt)
    {
        var h = GetClipboardData(fmt);
        if (h == IntPtr.Zero) return 1;
        var p = GlobalLock(h);
        if (p == IntPtr.Zero) return 1;
        try { return (uint)Marshal.ReadInt32(p); } finally { GlobalUnlock(h); }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint fmt);
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint fmt);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr h);
}
