using System.Runtime.CompilerServices;
using Spot.Core.Conversions;

namespace Spot.Core.Providers;

/// <summary>RF-16: "10 km em mi", "100 usd em brl". Moeda pela PTAX do Banco Central, com data da cotacao.</summary>
public sealed class ConversionProvider : IResultProvider
{
    private readonly IRateSource _rates;
    public ConversionProvider(IRateSource rates) { _rates = rates; }

    public string Id => "convert";
    public string? Prefix => null;
    public TimeSpan Budget => TimeSpan.FromMilliseconds(400);   // inclui a chamada de rede quando nao ha cache

    public async IAsyncEnumerable<Result> QueryAsync(Query query, [EnumeratorCancellation] CancellationToken ct)
    {
        var p = ConversionParser.Parse(query.Text);
        if (p is null) yield break;

        var unit = UnitConverter.TryConvert(p.Amount, p.From, p.To);
        if (unit is { } u)
        {
            var text = UnitConverter.Format(u.Value);
            yield return Make(text + " " + u.Symbol, $"{UnitConverter.Format(p.Amount)} {p.From} = (Enter copia)", text);
            yield break;
        }

        var a = CurrencyCodes.Resolve(p.From);
        var b = CurrencyCodes.Resolve(p.To);
        if (a is null || b is null) yield break;

        var qa = await _rates.GetAsync(a, ct).ConfigureAwait(false);
        var qb = await _rates.GetAsync(b, ct).ConfigureAwait(false);
        if (qa is null || qb is null) yield break;

        var value = p.Amount * qa.BrlPerUnit / qb.BrlPerUnit;
        var date = new[] { qa.Date, qb.Date }.Min();
        var shown = value.ToString("#,0.00", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        yield return Make($"{shown} {b}", $"{UnitConverter.Format(p.Amount)} {a} · cotação PTAX de {date:dd/MM/yyyy} (Enter copia)", shown);
    }

    private static Result Make(string title, string subtitle, string copy) =>
        new("convert:result", title, subtitle, ResultGroup.Actions, 190, ActionKind.CopyText, copy, IsInline: true, IconHint: "calc");
}
