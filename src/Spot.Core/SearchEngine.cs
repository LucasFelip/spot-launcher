namespace Spot.Core;

/// <summary>Consulta todos os provedores em paralelo, isola falhas, respeita orcamentos e ordena por pontuacao.</summary>
public sealed class SearchEngine
{
    public const int MaxResults = 8;

    private readonly IReadOnlyList<IResultProvider> _providers;
    private readonly IUsageStore _usage;
    private readonly Func<DateTime> _clock;

    public SearchEngine(IEnumerable<IResultProvider> providers, IUsageStore usage, Func<DateTime>? clock = null)
    {
        _providers = providers.ToList();
        _usage = usage;
        _clock = clock ?? (() => DateTime.UtcNow);
    }

    public Query Parse(string raw)
    {
        var withPrefix = _providers
            .Where(p => p.Prefix is not null && raw.StartsWith(p.Prefix, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.Prefix!.Length)
            .FirstOrDefault();
        return withPrefix is null
            ? new Query(raw, raw.Trim(), null)
            : new Query(raw, raw[withPrefix.Prefix!.Length..].Trim(), withPrefix.Prefix);
    }

    public async Task<IReadOnlyList<Result>> SearchAsync(string raw, CancellationToken ct)
    {
        var query = Parse(raw);
        if (query.Text.Length == 0 && query.Prefix is null) return Array.Empty<Result>();

        var targets = _providers.Where(p => p.Prefix == query.Prefix).ToList();
        // os provedores locais sao sincronos (SQLite, varreduras em memoria): Task.Run tira isso da thread da interface
        var tasks = targets.Select(p => Task.Run(() => RunProviderAsync(p, query, ct))).ToList();
        var lists = await Task.WhenAll(tasks).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        var now = _clock();
        var nq = TextMatcher.Normalize(query.Text);

        var scored = lists.SelectMany(l => l)
            .Select(r => (Result: r, Total: r.MatchScore + Frequency(r.Id, now) + Learning(nq, r.Id)))
            .ToList();

        var normal = scored.Where(s => !s.Result.AlwaysLast)
            .OrderByDescending(s => s.Total)
            .ThenBy(s => (int)s.Result.Group)
            .Select(s => s.Result)
            .ToList();
        var last = scored.Where(s => s.Result.AlwaysLast).Select(s => s.Result).ToList();
        var head = TakeAddress(normal, nq);

        return head.Concat(normal.Take(MaxResults - last.Count - head.Count)).Concat(last).ToList();
    }

    // RF-25: o endereco vai para o topo; app ou arquivo com exatamente esse nome fica na frente dele,
    // a menos que o texto tenha http://, https:// ou www.
    private static List<Result> TakeAddress(List<Result> results, string nq)
    {
        var head = new List<Result>();
        if (results.FirstOrDefault(r => r.Address != AddressMatch.None) is not { } address) return head;
        results.Remove(address);
        if (address.Address == AddressMatch.Domain && results.FirstOrDefault(r =>
                r.Group is ResultGroup.Apps or ResultGroup.Files && TextMatcher.Normalize(r.Title) == nq) is { } sameName)
        {
            results.Remove(sameName);
            head.Add(sameName);
        }
        head.Add(address);
        return head;
    }

    public void RecordOpened(string rawQuery, Result result) =>
        _usage.Record(TextMatcher.Normalize(Parse(rawQuery).Text), result.Id, _clock());

    // 0-50
    private double Frequency(string id, DateTime now) => Math.Min(50, 15 * _usage.WeightedOpens(id, now));
    // 0-30
    private double Learning(string nq, string id) => Math.Min(30, 10 * _usage.QueryOpens(nq, id));

    private static async Task<List<Result>> RunProviderAsync(IResultProvider p, Query q, CancellationToken ct)
    {
        var results = new List<Result>();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(p.Budget);
        try
        {
            await foreach (var r in p.QueryAsync(q, budget.Token).WithCancellation(budget.Token).ConfigureAwait(false))
                results.Add(r);
        }
        catch (OperationCanceledException) { /* orcamento estourado ou consulta substituida: segue com o parcial */ }
        catch (Exception) { results.Clear(); } // RNF-07: falha de um provedor nao derruba a busca
        return results;
    }
}
