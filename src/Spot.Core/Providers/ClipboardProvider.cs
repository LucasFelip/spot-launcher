using System.Runtime.CompilerServices;
using Spot.Core.Storage;

namespace Spot.Core.Providers;

/// <summary>RF-17: prefixo "cb " lista o historico da area de transferencia, com busca. RNF-12: pausar e apagar.</summary>
public sealed class ClipboardProvider : IResultProvider
{
    private readonly LocalStore _store;
    public ClipboardProvider(LocalStore store) { _store = store; }

    public string Id => "clipboard";
    public string? Prefix => "cb ";
    public TimeSpan Budget => TimeSpan.FromMilliseconds(30);

    public async IAsyncEnumerable<Result> QueryAsync(Query query, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask;
        var paused = ClipboardState.Paused;

        // comandos de privacidade, sempre no topo quando o texto bate
        // sem filtro, os comandos ficam depois dos itens (Enter nao pode apagar tudo por engano); com filtro que os nomeia, sobem
        var empty = query.Text.Length == 0;
        if (empty || TextMatcher.Score(query.Text, "apagar historico") >= 75)
            yield return Cmd("clipboard:clear", "Apagar histórico da área de transferência", "Remove os itens guardados · pede confirmação", empty ? 20 : 300, confirm: true);
        if (empty || TextMatcher.Score(query.Text, "pausar historico") >= 75 || TextMatcher.Score(query.Text, "retomar historico") >= 75)
            yield return paused
                ? Cmd("clipboard:resume", "Retomar histórico", "Voltar a guardar o que for copiado", empty ? 19 : 299)
                : Cmd("clipboard:pause", "Pausar histórico", "Parar de guardar o que for copiado", empty ? 19 : 299);

        var rank = 0;
        foreach (var (text, at) in _store.SearchClips(query.Text))
        {
            ct.ThrowIfCancellationRequested();
            var first = text.ReplaceLineEndings(" ").Trim();
            var title = first.Length > 90 ? first[..90] + "…" : first;
            yield return new Result("clip:" + at.Ticks, title, Ago(at) + (text.Length > 90 ? $" · {text.Length} caracteres" : ""),
                ResultGroup.Actions, 100 - rank++ * 0.5, ActionKind.CopyText, text, IconHint: "clip");
        }
    }

    private static Result Cmd(string key, string title, string sub, double score, bool confirm = false) =>
        new("cmd:" + key, title, sub, ResultGroup.Actions, score, ActionKind.AppCommand, key, RequiresConfirmation: confirm, IconHint: "clip");

    private static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        return d.TotalMinutes < 1 ? "agora" : d.TotalHours < 1 ? $"há {(int)d.TotalMinutes} min"
            : d.TotalDays < 1 ? $"há {(int)d.TotalHours} h" : $"há {(int)d.TotalDays} d";
    }
}

/// <summary>Estado compartilhado (pausa) entre o monitor da area de transferencia e o provedor.</summary>
public static class ClipboardState
{
    public static volatile bool Paused;
}
