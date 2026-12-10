using System.Runtime.CompilerServices;

namespace Spot.Core.Providers;

/// <summary>RF-18: busca na web como ultimo resultado, sempre disponivel.</summary>
public sealed class WebSearchProvider : IResultProvider
{
    public string Id => "web";
    public string? Prefix => null;
    public TimeSpan Budget => TimeSpan.FromMilliseconds(30);

    public async IAsyncEnumerable<Result> QueryAsync(Query query, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask;
        if (query.Text.Length == 0) yield break;
        var url = "https://www.bing.com/search?q=" + Uri.EscapeDataString(query.Text);
        yield return new Result("web:search", $"Pesquisar na web por \"{query.Text}\"", "Abre no navegador padrão",
            ResultGroup.Actions, 0, ActionKind.OpenUri, url, AlwaysLast: true, IconHint: "web");
    }
}
