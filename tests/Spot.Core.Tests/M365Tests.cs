using System.Net;
using System.Text;
using Spot.Core;
using Spot.Core.M365;
using Spot.Core.Providers;
using Spot.Core.Storage;

namespace Spot.Core.Tests;

public class M365Tests : IDisposable
{
    private const string SampleResponse = """
    {"value":[{"searchTerms":["x"],"hitsContainers":[{"total":2,"moreResultsAvailable":false,"hits":[
      {"hitId":"1","rank":1,"resource":{"@odata.type":"#microsoft.graph.driveItem","id":"01ABC","name":"Orçamento 2026.xlsx",
        "webUrl":"https://contoso.sharepoint.com/sites/fin/Shared%20Documents/Or%C3%A7amento%202026.xlsx",
        "lastModifiedDateTime":"2026-12-01T14:30:00Z","lastModifiedBy":{"user":{"displayName":"Maria Silva"}}}},
      {"hitId":"2","rank":2,"resource":{"id":"01DEF","name":"Notas.docx","webUrl":"https://contoso-my.sharepoint.com/personal/u/Documents/Notas.docx"}},
      {"hitId":"3","resource":{"id":"x"}}
    ]}]}]}
    """;

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        public HttpRequestMessage? Last; public string? LastBody;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        { Last = r; LastBody = r.Content is null ? null : await r.Content.ReadAsStringAsync(ct); return f(r); }
    }

    private sealed class FakeAuth(string? token, bool configured = true) : IM365Auth
    {
        public bool IsConfigured => configured;
        public Task<string?> TryGetTokenSilentAsync(CancellationToken ct) => Task.FromResult(token);
        public Task<string?> SignInAsync(CancellationToken ct) => Task.FromResult(token);
    }

    private sealed class CountingApi(Func<IReadOnlyList<DriveFile>> f) : IGraphApi
    {
        public int Calls;
        public Task<IReadOnlyList<DriveFile>> SearchFilesAsync(string token, string q, int size, bool newest, CancellationToken ct)
        { Calls++; return Task.FromResult(f()); }
    }

    private readonly LocalStore _store = new(":memory:");

    [Fact]
    public void ParsesSearchResponseAndSkipsIncompleteHits()
    {
        var files = GraphApi.Parse(SampleResponse);
        Assert.Equal(2, files.Count);
        Assert.Equal("Orçamento 2026.xlsx", files[0].Name);
        Assert.Equal("Maria Silva", files[0].LastModifiedBy);
        Assert.Equal(new DateTime(2026, 12, 1, 14, 30, 0, DateTimeKind.Utc), files[0].LastModified);
        Assert.Null(files[1].LastModifiedBy);
    }

    [Fact]
    public async Task SendsBearerTokenAndDriveItemSearchBody()
    {
        var h = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(SampleResponse, Encoding.UTF8, "application/json") });
        var res = await new GraphApi(h).SearchFilesAsync("tok123", "orcamento", 10, newestFirst: false, default);
        Assert.Equal(2, res.Count);
        Assert.Equal("Bearer", h.Last!.Headers.Authorization!.Scheme);
        Assert.Equal("tok123", h.Last.Headers.Authorization.Parameter);
        Assert.Equal(GraphApi.Endpoint, h.Last.RequestUri!.ToString());
        Assert.Contains("\"entityTypes\":[\"driveItem\"]", h.LastBody);
        Assert.Contains("\"queryString\":\"orcamento\"", h.LastBody);
        Assert.DoesNotContain("sortProperties", h.LastBody);
    }

    [Fact]
    public async Task RecentsSortByLastModifiedDescendingAndNeverUseDeprecatedEndpoints()
    {
        var h = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(SampleResponse) });
        await new GraphApi(h).SearchFilesAsync("t", "*", 10, newestFirst: true, default);
        Assert.Contains("\"name\":\"lastModifiedDateTime\",\"isDescending\":true", h.LastBody);
        Assert.DoesNotContain("/me/drive/recent", h.Last!.RequestUri!.ToString());
        Assert.DoesNotContain("sharedWithMe", h.Last.RequestUri.ToString());
    }

    [Fact]
    public async Task HttpErrorThrowsHttpRequestException() =>
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            new GraphApi(new Handler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized))).SearchFilesAsync("t", "x", 5, false, default));

    private static async Task<List<Result>> Run(IResultProvider p, string text)
    {
        var l = new List<Result>();
        await foreach (var r in p.QueryAsync(new Query(text, text, null), default)) l.Add(r);
        return l;
    }

    private static DriveFile F(string n) => new("id-" + n, n, $"https://x.sharepoint.com/{n}", new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc), "Ana");

    [Fact]
    public async Task NotConfiguredReturnsNothing() =>
        Assert.Empty(await Run(new GraphProvider(new FakeAuth(null, configured: false), new CountingApi(() => new[] { F("a.docx") }), _store), "relatorio"));

    [Fact]
    public async Task NotSignedInOffersSignIn()
    {
        var r = Assert.Single(await Run(new GraphProvider(new FakeAuth(null), new CountingApi(() => Array.Empty<DriveFile>()), _store), "relatorio"));
        Assert.Equal(ActionKind.AppCommand, r.Action);
        Assert.Equal("m365:signin", r.Target);
        Assert.Equal(ResultGroup.M365, r.Group);
    }

    [Fact]
    public async Task ShortQueriesDoNotCallGraph()
    {
        var api = new CountingApi(() => new[] { F("a.docx") });
        Assert.Empty(await Run(new GraphProvider(new FakeAuth("t"), api, _store), "ab"));
        Assert.Equal(0, api.Calls);
    }

    [Fact]
    public async Task ReturnsM365ResultsWithEditorAndCachesFor10Minutes()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var api = new CountingApi(() => new[] { F("Relatorio.docx") });
        var p = new GraphProvider(new FakeAuth("t"), api, _store, () => now);

        var r = Assert.Single(await Run(p, "relatorio"));
        Assert.Equal(ActionKind.OpenM365, r.Action);
        Assert.Equal(ResultGroup.M365, r.Group);
        Assert.Contains("Ana", r.Subtitle);

        now = now.AddMinutes(9);  await Run(p, "relatorio");
        Assert.Equal(1, api.Calls);          // dentro do TTL: cache
        now = now.AddMinutes(2);  await Run(p, "relatorio");
        Assert.Equal(2, api.Calls);          // vencido: chama de novo
    }

    [Fact]
    public async Task FallsBackToStaleCacheWhenOffline()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var fail = false;
        var api = new CountingApi(() => fail ? throw new HttpRequestException("offline") : new[] { F("Relatorio.docx") });
        var p = new GraphProvider(new FakeAuth("t"), api, _store, () => now);
        await Run(p, "relatorio");
        fail = true; now = now.AddHours(2);
        Assert.Single(await Run(p, "relatorio"));
    }

    [Fact]
    public async Task OfflineWithoutCacheReturnsNothing()
    {
        var api = new CountingApi(() => throw new HttpRequestException("offline"));
        Assert.Empty(await Run(new GraphProvider(new FakeAuth("t"), api, _store), "relatorio"));
    }

    [Fact]
    public async Task RecentsNullWithoutLoginAndListedWithLogin()
    {
        Assert.Null(await new GraphProvider(new FakeAuth(null), new CountingApi(() => Array.Empty<DriveFile>()), _store).GetRecentsAsync(6, default));
        var rec = await new GraphProvider(new FakeAuth("t"), new CountingApi(() => new[] { F("a.docx"), F("b.xlsx") }), _store).GetRecentsAsync(6, default);
        Assert.Equal(2, rec!.Count);
    }

    [Theory]
    [InlineData("https://x.sharepoint.com/a/B%20c.docx", "ms-word:ofe|u|https://x.sharepoint.com/a/B%20c.docx")]
    [InlineData("https://x.sharepoint.com/a/p.PPTX", "ms-powerpoint:ofe|u|https://x.sharepoint.com/a/p.PPTX")]
    [InlineData("https://x.sharepoint.com/a/t.xlsx?web=1", "ms-excel:ofe|u|https://x.sharepoint.com/a/t.xlsx?web=1")]
    public void OfficeUriPicksTheRightApp(string url, string expected) => Assert.Equal(expected, OfficeUri.For(url));

    [Theory]
    [InlineData("https://x.sharepoint.com/a/foto.png")]
    [InlineData("nao-e-url")]
    public void OfficeUriReturnsNullForOtherFiles(string url) => Assert.Null(OfficeUri.For(url));

    [Fact]
    public void ParsesOfficeMruItems()
    {
        var ok = OfficeMru.Parse("[F00000000][T01DC1B2A3D4E5F60][O00000000]*C:\\Users\\user\\Documents\\x.docx");
        Assert.Equal("C:\\Users\\user\\Documents\\x.docx", ok!.Value.Path);
        Assert.NotNull(ok.Value.OpenedUtc);
        Assert.Equal("https://c.sharepoint.com/a.xlsx", OfficeMru.Parse("[F00000000][T01DC1B2A3D4E5F60][O00000000]*https://c.sharepoint.com/a.xlsx")!.Value.Path);
        Assert.Null(OfficeMru.Parse("lixo"));
    }

    public void Dispose() => _store.Dispose();
}
