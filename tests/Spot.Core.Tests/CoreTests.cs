using Spot.Core;
using Spot.Core.Providers;
using System.Runtime.CompilerServices;

namespace Spot.Core.Tests;

public class CalculatorTests
{
    [Theory]
    [InlineData("12*7,5+3", 93)]
    [InlineData("(1+2)*3", 9)]
    [InlineData("2^3^2", 512)]
    [InlineData("sqrt(16)", 4)]
    [InlineData("round(2,567;1)", 2.6)]
    [InlineData("50%", 0.5)]
    [InlineData("-3+5", 2)]
    [InlineData("10/4", 2.5)]
    [InlineData("2 x 3", 6)]
    public void Evaluates(string expr, double expected) =>
        Assert.Equal((decimal)expected, Calculator.TryEvaluate(expr));

    [Theory]
    [InlineData("42")]
    [InlineData("firefox")]
    [InlineData("1/0")]
    [InlineData("(1+2")]
    [InlineData("")]
    [InlineData("sqrt(-1)")]
    public void RejectsNonExpressions(string expr) => Assert.Null(Calculator.TryEvaluate(expr));

    [Fact]
    public void FormatsPtBr() => Assert.Equal("1.234,5", Calculator.Format(1234.5m));
}

public class TextMatcherTests
{
    [Fact] public void ExactBeatsPrefix() => Assert.True(TextMatcher.Score("teams", "Teams") > TextMatcher.Score("tea", "Teams"));
    [Fact] public void PrefixBeatsWordStart() => Assert.True(TextMatcher.Score("vis", "Visual Studio") > TextMatcher.Score("stu", "Visual Studio"));
    [Fact] public void InitialsMatch() => Assert.True(TextMatcher.Score("vsc", "Visual Studio Code") >= 65);
    [Fact] public void IgnoresAccents() => Assert.Equal(100, TextMatcher.Score("configuracoes", "Configurações"));
    [Fact] public void NoMatchIsZero() => Assert.Equal(0, TextMatcher.Score("zzz", "Teams"));
    [Theory]
    [InlineData("calc", "Create local library areas")]
    [InlineData("wifi", "Windows Defender Firewall com Seguranca Avancada")]
    public void ScatteredLettersDoNotMatch(string q, string text) => Assert.Equal(0, TextMatcher.Score(q, text));
    [Fact] public void FuzzySubsequence() => Assert.InRange(TextMatcher.Score("chrme", "Chrome"), 20, 40);
}

public class EngineTests
{
    private sealed class Fake(string id, TimeSpan budget, Func<Query, IEnumerable<Result>> f, string? prefix = null, TimeSpan? delay = null) : IResultProvider
    {
        public string Id => id;
        public string? Prefix => prefix;
        public TimeSpan Budget => budget;
        public async IAsyncEnumerable<Result> QueryAsync(Query q, [EnumeratorCancellation] CancellationToken ct)
        {
            if (delay is { } d) await Task.Delay(d, ct);
            foreach (var r in f(q)) yield return r;
        }
    }

    private static Result R(string id, double score, ResultGroup g = ResultGroup.Apps, bool last = false) =>
        new(id, id, null, g, score, ActionKind.OpenApp, id, AlwaysLast: last);

    private static SearchEngine Engine(IUsageStore u, params IResultProvider[] ps) => new(ps, u);

    [Fact]
    public async Task FailingProviderDoesNotBreakSearch()
    {
        var bad = new Fake("bad", TimeSpan.FromMilliseconds(50), _ => throw new InvalidOperationException());
        var ok = new Fake("ok", TimeSpan.FromMilliseconds(50), _ => new[] { R("a", 80) });
        var res = await Engine(new InMemoryUsageStore(), bad, ok).SearchAsync("x", default);
        Assert.Single(res);
    }

    [Fact]
    public async Task SlowProviderIsDroppedAfterBudget()
    {
        var slow = new Fake("slow", TimeSpan.FromMilliseconds(20), _ => new[] { R("slow", 99) }, delay: TimeSpan.FromSeconds(2));
        var ok = new Fake("ok", TimeSpan.FromMilliseconds(20), _ => new[] { R("a", 10) });
        var res = await Engine(new InMemoryUsageStore(), slow, ok).SearchAsync("x", default);
        Assert.Equal(new[] { "a" }, res.Select(r => r.Id));
    }

