namespace Spot.Core.Files;

/// <summary>
/// Varredura inicial, atualizacao incremental (FileSystemWatcher) e revarredura leve a cada 6 h.
/// Pastas pesadas (node_modules, .git, bin, obj) ficam de fora por padrao.
/// </summary>
public sealed class IndexService : IDisposable
{
    public static readonly string[] DefaultExcludes = { "node_modules", ".git", "bin", "obj", "$RECYCLE.BIN", "System Volume Information", "AppData" };

    private readonly FileIndex _index;
    private readonly Dictionary<string, RootState> _roots = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _rootsGate = new();
    private readonly HashSet<string> _excludes;
    private readonly Func<bool> _shouldPause;
    private readonly CancellationTokenSource _cts = new();
    private Timer? _rescan;
    private long _generation;
    private sealed record RootState(CancellationTokenSource Cts, string? VolumeId = null)
    {
        public FileSystemWatcher? Watcher { get; set; }
    }
    public bool Scanning { get; private set; }
    /// <summary>Terminou uma varredura completa (o app aproveita para devolver memoria ao sistema).</summary>
    public event Action? ScanCompleted;

    public IndexService(FileIndex index, IEnumerable<string> roots, IEnumerable<string>? excludes = null, Func<bool>? shouldPause = null)
    {
        _index = index;
        foreach (var r in roots.Where(Directory.Exists).Select(r => Path.GetFullPath(r)))
            _roots[r] = new RootState(CancellationTokenSource.CreateLinkedTokenSource(_cts.Token));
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
            _index.EnsureIndexes();
            var gen = ++_generation;
            KeyValuePair<string, RootState>[] snapshot;
            lock (_rootsGate) snapshot = _roots.ToArray();
            foreach (var (root, state) in snapshot)
            {
                ct.ThrowIfCancellationRequested();
                try { ScanRoot(root, gen, CancellationTokenSource.CreateLinkedTokenSource(ct, state.Cts.Token).Token, state.VolumeId); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }   // so esta raiz foi removida
            }
        }
        catch (OperationCanceledException) { return; }
        finally { Scanning = false; }
        ScanCompleted?.Invoke();
    }

    // a geracao usa o relogio (ticks) para ser sempre maior que a das varreduras de execucoes anteriores
    private void ScanRoot(string root, long gen, CancellationToken ct, string? volumeId = null)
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
                    batch.Add(new IndexedFile(e.FullName, e.Name, isDir, e.LastWriteTimeUtc.Ticks, volumeId));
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
        KeyValuePair<string, RootState>[] snapshot;
        lock (_rootsGate) snapshot = _roots.ToArray();
        foreach (var (root, state) in snapshot) StartWatcher(root, state);
    }

    private void StartWatcher(string root, RootState state)
    {
        try
        {
            var w = new FileSystemWatcher(root) { IncludeSubdirectories = true, InternalBufferSize = 64 * 1024,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite };
            w.Created += (_, e) => Touch(e.FullPath);
            w.Changed += (_, e) => Touch(e.FullPath);
            w.Deleted += (_, e) => Forget(e.FullPath);
            w.Renamed += (_, e) => { Forget(e.OldFullPath); Touch(e.FullPath); };
            w.EnableRaisingEvents = true;
            lock (_rootsGate)
            {
                if (state.Cts.IsCancellationRequested) { w.Dispose(); return; }   // raiz removida durante a criacao
                state.Watcher = w;
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException) { }
    }

    /// <summary>Raizes em uso (as configuradas mais as unidades externas adicionadas em execucao).</summary>
    public IReadOnlyList<string> Roots { get { lock (_rootsGate) return _roots.Keys.ToList(); } }

    /// <summary>Passa a indexar uma raiz nova (ex.: unidade que acabou de ser conectada): varredura em segundo plano e watcher.</summary>
    public void AddRoot(string root, string? volumeId = null)
    {
        root = Path.GetFullPath(root);
        RootState state;
        lock (_rootsGate)
        {
            if (_roots.ContainsKey(root) || _cts.IsCancellationRequested) return;
            state = new RootState(CancellationTokenSource.CreateLinkedTokenSource(_cts.Token), volumeId);
            _roots[root] = state;
        }
        var t = new Thread(() =>
        {
            try { ScanRoot(root, Interlocked.Increment(ref _generation), state.Cts.Token, volumeId); }
            catch (OperationCanceledException) { return; }
            if (!state.Cts.IsCancellationRequested) StartWatcher(root, state);
            ScanCompleted?.Invoke();
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Spot.IndexScan." + root };
        t.Start();
    }

    /// <summary>Para de observar uma raiz (cancela varredura e watcher). Nao mexe nos itens ja indexados.</summary>
    public void RemoveRoot(string root)
    {
        root = Path.GetFullPath(root);
        RootState? state;
        lock (_rootsGate)
        {
            if (!_roots.Remove(root, out state)) return;
            state.Watcher?.Dispose();
            state.Watcher = null;
            state.Cts.Cancel();
        }
    }

    // Um evento do watcher nunca apaga uma raiz inteira: quando o Windows entrega o nome novo de uma renomeacao sem o
    // antigo, o .NET informa o caminho antigo vazio, ou seja, a propria raiz. Quem tira uma raiz do indice e a varredura
    // ou a desconexao da unidade. Pastas ignoradas (AppData, node_modules...) apagam temporarios o tempo todo e nada
    // delas esta no indice.
    internal void Forget(string path)
    {
        if (IsRoot(path) || IsExcluded(Path.GetDirectoryName(path) ?? path)) return;
        _index.Remove(path);
    }

    private bool IsRoot(string path)
    {
        var p = path.TrimEnd('\\');
        lock (_rootsGate) return _roots.Keys.Any(r => r.TrimEnd('\\').Equals(p, StringComparison.OrdinalIgnoreCase));
    }

    private void Touch(string path)
    {
        try
        {
            if (IsExcluded(path)) return;
            FileSystemInfo i = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!i.Exists) return;
            _index.Upsert(new[] { new IndexedFile(i.FullName, i.Name, i is DirectoryInfo, i.LastWriteTimeUtc.Ticks, VolumeOf(i.FullName)) }, DateTime.UtcNow.Ticks);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private string? VolumeOf(string path)
    {
        lock (_rootsGate)
            return _roots.FirstOrDefault(kv => kv.Value.VolumeId is not null
                && path.StartsWith(kv.Key, StringComparison.OrdinalIgnoreCase)).Value?.VolumeId;
    }

    // so vale o trecho abaixo da raiz, como na varredura: uma raiz dentro de "AppData" continua sendo observada
    private bool IsExcluded(string path)
    {
        string? root;
        lock (_rootsGate)
            root = _roots.Keys.FirstOrDefault(r => path.StartsWith(r, StringComparison.OrdinalIgnoreCase));
        return path[(root?.Length ?? 0)..].Split(Path.DirectorySeparatorChar).Any(seg => _excludes.Contains(seg));
    }

    public void Dispose()
    {
        _cts.Cancel(); _rescan?.Dispose();
        lock (_rootsGate) foreach (var st in _roots.Values) st.Watcher?.Dispose();
    }
}
