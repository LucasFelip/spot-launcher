using System.Runtime.CompilerServices;
using Spot.Core.Files;

namespace Spot.Core.Providers;

/// <summary>RF-09: busca arquivos e pastas por nome no indice proprio.</summary>
public sealed class FilesProvider : IResultProvider
{
    private readonly FileIndex _index;
    private readonly bool _showOffline;
    public FilesProvider(FileIndex index, bool showOffline = true) { _index = index; _showOffline = showOffline; }

    public string Id => "files";
    public string? Prefix => null;
    public TimeSpan Budget => TimeSpan.FromMilliseconds(30);

    public async IAsyncEnumerable<Result> QueryAsync(Query query, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask;
        if (query.Text.Length < 2) yield break;
        foreach (var f in _index.Search(query.Text))
        {
            ct.ThrowIfCancellationRequested();
            var s = TextMatcher.Score(query.Text, f.Name);
            if (s < 40) continue;
            if (f.Offline)
            {
                if (!_showOffline) continue;
                // unidade desconectada: Enter copia o ultimo caminho conhecido; fica abaixo dos itens disponiveis
                yield return new Result("file:" + f.Path, f.Name,
                    $"{f.VolumeLabel ?? "Unidade externa"} (desconectada) · {Path.GetDirectoryName(f.Path)}",
                    ResultGroup.Files, s - 15, ActionKind.CopyText, f.Path, IconHint: "cloudfile");
                continue;
            }
            // arquivos ficam um pouco abaixo de apps/configuracoes com a mesma correspondencia
            yield return new Result("file:" + f.Path, f.Name, Path.GetDirectoryName(f.Path), ResultGroup.Files,
                s - 5, ActionKind.OpenPath, f.Path, IconHint: f.IsDirectory ? "folder" : "file");
        }
    }
}

/// <summary>RF-10: lista de recentes quando a caixa esta vazia (lida de uma fonte injetada).</summary>
public sealed record RecentItem(string Path, DateTime OpenedAt);
