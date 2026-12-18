using Microsoft.Data.Sqlite;
using Spot.Core.Files;
using Spot.Core.Providers;

namespace Spot.Core.Tests;

public sealed class ExternalDrivesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "spot-drives-" + Guid.NewGuid().ToString("N"));
    private readonly FileIndex _index;
    private readonly IndexService _indexer;
    private readonly FakeSource _source = new();
    private readonly ExternalDriveService _drives;

    private sealed class FakeSource : IVolumeSource
    {
        public List<VolumeEntry> Volumes { get; } = new();
        public IReadOnlyList<VolumeEntry> List() => Volumes.ToList();
    }

    public ExternalDrivesTests()
    {
        Directory.CreateDirectory(_dir);
        _index = new FileIndex(Path.Combine(_dir, "idx", "index.db"));
        _indexer = new IndexService(_index, Array.Empty<string>());
        _drives = new ExternalDriveService(_source, _index, _indexer);
    }

    private string MakeDrive(string name, string file)
    {
        var root = Path.Combine(_dir, name);
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, file), "x");
        return root;
    }

    private static bool WaitFor(Func<bool> cond)
    {
        for (var i = 0; i < 100; i++) { if (cond()) return true; Thread.Sleep(50); }
        return cond();
    }

    [Fact]
    public void ConnectedDriveGetsIndexedAndDisconnectedOneBecomesOffline()
    {
        var root = MakeDrive("usbA", "fotos-viagem.txt");
        _source.Volumes.Add(new VolumeEntry(root, "AAAA0001", "PEN"));
        _drives.Refresh();
        Assert.True(WaitFor(() => _index.Search("viagem") is [{ Offline: false }]));

        _source.Volumes.Clear();
        _drives.Refresh();
        var hit = Assert.Single(_index.Search("viagem"));
        Assert.True(hit.Offline);
        Assert.Equal("PEN", hit.VolumeLabel);
        Assert.Equal(Path.Combine(root, "fotos-viagem.txt"), hit.Path);   // ultimo caminho conhecido
        Assert.DoesNotContain(root, _indexer.Roots, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void ReconnectingBringsItemsBackAndRescanDropsDeletedOnes()
    {
        var root = MakeDrive("usbB", "um.txt");
        File.WriteAllText(Path.Combine(root, "dois.txt"), "x");
        _source.Volumes.Add(new VolumeEntry(root, "EEEE0005", "PEN"));
        _drives.Refresh();
        Assert.True(WaitFor(() => _index.Search("dois").Count == 1));
        _source.Volumes.Clear();
        _drives.Refresh();

        File.Delete(Path.Combine(root, "dois.txt"));   // apagado em outro computador
        _source.Volumes.Add(new VolumeEntry(root, "EEEE0005", "PEN"));
        _drives.Refresh();

        Assert.True(WaitFor(() => _index.Search("dois").Count == 0));
        Assert.Contains(_index.Search("um"), f => f.Name == "um.txt" && !f.Offline);
    }

    [Fact]
    public void VolumeReturningWithAnotherLetterMovesItsItems()
    {
        var oldRoot = MakeDrive("letraE", "contrato.txt");
        _source.Volumes.Add(new VolumeEntry(oldRoot, "BBBB0002", "HD"));
        _drives.Refresh();
        Assert.True(WaitFor(() => _index.Search("contrato").Count == 1));

        // troca de letra sem passar por uma checagem vazia
        var newRoot = Path.Combine(_dir, "letraF");
        Directory.Move(oldRoot, newRoot);
        _source.Volumes.Clear();
        _source.Volumes.Add(new VolumeEntry(newRoot, "BBBB0002", "HD"));
        _drives.Refresh();

        Assert.True(WaitFor(() => _index.Search("contrato").Select(f => f.Path).SequenceEqual(new[] { Path.Combine(newRoot, "contrato.txt") })));
        Assert.False(_index.Search("contrato")[0].Offline);
    }

    [Fact]
    public void AnotherVolumeOnTheSameLetterDoesNotClobberTheOfflineOne()
    {
        var root = MakeDrive("letraG", "antigo.txt");
        _source.Volumes.Add(new VolumeEntry(root, "CCCC0003", "A"));
        _drives.Refresh();
        Assert.True(WaitFor(() => _index.Search("antigo").Count == 1));
        _drives.Dispose();
        _indexer.RemoveRoot(root);   // o indexador novo de uma reabertura nao conhece a raiz

        // app reaberto: outro disco ocupa a mesma letra
        File.Delete(Path.Combine(root, "antigo.txt"));
        File.WriteAllText(Path.Combine(root, "novo.txt"), "x");
        _source.Volumes.Clear();
        _source.Volumes.Add(new VolumeEntry(root, "DDDD0004", "B"));
        var again = new ExternalDriveService(_source, _index, _indexer);
        again.Refresh();

        Assert.True(WaitFor(() => _index.Search("novo") is [{ Offline: false }]));
        var old = Assert.Single(_index.Search("antigo"));
        Assert.True(old.Offline);
        Assert.Equal("A", old.VolumeLabel);
    }

    [Fact]
    public void OldDatabaseWithoutVolumeColumnIsMigrated()
    {
        var path = Path.Combine(_dir, "old", "index.db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open();
            using var c = db.CreateCommand();
            c.CommandText = """
                CREATE TABLE files(id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE, name TEXT NOT NULL,
                    is_dir INTEGER NOT NULL, mtime INTEGER NOT NULL, gen INTEGER NOT NULL);
                INSERT INTO files(path, name, is_dir, mtime, gen) VALUES ('C:\x\antigo.txt', 'antigo.txt', 0, 0, 0);
                """;
            c.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        using var idx = new FileIndex(path);
        Assert.Equal(1, idx.Count());
        idx.Upsert(new[] { new IndexedFile(@"D:\y\novo.txt", "novo.txt", false, 0, "V1") }, 1);
        Assert.Equal(2, idx.Count());
    }

    [Fact]
    public async Task ProviderShowsOfflineResultBelowOnlineOnesAndCopiesPath()
    {
        var root = MakeDrive("usbP", "planilha-custos.txt");
        File.WriteAllText(Path.Combine(_dir, "planilha-custos-local.txt"), "x");
        _index.Upsert(new[] { new IndexedFile(Path.Combine(_dir, "planilha-custos-local.txt"), "planilha-custos-local.txt", false, 0) }, 1);
        _source.Volumes.Add(new VolumeEntry(root, "FFFF0006", "BACKUP"));
        _drives.Refresh();
        Assert.True(WaitFor(() => _index.Search("custos").Count == 2));
        _source.Volumes.Clear();
        _drives.Refresh();

        var results = new List<Result>();
        await foreach (var r in new FilesProvider(_index).QueryAsync(new Query("planilha-custos", "planilha-custos", null), CancellationToken.None))
            results.Add(r);

        var offline = Assert.Single(results, r => r.Action == ActionKind.CopyText);
        Assert.Contains("BACKUP (desconectada)", offline.Subtitle);
        Assert.Equal(Path.Combine(root, "planilha-custos.txt"), offline.Target);
        Assert.True(results.Single(r => r.Action == ActionKind.OpenPath).MatchScore > offline.MatchScore);
    }

    private ExternalDriveService With(ExternalDriveOptions o) => new(_source, _index, _indexer, o);

    [Fact]
    public void IgnoredVolumeIsNeverIndexedByIdOrLabel()
    {
        var a = MakeDrive("ignA", "segredo-a.txt");
        var b = MakeDrive("ignB", "segredo-b.txt");
        var ok = MakeDrive("ignC", "segredo-c.txt");
        _source.Volumes.Add(new VolumeEntry(a, "1111AAAA", "PEN-A"));
        _source.Volumes.Add(new VolumeEntry(b, "2222BBBB", "Backup do Joao"));
        _source.Volumes.Add(new VolumeEntry(ok, "3333CCCC", "PEN-C"));
        With(new ExternalDriveOptions(Ignored: new[] { "1111aaaa", "backup do joao" })).Refresh();

        Assert.True(WaitFor(() => _index.Search("segredo-c").Count == 1));
        Assert.Empty(_index.Search("segredo-a"));
        Assert.Empty(_index.Search("segredo-b"));
        Assert.Equal(new[] { "3333CCCC" }, _index.GetVolumes().Select(v => v.Id));
    }

    [Fact]
    public void IgnoringAnAlreadyKnownVolumeForgetsItsItems()
    {
        var root = MakeDrive("usbI", "fatura.txt");
        _source.Volumes.Add(new VolumeEntry(root, "4444DDDD", "PEN"));
        _drives.Refresh();
        Assert.True(WaitFor(() => _index.Search("fatura").Count == 1));
        _source.Volumes.Clear();
        _drives.Refresh();   // agora offline
        Assert.True(_index.Search("fatura").Single().Offline);

        With(new ExternalDriveOptions(Ignored: new[] { "PEN" })).Refresh();   // o usuario passa a ignorar o nome

        Assert.Empty(_index.Search("fatura"));
        Assert.Empty(_index.GetVolumes());
    }

    [Fact]
    public void KindToggleSkipsRemovableOrFixedDrives()
    {
        var pen = MakeDrive("kPen", "so-no-pen.txt");
        var hd = MakeDrive("kHd", "so-no-hd.txt");
        _source.Volumes.Add(new VolumeEntry(pen, "5555EEEE", "PEN", Removable: true));
        _source.Volumes.Add(new VolumeEntry(hd, "6666FFFF", "HD", Removable: false));
        With(new ExternalDriveOptions(Removable: false)).Refresh();

        Assert.True(WaitFor(() => _index.Search("so-no-hd").Count == 1));
        Assert.Empty(_index.Search("so-no-pen"));
    }

    [Fact]
    public void DisablingAKindForgetsOfflineVolumesOfThatKind()
    {
        var pen = MakeDrive("kPen2", "pen-antigo.txt");
        _source.Volumes.Add(new VolumeEntry(pen, "7777AAAA", "PEN", Removable: true));
        _drives.Refresh();
        Assert.True(WaitFor(() => _index.Search("pen-antigo").Count == 1));
        _source.Volumes.Clear();
        _drives.Refresh();

        With(new ExternalDriveOptions(Removable: false)).Refresh();
        Assert.Empty(_index.Search("pen-antigo"));
    }

    [Fact]
    public void OfflineRetentionForgetsOnlyVolumesAbsentLongEnough()
    {
        var oldRoot = MakeDrive("rOld", "velho.txt");
        var newRoot = MakeDrive("rNew", "recente.txt");
        _source.Volumes.Add(new VolumeEntry(oldRoot, "8888AAAA", "VELHO"));
        _source.Volumes.Add(new VolumeEntry(newRoot, "9999BBBB", "NOVO"));
        _drives.Refresh();
        Assert.True(WaitFor(() => _index.Search("velho").Count == 1 && _index.Search("recente").Count == 1));
        _source.Volumes.Clear();
        _drives.Refresh();
        _index.BackdateOfflineSince("8888AAAA", DateTime.UtcNow.AddDays(-40));

        With(new ExternalDriveOptions(OfflineRetentionDays: 30)).Refresh();

        Assert.Empty(_index.Search("velho"));
        Assert.Single(_index.Search("recente"));
    }

    [Fact]
    public async Task ProviderCanHideOfflineResults()
    {
        var root = MakeDrive("usbJ", "escondido.txt");
        _source.Volumes.Add(new VolumeEntry(root, "AAAA1111", "PEN"));
        _drives.Refresh();
        Assert.True(WaitFor(() => _index.Search("escondido").Count == 1));
        _source.Volumes.Clear();
        _drives.Refresh();

        var hidden = new List<Result>();
        await foreach (var r in new FilesProvider(_index, showOffline: false).QueryAsync(new Query("escondido", "escondido", null), CancellationToken.None))
            hidden.Add(r);
        Assert.Empty(hidden);
    }

    [Fact]
    public void VolumesTableFromEarlierBuildIsMigrated()
    {
        var path = Path.Combine(_dir, "mid", "index.db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open();
            using var c = db.CreateCommand();
            c.CommandText = """
                CREATE TABLE volumes(id TEXT PRIMARY KEY, label TEXT NOT NULL, root TEXT NOT NULL, online INTEGER NOT NULL);
                INSERT INTO volumes VALUES ('V1', 'PEN', 'E:', 0);
                """;
            c.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        using var idx = new FileIndex(path);
        var v = Assert.Single(idx.GetVolumes());
        Assert.True(v.Removable);
        Assert.Equal(default, v.OfflineSince);
    }

    [Fact]
    public void RemovedRootDoesNotComeBackOnRescan()
    {
        var root = MakeDrive("usbH", "relatorio.txt");
        _indexer.AddRoot(root);
        Assert.True(WaitFor(() => _index.Search("relatorio").Count == 1));
        _indexer.RemoveRoot(root);
        _index.Remove(root);
        _indexer.ScanAll(CancellationToken.None);
        Assert.Empty(_index.Search("relatorio"));
    }

    public void Dispose()
    {
        _drives.Dispose(); _indexer.Dispose(); _index.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
