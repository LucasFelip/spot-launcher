using System.Runtime.CompilerServices;

namespace Spot.Core.Providers;

/// <summary>RF-18: busca na web como ultimo resultado, sempre disponivel. RF-25: abre enderecos digitados.</summary>
public sealed class WebSearchProvider(SpotConfig? config = null) : IResultProvider
{
    private readonly SpotConfig _config = config ?? new SpotConfig();

    public string Id => "web";
    public string? Prefix => null;
    public TimeSpan Budget => TimeSpan.FromMilliseconds(30);

    public async IAsyncEnumerable<Result> QueryAsync(Query query, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask;
        if (query.Text.Length == 0) yield break;
        var search = _config.SearchUrlFor(query.Text);

        if (AddressDetector.TryParse(query.Text, out var uri))
        {
            var url = uri!.AbsoluteUri;
            yield return new Result("url:" + url, $"Abrir {query.Text}", url,
                ResultGroup.Actions, 100, ActionKind.OpenUri, url, IconHint: "url",
                Address: AddressDetector.HasExplicitPrefix(query.Text) ? AddressMatch.Explicit : AddressMatch.Domain,
                SecondaryTarget: search);
        }

        yield return new Result("web:search", $"Pesquisar na web por \"{query.Text}\"", "Abre no navegador padrão",
            ResultGroup.Actions, 0, ActionKind.OpenUri, search, AlwaysLast: true, IconHint: "web");
    }
}
