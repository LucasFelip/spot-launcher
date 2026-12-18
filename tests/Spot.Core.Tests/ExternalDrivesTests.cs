using Spot.Core.Files;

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
        _drives = new ExternalDriveService(_source, _index, _indexer, Path.Combine(_dir, "volumes.json"));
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
    public void ConnectedDriveGetsIndexedAndDisconnectedOneIsDropped()
    {
        var root = MakeDrive("usbA", "fotos-viagem.txt");
        _source.Volumes.Add(new VolumeEntry(root, "AAAA0001", "PEN"));
        _drives.Refresh();
        Assert.True(WaitFor(() => _index.Search("viagem").Count == 1));

        _source.Volumes.Clear();
        _drives.Refresh();
        Assert.Empty(_index.Search("viagem"));
        Assert.DoesNotContain(root, _indexer.Roots, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void VolumeReturningWithAnotherLetterDropsOldPaths()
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
    }

    [Fact]
    public void RegistryDropsGhostsWhenAnotherVolumeTakesTheLetter()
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
        var again = new ExternalDriveService(_source, _index, _indexer, Path.Combine(_dir, "volumes.json"));
        again.Refresh();

        Assert.Empty(_index.Search("antigo"));
        Assert.True(WaitFor(() => _index.Search("novo").Count == 1));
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
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
