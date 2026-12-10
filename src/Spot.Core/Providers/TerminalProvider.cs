using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Spot.Core.Storage;

namespace Spot.Core.Providers;

/// <summary>
/// RF-20/23: prefixo ">" roda o texto como comando. Sugere favoritos (por apelido) e historico.
/// "&gt;fav apelido = comando" salva um favorito; "&gt;unfav apelido" remove. Nada roda sem Enter (RNF-10).
/// </summary>
public sealed class TerminalProvider : IResultProvider
{
    private static readonly Regex FavRx = new(@"^fav\s+(?<a>\S+)\s*=\s*(?<c>.+)$", RegexOptions.IgnoreCase);
    private static readonly Regex UnfavRx = new(@"^unfav\s+(?<a>\S+)$", RegexOptions.IgnoreCase);

    private readonly LocalStore _store;
    private readonly TerminalShell _shell;
    private readonly string _prefix;

    public TerminalProvider(LocalStore store, TerminalShell shell = TerminalShell.PowerShell, string? prefix = null)
    {
        _store = store;
        _shell = shell;
        _prefix = prefix ?? DefaultPrefix(shell);
    }

    public static string DefaultPrefix(TerminalShell s) => s switch { TerminalShell.Cmd => "cmd>", TerminalShell.Wsl => "wsl>", _ => ">" };

    public string Id => "terminal:" + _shell;
    public string? Prefix => _prefix;
    public TimeSpan Budget => TimeSpan.FromMilliseconds(30);

    public async IAsyncEnumerable<Result> QueryAsync(Query query, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask;
        var text = query.Text;

        if (FavRx.Match(text) is { Success: true } f)
        {
            var alias = f.Groups["a"].Value; var cmd = f.Groups["c"].Value.Trim();
            yield return new Result($"term:{_shell}:savefav:" + alias, $"Salvar favorito \"{alias}\"", cmd, ResultGroup.Actions, 500,
                ActionKind.AppCommand, $"terminal:fav:{alias}={cmd}", IconHint: "terminal");
            yield break;
        }
        if (UnfavRx.Match(text) is { Success: true } u)
        {
            var alias = u.Groups["a"].Value;
            yield return new Result($"term:{_shell}:unfav:" + alias, $"Remover favorito \"{alias}\"", null, ResultGroup.Actions, 500,
                ActionKind.AppCommand, $"terminal:unfav:{alias}", IconHint: "terminal");
            yield break;
        }

        var favs = _store.Favorites();
        // favorito com apelido exato: roda o comando salvo
        foreach (var (alias, command) in favs)
        {
            ct.ThrowIfCancellationRequested();
            var s = text.Length == 0 ? 50 : TextMatcher.Score(text, alias);
            if (s < 60) continue;
            yield return new Result($"term:{_shell}:fav:" + alias, alias, command, ResultGroup.Actions, 400 + s, ActionKind.RunCommand, command, IconHint: "star", Shell: _shell);
        }

        if (text.Length > 0)
            yield return new Result($"term:{_shell}:run", text, "Executar no terminal (Enter) · Ctrl+Enter abre no Windows Terminal",
                ResultGroup.Actions, 450, ActionKind.RunCommand, text, IconHint: "terminal", Shell: _shell);

        var rank = 0;
        foreach (var h in _store.History(text, 20, _shell))
        {
            ct.ThrowIfCancellationRequested();
            if (h == text) continue;
            yield return new Result($"term:{_shell}:hist:" + h, h, "Histórico", ResultGroup.Actions, 300 - rank++, ActionKind.RunCommand, h, IconHint: "history", Shell: _shell);
        }
    }

    /// <summary>Se o comando e "cd destino", devolve o novo diretorio (ou null se nao for cd / nao existir).</summary>
    public static string? TryChangeDirectory(string command, string current)
    {
        var m = Regex.Match(command.Trim(), @"^(?:cd|chdir|set-location|sl)\s+(?:/d\s+)?(?<p>.+)$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var p = m.Groups["p"].Value.Trim().Trim('"', '\'');
        if (p == "~") p = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var full = Path.GetFullPath(p, current);
        return Directory.Exists(full) ? full : null;
    }
}