    [Fact]
    public async Task TiesFollowGroupOrder()
    {
        var p = new Fake("p", TimeSpan.FromSeconds(1), _ => new[] { R("act", 50, ResultGroup.Actions), R("set", 50, ResultGroup.Settings), R("app", 50) });
        var res = await Engine(new InMemoryUsageStore(), p).SearchAsync("x", default);
        Assert.Equal(new[] { "app", "set", "act" }, res.Select(r => r.Id));
    }

    [Fact]
    public async Task WebFallbackIsAlwaysLastEvenWithManyResults()
    {
        var many = new Fake("m", TimeSpan.FromSeconds(1), _ => Enumerable.Range(0, 20).Select(i => R($"r{i}", 90 - i)));
        var web = new Fake("w", TimeSpan.FromSeconds(1), _ => new[] { R("web", 0, ResultGroup.Actions, last: true) });
        var res = await Engine(new InMemoryUsageStore(), many, web).SearchAsync("x", default);
        Assert.Equal(SearchEngine.MaxResults, res.Count);
        Assert.Equal("web", res[^1].Id);
    }

    [Fact]
    public async Task UsageAndQueryLearningLiftAnItem()
    {
        var p = new Fake("p", TimeSpan.FromSeconds(1), _ => new[] { R("teams", 60), R("tea-house", 70) });
        var usage = new InMemoryUsageStore();
        var engine = Engine(usage, p);
        Assert.Equal("tea-house", (await engine.SearchAsync("tea", default))[0].Id);
        for (var i = 0; i < 3; i++) engine.RecordOpened("tea", R("teams", 60));
        Assert.Equal("teams", (await engine.SearchAsync("tea", default))[0].Id);
    }

    [Fact]
    public async Task PrefixRoutesOnlyToPrefixedProviders()
    {
        var general = new Fake("g", TimeSpan.FromSeconds(1), _ => new[] { R("general", 50) });
        var term = new Fake("t", TimeSpan.FromSeconds(1), q => new[] { R("cmd:" + q.Text, 50) }, prefix: ">");
        var res = await Engine(new InMemoryUsageStore(), general, term).SearchAsync(">dir c:", default);
        Assert.Equal(new[] { "cmd:dir c:" }, res.Select(r => r.Id));
    }

    [Fact]
    public async Task CancellationPropagates()
    {
        var p = new Fake("p", TimeSpan.FromSeconds(5), _ => new[] { R("a", 1) }, delay: TimeSpan.FromSeconds(3));
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Engine(new InMemoryUsageStore(), p).SearchAsync("x", cts.Token));
    }
}

public class ProviderTests
{
    private static async Task<List<Result>> Run(IResultProvider p, string text)
    {
        var l = new List<Result>();
        await foreach (var r in p.QueryAsync(new Query(text, text, null), default)) l.Add(r);
        return l;
    }

    [Fact]
    public async Task SettingsFindsWifiBySynonym() =>
        Assert.Contains((await Run(new SettingsProvider(), "wifi")), r => r.Target == "ms-settings:network-wifi");

    [Theory]
    [InlineData("bluetooth", "ms-settings:bluetooth")]
    [InlineData("tela", "ms-settings:display")]
    public async Task SettingsPortugueseSynonyms(string q, string uri) =>
        Assert.Equal(uri, (await Run(new SettingsProvider(), q)).OrderByDescending(r => r.MatchScore).First().Target);

    [Fact]
    public async Task CalculatorIsInlineAndPlainCopy()
    {
        var r = (await Run(new CalculatorProvider(), "12*7,5+3")).Single();
        Assert.True(r.IsInline);
        Assert.Equal("93", r.Target);
    }

    [Fact]
    public async Task DestructiveSystemCommandsRequireConfirmation()
    {
        var all = await Run(new SystemCommandsProvider(), "desligar");
        Assert.True(all.Single().RequiresConfirmation);
        Assert.False((await Run(new SystemCommandsProvider(), "bloquear")).Single().RequiresConfirmation);
    }

    [Fact]
    public async Task WebSearchEscapesAndIsLast()
    {
        var r = (await Run(new WebSearchProvider(), "c# & f#")).Single();
        Assert.True(r.AlwaysLast);
        Assert.Contains("q=c%23%20%26%20f%23", r.Target);
    }
}
