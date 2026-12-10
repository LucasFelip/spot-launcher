using System.Text.RegularExpressions;

namespace Spot.Core.Terminal;

/// <summary>
/// Risco da spec: comando interativo (pede entrada) trava o painel. Heuristica: o processo segue rodando, ficou calado
/// por um instante e a ultima linha parece uma pergunta. Nesse caso a UI oferece Ctrl+Enter (Windows Terminal).
/// </summary>
public static class InputWaitDetector
{
    public static readonly TimeSpan MinIdle = TimeSpan.FromMilliseconds(1200);

    private static readonly Regex Prompt = new(
        @"(\[[yYsSnN]/[yYsSnN]\]|\([yYsSnN]/[yYsSnN]\)|\[[yYsSnN]\]\s*$|press any key|pressione qualquer tecla|password|senha|passphrase|continue\?|continuar\?|overwrite|substituir|enter .*:|digite .*:|[?:]\s*$)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsWaiting(string lastLine, TimeSpan idle, bool running)
    {
        if (!running || idle < MinIdle) return false;
        var line = lastLine.Trim();
        return line.Length > 0 && line.Length <= 200 && Prompt.IsMatch(line);
    }
}
