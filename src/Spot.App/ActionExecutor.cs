using System.Diagnostics;
using Spot.Core;
using Spot.Core.M365;
using Spot.Core.Providers;
using Spot.Core.Storage;
using Windows.ApplicationModel.DataTransfer;

namespace Spot.App;

internal static class ActionExecutor
{
    public static LocalStore? Store { get; set; }
    public static IM365Auth? Auth { get; set; }

    /// <summary>Executa a acao principal; <paramref name="secondary"/> = Ctrl+Enter (administrador para apps, mostrar no Explorer para arquivos).</summary>
    public static void Execute(Result r, bool secondary)
    {
        switch (r.Action)
        {
            case ActionKind.OpenApp:
                var target = @"shell:AppsFolder\" + r.Target;
                Process.Start(secondary
                    ? new ProcessStartInfo(target) { UseShellExecute = true, Verb = "runas" }
                    : new ProcessStartInfo(target) { UseShellExecute = true });
                break;

            case ActionKind.OpenPath:
                if (secondary) Process.Start("explorer.exe", $"/select,\"{r.Target}\"");   // RF-11: mostrar no Explorer
                else Process.Start(new ProcessStartInfo(r.Target) { UseShellExecute = true });
                break;

            case ActionKind.OpenM365:
                OpenM365(r.Target);
                break;

            case ActionKind.OpenUri:
                var uri = secondary && r.SecondaryTarget is { } other ? other : r.Target;   // RF-25: Ctrl+Enter pesquisa
                Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
                break;

            case ActionKind.CopyText:
                CopyText(r.Target);
                break;

            case ActionKind.AppCommand:
                RunAppCommand(r.Target);
                break;

            case ActionKind.SystemCommand:
                RunSystem(r.Target);
                break;
        }
    }

    /// <summary>RF-14: app do Office instalado (ms-word:ofe|u|...) e, sem ele, o navegador.</summary>
    private static void OpenM365(string webUrl)
    {
        if (OfficeUri.For(webUrl) is { } office)
        {
            try { Process.Start(new ProcessStartInfo(office) { UseShellExecute = true }); return; }
            catch (System.ComponentModel.Win32Exception) { /* Office nao instalado: cai no navegador */ }
        }
        Process.Start(new ProcessStartInfo(webUrl) { UseShellExecute = true });
    }

    public static void CopyText(string text)
    {
        var dp = new DataPackage();
        dp.SetText(text);
        Clipboard.SetContent(dp);
        Clipboard.Flush();
    }

    /// <summary>Ctrl+Enter num comando: abre no Windows Terminal (ou numa janela de console, se nao houver wt), mantendo a sessao aberta.</summary>
    public static void OpenInWindowsTerminal(string command, string workingDir, TerminalShell shell = TerminalShell.PowerShell)
    {
        var (exe, args) = shell switch
        {
            TerminalShell.Cmd => ("cmd.exe", new[] { "/k", command }),
            TerminalShell.Wsl => ("wsl.exe", new[] { "-e", "bash", "-lc", command + "; exec bash" }),
            _ => (ConPtyProcess.ResolveShell(), new[] { "-NoLogo", "-NoExit", "-Command", command }),
        };
        try
        {
            var psi = new ProcessStartInfo("wt.exe") { UseShellExecute = false, WorkingDirectory = workingDir };
            psi.ArgumentList.Add("-d"); psi.ArgumentList.Add(workingDir);
            psi.ArgumentList.Add(exe);
            foreach (var a in args) psi.ArgumentList.Add(a);
            Process.Start(psi);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = workingDir };
            foreach (var a in args) psi.ArgumentList.Add(a);
            Process.Start(psi);
        }
    }

    private static void RunAppCommand(string key)
    {
        if (ResultActions.ParseCommand(key) is var (verb, payload))
        {
            switch (verb)
            {
                case "admin": Process.Start(new ProcessStartInfo(@"shell:AppsFolder\" + payload) { UseShellExecute = true, Verb = "runas" }); break;
                case "reveal": Process.Start("explorer.exe", $"/select,\"{payload}\""); break;
                case "openwith": Process.Start("rundll32.exe", $"shell32.dll,OpenAs_RunDLL {payload}"); break;
            }
            return;
        }
        switch (key)
        {
            case "m365:signin":
                if (Auth is { } auth) _ = Task.Run(async () => { if (await auth.SignInAsync(CancellationToken.None) is not null) Store?.ClearCache(); });
                break;
            case "clipboard:clear": Store?.ClearClips(); break;
            case "clipboard:pause": ClipboardState.Paused = true; Store?.SetSetting("clipboard.paused", "1"); break;
            case "clipboard:resume": ClipboardState.Paused = false; Store?.SetSetting("clipboard.paused", "0"); break;
            default:
                if (key.StartsWith("terminal:fav:"))
                {
                    var body = key["terminal:fav:".Length..]; var i = body.IndexOf('=');
                    if (i > 0) Store?.SetFavorite(body[..i], body[(i + 1)..]);
                }
                else if (key.StartsWith("terminal:unfav:")) Store?.RemoveFavorite(key["terminal:unfav:".Length..]);
                break;
        }
    }

    private static void RunSystem(string key)
    {
        switch (key)
        {
            case "lock": Native.LockWorkStation(); break;
            case "sleep": Native.SetSuspendState(false, false, false); break;
            case "restart": Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false }); break;
            case "shutdown": Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false }); break;
            case "emptybin": Native.SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4); break;
        }
    }
}
