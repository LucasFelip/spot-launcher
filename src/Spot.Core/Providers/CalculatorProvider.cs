using System.Runtime.CompilerServices;

namespace Spot.Core.Providers;

public sealed class CalculatorProvider : IResultProvider
{
    public string Id => "calc";
    public string? Prefix => null;
    public TimeSpan Budget => TimeSpan.FromMilliseconds(30);

    public async IAsyncEnumerable<Result> QueryAsync(Query query, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask;
        var v = Calculator.TryEvaluate(query.Text);
        if (v is null) yield break;
        // MatchScore alto: a conta aparece como primeiro item, em fonte grande
        yield return new Result("calc:result", Calculator.Format(v.Value), $"{query.Text} = (Enter copia)",
            ResultGroup.Actions, 200, ActionKind.CopyText, Calculator.FormatPlain(v.Value), IsInline: true, IconHint: "calc");
    }
}
