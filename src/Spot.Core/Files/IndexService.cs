namespace Spot.Core.Files;

/// <summary>
/// Varredura inicial, atualizacao incremental (FileSystemWatcher) e revarredura leve a cada 6 h.
/// Pastas pesadas (node_modules, .git, bin, obj) ficam de fora por padrao.
/// </summary>
public sealed class IndexService : IDisposable
{
    public static readonly string[] DefaultExcludes = { "node_modules", ".git", "bin", "obj", "$RECYCLE.BIN", "System Volume Information", "AppData" };

    private readonly FileIndex _index;
    private readonly IReadOnlyList<string> _roots;
    private readonly HashSet<string> _excludes;
    private readonly Func<bool> _shouldPause;
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly CancellationTokenSource _cts = new();
    private Timer? _rescan;
    private long _generation;
    public bool Scanning { get; private set; }
    /// <summary>Terminou uma varredura completa (o app aproveita para devolver memoria ao sistema).</summary>
    public event Action? ScanCompleted;

    public IndexService(FileIndex index, IEnumerable<string> roots, IEnumerable<string>? excludes = null, Func<bool>? shouldPause = null)
    {
        _index = index;
        _roots = roots.Where(Directory.Exists).Select(r => Path.GetFullPath(r)).ToList();
        _excludes = new HashSet<string>(excludes ?? DefaultExcludes, StringComparer.OrdinalIgnoreCase);
        _shouldPause = shouldPause ?? (() => false);
    }

    /// <summary>Comeca em segundo plano, com prioridade baixa; nao bloqueia quem chama.</summary>
    public void Start()
    {
        var t = new Thread(() => { ScanAll(_cts.Token); StartWatchers(); })
        { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Spot.IndexScan" };
        t.Start();
        _rescan = new Timer(_ => ScanAll(_cts.Token), null, TimeSpan.FromHours(6), TimeSpan.FromHours(6));
    }

    public void ScanAll(CancellationToken ct)
    {
        if (Scanning) return;
        Scanning = true;
        try
        {
            var gen = ++_generation;
            foreach (var root in _roots)
            {
                ct.ThrowIfCancellationRequested();
                ScanRoot(root, gen, ct);
            }
        }
        catch (OperationCanceledException) { return; }
        finally { Scanning = false; }
        ScanCompleted?.Invoke();
    }

    // a geracao usa o relogio (ticks) para ser sempre maior que a das varreduras de execucoes anteriores
    private void ScanRoot(string root, long gen, CancellationToken ct)
    {
        var generation = DateTime.UtcNow.Ticks + gen;
        var batch = new List<IndexedFile>(2000);
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            while (_shouldPause()) Thread.Sleep(30_000);  // bateria baixa: espera
            var dir = pending.Pop();
            try
            {
                foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint }))
                {
                    var isDir = (e.Attributes & FileAttributes.Directory) != 0;
                    if (isDir && _excludes.Contains(e.Name)) continue;
                    batch.Add(new IndexedFile(e.FullName, e.Name, isDir, e.LastWriteTimeUtc.Ticks));
                    if (isDir) pending.Push(e.FullName);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (batch.Count >= 2000) { _index.Upsert(batch, generation); batch.Clear(); Thread.Yield(); }
        }
        if (batch.Count > 0) _index.Upsert(batch, generation);
        _index.RemoveStale(root, generation);
    }

    private void StartWatchers()
    {
        foreach (var root in _roots)
        {
            try
            {
                var w = new FileSystemWatcher(root) { IncludeSubdirectories = true, InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite };
                w.Created += (_, e) => Touch(e.FullPath);
                w.Changed += (_, e) => Touch(e.FullPath);
                w.Deleted += (_, e) => _index.Remove(e.FullPath);
                w.Renamed += (_, e) => { _index.Remove(e.OldFullPath); Touch(e.FullPath); };
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException) { }
        }
    }

    private void Touch(string path)
    {
        try
        {
            if (IsExcluded(path)) return;
            FileSystemInfo i = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!i.Exists) return;
            _index.Upsert(new[] { new IndexedFile(i.FullName, i.Name, i is DirectoryInfo, i.LastWriteTimeUtc.Ticks) }, DateTime.UtcNow.Ticks);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private bool IsExcluded(string path) =>
        path.Split(Path.DirectorySeparatorChar).Any(seg => _excludes.Contains(seg));

    public void Dispose()
    {
        _cts.Cancel(); _rescan?.Dispose();
        foreach (var w in _watchers) w.Dispose();
    }
}
