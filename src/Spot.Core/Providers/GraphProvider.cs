using System.Runtime.CompilerServices;
using System.Text.Json;
using Spot.Core.M365;
using Spot.Core.Storage;

namespace Spot.Core.Providers;

/// <summary>
/// RF-12/13: arquivos do OneDrive, SharePoint e Teams. Orcamento de 400 ms; sem login mostra "Entrar com a conta Microsoft".
/// Cache de 10 min no SQLite; sem rede, usa o cache vencido em vez de nada.
/// </summary>
public sealed class GraphProvider : IResultProvider
{
    public static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(10);

    private readonly IM365Auth _auth;
    private readonly IGraphApi _api;
    private readonly LocalStore _store;
    private readonly Func<DateTime> _clock;

    public GraphProvider(IM365Auth auth, IGraphApi api, LocalStore store, Func<DateTime>? clock = null)
    {
        _auth = auth; _api = api; _store = store; _clock = clock ?? (() => DateTime.UtcNow);
    }

    public string Id => "m365";
    public string? Prefix => null;
    public TimeSpan Budget => TimeSpan.FromMilliseconds(400);

    public async IAsyncEnumerable<Result> QueryAsync(Query query, [EnumeratorCancellation] CancellationToken ct)
    {
        if (!_auth.IsConfigured || query.Text.Length < 3) yield break;

        var token = await _auth.TryGetTokenSilentAsync(ct).ConfigureAwait(false);
        if (token is null)
        {
            yield return SignInItem();
            yield break;
        }

        var files = await SearchCachedAsync(token, query.Text, newestFirst: false, ct).ConfigureAwait(false);
        foreach (var f in files)
        {
            // posicao na resposta do Graph como desempate; abaixo dos locais com a mesma correspondencia
            var s = Math.Max(TextMatcher.Score(query.Text, f.Name), 45) - 8;
            yield return ToResult(f, s);
        }
    }

    /// <summary>RF-13: arquivos modificados recentemente (e por quem), para as Recomendacoes. Null = sem login.</summary>
    public async Task<IReadOnlyList<Result>?> GetRecentsAsync(int size, CancellationToken ct) =>
        (await GetRecentFilesAsync(size, ct).ConfigureAwait(false))?.Select(f => ToResult(f, 0)).ToList();

    public async Task<IReadOnlyList<DriveFile>?> GetRecentFilesAsync(int size, CancellationToken ct)
    {
        if (!_auth.IsConfigured) return null;
        var token = await _auth.TryGetTokenSilentAsync(ct).ConfigureAwait(false);
        if (token is null) return null;
        var files = await SearchCachedAsync(token, "*", newestFirst: true, ct, size).ConfigureAwait(false);
        return files.Take(size).ToList();
    }

    public static Result SignInItem() =>
        new("m365:signin", "Entrar com a conta Microsoft", "Buscar arquivos do OneDrive, SharePoint e Teams", ResultGroup.M365, 35,
            ActionKind.AppCommand, "m365:signin", IconHint: "account");

    private async Task<IReadOnlyList<DriveFile>> SearchCachedAsync(string token, string text, bool newestFirst, CancellationToken ct, int size = 10)
    {
        var key = $"search:{(newestFirst ? "recent" : "rank")}:{TextMatcher.Normalize(text)}";
        var cached = _store.GetCache(key);
        if (cached is { } c && _clock() - c.At < CacheTtl) return Deserialize(c.Json);
        try
        {
            var files = await _api.SearchFilesAsync(token, text, size, newestFirst, ct).ConfigureAwait(false);
            _store.SetCache(key, JsonSerializer.Serialize(files), _clock());
            return files;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return cached is { } stale ? Deserialize(stale.Json) : Array.Empty<DriveFile>();   // sem rede: cache vencido
        }
    }

    private static IReadOnlyList<DriveFile> Deserialize(string json) =>
        JsonSerializer.Deserialize<List<DriveFile>>(json) ?? new();

    public static Result ToResult(DriveFile f, double score)
    {
        var when = f.LastModified is { } d ? d.ToLocalTime().ToString("dd/MM/yyyy") : null;
        var sub = (f.LastModifiedBy, when) switch
        {
            ({ } by, { } w) => $"OneDrive / SharePoint · editado por {by} em {w}",
            (null, { } w) => $"OneDrive / SharePoint · editado em {w}",
            _ => "OneDrive / SharePoint",
        };
        return new Result("m365:" + f.Id, f.Name, sub, ResultGroup.M365, score, ActionKind.OpenM365, f.WebUrl,
            IconHint: "cloudfile");
    }
}
