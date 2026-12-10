using System.Globalization;
using System.Text.Json;

namespace Spot.Core.Conversions;

public sealed record Quote(decimal BrlPerUnit, DateTime Date);

public interface IRateSource
{
    /// <summary>Cotacao de venda PTAX em reais por unidade da moeda, ou null se indisponivel.</summary>
    Task<Quote?> GetAsync(string code, CancellationToken ct);
}

/// <summary>API PTAX do Banco Central (Olinda), com cache diario (memoria + arquivo) e busca retroativa em fins de semana/feriados.</summary>
public sealed class PtaxRateSource : IRateSource
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly string? _cachePath;
    private readonly Dictionary<string, Quote> _cache = new();
    private readonly Func<DateTime> _today;

    public PtaxRateSource(string? cachePath = null, Func<DateTime>? today = null)
    {
        _cachePath = cachePath;
        _today = today ?? (() => DateTime.Today);
        LoadCache();
    }

    public async Task<Quote?> GetAsync(string code, CancellationToken ct)
    {
        code = code.ToUpperInvariant();
        if (code == "BRL") return new Quote(1m, _today());
        lock (_cache) if (_cache.TryGetValue(code, out var q) && q.Date.Date == _today().Date) return q;

        // procura ate 7 dias para tras (fim de semana, feriado)
        for (var back = 0; back <= 7; back++)
        {
            var day = _today().AddDays(-back);
            var url = "https://olinda.bcb.gov.br/olinda/servico/PTAX/versao/v1/odata/CotacaoMoedaDia(moeda=@moeda,dataCotacao=@data)" +
                      $"?@moeda='{code}'&@data='{day:MM-dd-yyyy}'&$format=json&$orderby=dataHoraCotacao%20desc&$top=1";
            try
            {
                using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                var arr = doc.RootElement.GetProperty("value");
                if (arr.GetArrayLength() == 0) continue;
                var venda = arr[0].GetProperty("cotacaoVenda").GetDecimal();
                var quote = new Quote(venda, day.Date);
                lock (_cache) _cache[code] = quote;
                SaveCache();
                return quote;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException) { return Stale(code); }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return Stale(code); }
        }
        return Stale(code);
    }

    // sem rede: usa a ultima cotacao guardada (a UI mostra a data)
    private Quote? Stale(string code) { lock (_cache) return _cache.GetValueOrDefault(code); }

    private sealed record Entry(string Code, decimal Rate, DateTime Date);
    private void LoadCache()
    {
        try
        {
            if (_cachePath is null || !File.Exists(_cachePath)) return;
            foreach (var e in JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(_cachePath)) ?? new())
                _cache[e.Code] = new Quote(e.Rate, e.Date);
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
    }
    private void SaveCache()
    {
        try
        {
            if (_cachePath is null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            List<Entry> list;
            lock (_cache) list = _cache.Select(kv => new Entry(kv.Key, kv.Value.BrlPerUnit, kv.Value.Date)).ToList();
            File.WriteAllText(_cachePath, JsonSerializer.Serialize(list));
        }
        catch (IOException) { }
    }
}

public static class CurrencyCodes
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["brl"] = "BRL", ["real"] = "BRL", ["reais"] = "BRL", ["r$"] = "BRL",
        ["usd"] = "USD", ["dolar"] = "USD", ["dólar"] = "USD", ["dolares"] = "USD", ["dólares"] = "USD",
        ["eur"] = "EUR", ["euro"] = "EUR", ["euros"] = "EUR",
        ["gbp"] = "GBP", ["libra"] = "GBP", ["libras"] = "GBP",
        ["jpy"] = "JPY", ["iene"] = "JPY", ["ienes"] = "JPY",
        ["cad"] = "CAD", ["aud"] = "AUD", ["chf"] = "CHF", ["sek"] = "SEK", ["nok"] = "NOK", ["dkk"] = "DKK",
    };

    public static string? Resolve(string s) => Map.TryGetValue(s, out var c) ? c : null;
}
