using Spot.Core;
using Spot.Core.Files;
using Spot.Core.Providers;

namespace Spot.Core.Tests;

public sealed class FilesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spot-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FileIndex _index;

    public FilesTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "docs"));
        Directory.CreateDirectory(Path.Combine(_dir, "node_modules", "x"));
        File.WriteAllText(Path.Combine(_dir, "docs", "Relatorio Financeiro 2026.xlsx"), "x");
        File.WriteAllText(Path.Combine(_dir, "docs", "notas.txt"), "x");
        File.WriteAllText(Path.Combine(_dir, "node_modules", "x", "financeiro.js"), "x");
        _index = new FileIndex(Path.Combine(_dir, "idx", "index.db"));
    }

    private void Scan() => new IndexService(_index, new[] { _dir }).ScanAll(CancellationToken.None);

    [Fact]
    public void ScanIndexesAndSkipsExcludedFolders()
    {
        Scan();
        var names = _index.Search("financeiro").Select(f => f.Name).ToList();
        Assert.Contains("Relatorio Financeiro 2026.xlsx", names);
        Assert.DoesNotContain("financeiro.js", names);
    }

    [Fact]
    public void SearchIsSubstringCaseInsensitive()
    {
        Scan();
        Assert.Contains(_index.Search("FINANC"), f => f.Name.StartsWith("Relatorio"));
        Assert.Contains(_index.Search("no"), f => f.Name == "notas.txt"); // < 3 letras: prefixo
    }

    [Fact]
    public void RescanRemovesDeletedFiles()
    {
        Scan();
        File.Delete(Path.Combine(_dir, "docs", "notas.txt"));
        Thread.Sleep(5);
        Scan();
        Assert.DoesNotContain(_index.Search("notas"), f => f.Name == "notas.txt");
    }

    [Fact]
    public void RemoveFolderRemovesChildren()
    {
        Scan();
        _index.Remove(Path.Combine(_dir, "docs"));
        Assert.Empty(_index.Search("notas"));
    }

    [Fact]
    public void RemoveFolderIgnoresCaseAndKeepsSiblingsWithSamePrefix()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "docs2"));
        File.WriteAllText(Path.Combine(_dir, "docs2", "notas2.txt"), "x");
        Scan();
        _index.Remove(Path.Combine(_dir, "DOCS"));
        Assert.Equal("notas2.txt", Assert.Single(_index.Search("notas")).Name);
    }

    [Fact]
    public void WatcherEventOnTheRootItselfKeepsTheIndex()
    {
        var indexer = new IndexService(_index, new[] { _dir });
        indexer.ScanAll(CancellationToken.None);
        var before = _index.Count();
        indexer.Forget(_dir);                                       // renomeacao sem o nome antigo
        indexer.Forget(_dir.ToUpperInvariant() + Path.DirectorySeparatorChar);
        Assert.Equal(before, _index.Count());
        indexer.Forget(Path.Combine(_dir, "docs", "notas.txt"));    // itens abaixo da raiz continuam sendo removidos
        Assert.Equal(before - 1, _index.Count());
    }

    [Fact]
    public void RescanKeepsSearchIndexConsistent()
    {
        Scan();
        Thread.Sleep(5);
        Scan();
        Assert.Single(_index.Search("notas"));
    }

    [Fact]
    public void ProvidersRunOutsideTheCallerThread()
    {
        var probe = new ThreadProbe();
        var caller = 0;
        // Thread dedicada, como a da interface: uma thread do pool ficaria livre no await e poderia rodar o provedor.
        var thread = new Thread(() =>
        {
            caller = Environment.CurrentManagedThreadId;
            new SearchEngine(new IResultProvider[] { probe }, new InMemoryUsageStore()).SearchAsync("x", default).GetAwaiter().GetResult();
        });
        thread.Start();
        thread.Join();
        Assert.NotEqual(0, probe.Thread);
        Assert.NotEqual(caller, probe.Thread);
    }

    private sealed class ThreadProbe : IResultProvider
    {
        public int Thread;
        public string Id => "probe";
        public string? Prefix => null;
        public TimeSpan Budget => TimeSpan.FromSeconds(5);
        public async IAsyncEnumerable<Result> QueryAsync(Query query, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            Thread = Environment.CurrentManagedThreadId;
            await Task.CompletedTask;
            yield break;
        }
    }

    [Fact]
    public async Task ProviderReturnsOpenPathResults()
    {
        Scan();
        var l = new List<Result>();
        await foreach (var r in new FilesProvider(_index).QueryAsync(new Query("relatorio", "relatorio", null), default)) l.Add(r);
        var hit = Assert.Single(l);
        Assert.Equal(ActionKind.OpenPath, hit.Action);
        Assert.EndsWith("Relatorio Financeiro 2026.xlsx", hit.Target);
    }

    [Fact]
    public void SpecialCharactersDoNotBreakQuery()
    {
        Scan();
        _ = _index.Search("50%_off");
        _ = _index.Search("a\"b c");
        _ = _index.Search("it's");
    }

    public void Dispose()
    {
        _index.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch { }
    }
}
