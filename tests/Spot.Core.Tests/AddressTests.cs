using Spot.Core;
using Spot.Core.Providers;
using Spot.Core.Storage;
using System.Runtime.CompilerServices;

namespace Spot.Core.Tests;

public class AddressDetectorTests
{
    [Theory]
    [InlineData("youtube.com", "https://youtube.com/")]
    [InlineData("WWW.YouTube.com", "https://www.youtube.com/")]
    [InlineData("github.com/LucasFelip", "https://github.com/LucasFelip")]
    [InlineData("lsdi.ufma.br", "https://lsdi.ufma.br/")]
    [InlineData("http://intranet", "http://intranet/")]
    [InlineData("localhost:4200", "http://localhost:4200/")]
    [InlineData("192.168.0.1", "http://192.168.0.1/")]
    [InlineData("[::1]:8080", "http://[::1]:8080/")]
    [InlineData("notas.md", "https://notas.md/")]
    public void RecognizesAddresses(string text, string expected)
    {
        Assert.True(AddressDetector.TryParse(text, out var uri));
        Assert.Equal(expected, uri!.AbsoluteUri);
    }

    [Theory]
    [InlineData("intranet")]
    [InlineData("como fazer café")]
    [InlineData("3.14")]
    [InlineData("10.5")]
    [InlineData("1.5/2")]
    [InlineData("999.1.1.1")]
    [InlineData("localhost:99999")]
    [InlineData("fulano@exemplo.com")]
    [InlineData(@"C:\temp\a.com")]
    [InlineData("javascript:alert(1)")]
    [InlineData("relatorio.docx")]
    public void LeavesTheRestToSearch(string text) => Assert.False(AddressDetector.TryParse(text, out _));
}

public class AddressSearchTests
{
    private sealed class Fixed(params Result[] results) : IResultProvider
    {
        public string Id => "fixed";
        public string? Prefix => null;
        public TimeSpan Budget => TimeSpan.FromSeconds(1);
        public async IAsyncEnumerable<Result> QueryAsync(Query q, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            foreach (var r in results) yield return r;
        }
    }

    private static Result Item(string title, ResultGroup group, double score = 100) =>
        new(title, title, null, group, score, ActionKind.OpenPath, title);

    private static Task<IReadOnlyList<Result>> Search(string text, params Result[] others) =>
        new SearchEngine([new Fixed(others), new WebSearchProvider()], new InMemoryUsageStore()).SearchAsync(text, default);

    [Fact]
    public async Task AddressComesFirstAndSearchStaysLast()
    {
        var results = await Search("youtube.com", Item("youtube.com.txt", ResultGroup.Files, 130));
        Assert.Equal("https://youtube.com/", results[0].Target);
        Assert.Contains("q=youtube.com", results[0].SecondaryTarget);
        Assert.Equal("web:search", results[^1].Id);
    }

    [Fact]
    public async Task FileWithTheSameNameComesBeforeTheAddress()
    {
        var results = await Search("notas.md", Item("Notas.md", ResultGroup.Files, 95));
        Assert.Equal("Notas.md", results[0].Title);
        Assert.Equal(AddressMatch.Domain, results[1].Address);
    }

    [Fact]
    public async Task ExplicitAddressBeatsTheFile()
    {
        var results = await Search("www.exemplo.com", Item("www.exemplo.com", ResultGroup.Files));
        Assert.Equal(AddressMatch.Explicit, results[0].Address);
    }

    [Fact]
    public async Task ListStaysWithinTheLimit()
    {
        var many = Enumerable.Range(0, 20).Select(i => Item("item" + i, ResultGroup.Files)).ToArray();
        var results = await Search("youtube.com", many);
        Assert.Equal(SearchEngine.MaxResults, results.Count);
        Assert.Equal("web:search", results[^1].Id);
    }

    [Theory]
    [InlineData("https://duckduckgo.com/?q={texto}", "https://duckduckgo.com/?q=a%20b")]
    [InlineData("file:///x?{texto}", "https://www.bing.com/search?q=a%20b")]
    [InlineData("https://sem-marcador.com", "https://www.bing.com/search?q=a%20b")]
    public void SearchUrlIsConfigurableWithSafeFallback(string template, string expected)
    {
        var config = new SpotConfig { Web = new() { SearchUrl = template } };
        Assert.Equal(expected, config.SearchUrlFor("a b"));
    }
}
