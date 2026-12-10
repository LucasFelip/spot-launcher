using Spot.Core;
using Spot.Core.Conversions;
using Spot.Core.Providers;

namespace Spot.Core.Tests;

public class ConversionTests
{
    private sealed class FakeRates(Dictionary<string, decimal> r, DateTime d) : IRateSource
    {
        public Task<Quote?> GetAsync(string code, CancellationToken ct) =>
            Task.FromResult<Quote?>(r.TryGetValue(code, out var v) ? new Quote(v, d) : null);
    }

    private static async Task<List<Result>> Run(string text)
    {
        var rates = new FakeRates(new() { ["BRL"] = 1m, ["USD"] = 5m, ["EUR"] = 6m }, new DateTime(2026, 12, 8));
        var l = new List<Result>();
        await foreach (var r in new ConversionProvider(rates).QueryAsync(new Query(text, text, null), default)) l.Add(r);
        return l;
    }

    [Theory]
    [InlineData("10 km em mi", "6,213712 mi")]
    [InlineData("1 kg to lb", "2,204623 lb")]
    [InlineData("100 c em f", "212 °F")]
    [InlineData("0 k em c", "-273,15 °C")]
    [InlineData("1 gb em mb", "1.024 mb")]
    [InlineData("36 km/h em m/s", "10 m/s")]
    public async Task ConvertsUnits(string input, string expected) =>
        Assert.Equal(expected, (await Run(input)).Single().Title);

    [Fact]
    public async Task ConvertsCurrencyViaBrlWithQuoteDate()
    {
        var r = (await Run("100 usd em eur")).Single();
        Assert.Equal("83,33 EUR", r.Title);
        Assert.Contains("08/12/2026", r.Subtitle);
        Assert.Equal("83,33", r.Target);
    }

    [Fact]
    public async Task AcceptsPortugueseNamesAndDecimalComma()
    {
        Assert.Equal("26,50 BRL", (await Run("5,3 dólares para reais")).Single().Title);
    }

    [Theory]
    [InlineData("10 km em kg")]       // categorias diferentes
    [InlineData("10 foo em bar")]
    [InlineData("100 xyz em brl")]    // moeda sem cotacao
    [InlineData("abc")]
    public async Task IgnoresInvalid(string input) => Assert.Empty(await Run(input));
}

public class PtaxLiveTests
{
    // Chama a API real do Banco Central; ignora quando nao ha rede.
    [Fact, Trait("Category", "Live")]
    public async Task PtaxReturnsPlausibleDollarRate()
    {
        var src = new PtaxRateSource();
        var q = await src.GetAsync("USD", new CancellationTokenSource(15000).Token);
        if (q is null) return; // sem rede
        Assert.InRange(q.BrlPerUnit, 2m, 15m);
        Assert.True((DateTime.Today - q.Date).TotalDays <= 7);
    }
}
