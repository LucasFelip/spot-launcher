using Microsoft.Data.Sqlite;

namespace Spot.Core.Files;

/// <summary>
/// <paramref name="VolumeId"/> marca itens de unidades externas. <paramref name="Offline"/> = a unidade nao esta conectada;
/// nesse caso <paramref name="Path"/> e o ultimo caminho conhecido (so para exibir/copiar).
/// </summary>
public sealed record IndexedFile(string Path, string Name, bool IsDirectory, long ModifiedTicks,
    string? VolumeId = null, string? VolumeLabel = null, bool Offline = false);

/// <param name="Removable">pendrive/cartao (true) ou disco fixo externo (false).</param>
/// <param name="OfflineSince">quando saiu (UTC); <c>default</c> se esta conectada ou e anterior ao registro da data.</param>
public sealed record VolumeRecord(string Id, string Label, string Root, bool Online, bool Removable = true, DateTime OfflineSince = default);

/// <summary>Indice de arquivos em SQLite com FTS5 (tokenizador trigram). Um writer por vez (lock interno).</summary>
public sealed class FileIndex : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly object _gate = new();
    // a busca le por uma conexao propria: no modo WAL ela nao espera o indexador terminar de gravar
    private readonly SqliteConnection _reader;
    private readonly object _readGate;

    public FileIndex(string path)
    {
        if (path != ":memory:") Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _db = new SqliteConnection($"Data Source={path}");
        _db.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA journal_size_limit=67108864;");
        Exec("""
            CREATE TABLE IF NOT EXISTS files(
                id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE, name TEXT NOT NULL,
                is_dir INTEGER NOT NULL, mtime INTEGER NOT NULL, gen INTEGER NOT NULL, volume TEXT);
            CREATE VIRTUAL TABLE IF NOT EXISTS files_fts USING fts5(name, content='files', content_rowid='id', tokenize='trigram');
            CREATE TRIGGER IF NOT EXISTS files_ai AFTER INSERT ON files BEGIN
                INSERT INTO files_fts(rowid, name) VALUES (new.id, new.name); END;
            CREATE TRIGGER IF NOT EXISTS files_ad AFTER DELETE ON files BEGIN
                INSERT INTO files_fts(files_fts, rowid, name) VALUES ('delete', old.id, old.name); END;
            DROP TRIGGER IF EXISTS files_au;
            CREATE TRIGGER files_au AFTER UPDATE OF name ON files WHEN old.name <> new.name BEGIN
                INSERT INTO files_fts(files_fts, rowid, name) VALUES ('delete', old.id, old.name);
                INSERT INTO files_fts(rowid, name) VALUES (new.id, new.name); END;
            CREATE TABLE IF NOT EXISTS volumes(
                id TEXT PRIMARY KEY, label TEXT NOT NULL, root TEXT NOT NULL, online INTEGER NOT NULL);
            """);
        // bancos criados antes das unidades externas nao tem a coluna
        if (Scalar("SELECT COUNT(*) FROM pragma_table_info('files') WHERE name='volume'") is 0L)
            Exec("ALTER TABLE files ADD COLUMN volume TEXT");
        if (Scalar("SELECT COUNT(*) FROM pragma_table_info('volumes') WHERE name='removable'") is 0L)
            Exec("ALTER TABLE volumes ADD COLUMN removable INTEGER NOT NULL DEFAULT 1; ALTER TABLE volumes ADD COLUMN offline_since INTEGER NOT NULL DEFAULT 0;");
        Exec("CREATE INDEX IF NOT EXISTS files_volume ON files(volume)");

        if (path == ":memory:") { _reader = _db; _readGate = _gate; }
        else
        {
            _reader = new SqliteConnection($"Data Source={path}");
            _reader.Open();
            _readGate = new object();
        }
    }

    /// <summary>
    /// Indice por caminho sem diferenciar maiusculas, usado para apagar uma pasta sem ler a tabela inteira.
    /// Em bancos grandes a criacao leva alguns segundos, por isso fica fora do construtor (roda junto com a varredura).
    /// </summary>
    public void EnsureIndexes()
    {
        lock (_gate) Exec("CREATE INDEX IF NOT EXISTS files_path_nocase ON files(path COLLATE NOCASE)");
    }

    // itens de uma unidade desconectada ficam sob "~offline\<id>\<relativo>", fora de qualquer letra de unidade
    private const string OfflineMarker = @"~offline\";
    private static string OfflinePrefix(string volumeId) => OfflineMarker + volumeId + @"\";
    private static string NormRoot(string root) => root.TrimEnd('\\') + @"\";

    public long Count()
    {
        lock (_gate) return (long)Scalar("SELECT COUNT(*) FROM files");
    }

    /// <summary>Insere ou atualiza uma lista numa transacao so, marcando a geracao da varredura.</summary>
    public void Upsert(IEnumerable<IndexedFile> items, long generation)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            using var cmd = _db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO files(path, name, is_dir, mtime, gen, volume) VALUES ($p,$n,$d,$m,$g,$v)
                ON CONFLICT(path) DO UPDATE SET name=excluded.name, is_dir=excluded.is_dir, mtime=excluded.mtime, gen=excluded.gen, volume=excluded.volume
                WHERE name<>excluded.name OR mtime<>excluded.mtime OR gen<>excluded.gen OR volume IS NOT excluded.volume
                """;
            var p = cmd.Parameters.Add("$p", SqliteType.Text);
            var n = cmd.Parameters.Add("$n", SqliteType.Text);
            var d = cmd.Parameters.Add("$d", SqliteType.Integer);
            var m = cmd.Parameters.Add("$m", SqliteType.Integer);
            var g = cmd.Parameters.Add("$g", SqliteType.Integer);
            var v = cmd.Parameters.Add("$v", SqliteType.Text);
            foreach (var f in items)
            {
                p.Value = f.Path; n.Value = f.Name; d.Value = f.IsDirectory ? 1 : 0; m.Value = f.ModifiedTicks; g.Value = generation;
                v.Value = (object?)f.VolumeId ?? DBNull.Value;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public void Remove(string path)
    {
        // remove o item e, se for pasta, tudo abaixo dela
        lock (_gate) DeleteSelfAndChildren(path, long.MaxValue);
    }

    /// <summary>Apaga o que existe sob <paramref name="root"/> e nao foi visto na geracao atual (arquivos removidos).</summary>
    public int RemoveStale(string root, long generation)
    {
        lock (_gate) return DeleteSelfAndChildren(root, generation);
    }

    // o proprio caminho e a faixa de tudo abaixo dele, em duas instrucoes: comparar por faixa (e nao com LIKE) usa o indice,
    // mas o SQLite do app le a tabela inteira se as duas condicoes forem unidas por OR
    private int DeleteSelfAndChildren(string path, long olderThan)
    {
        var dir = path.TrimEnd('\\');
        using var tx = _db.BeginTransaction();
        var count = Run(tx, "DELETE FROM files WHERE path = $p COLLATE NOCASE AND gen < $g", ("$p", path), ("$g", olderThan));
        count += Run(tx, "DELETE FROM files WHERE path >= $lo COLLATE NOCASE AND path < $hi COLLATE NOCASE AND gen < $g",
            ("$lo", dir + @"\"), ("$hi", dir + "]"), ("$g", olderThan));   // ']' vem logo depois de '\'
        tx.Commit();
        return count;
    }

    /// <summary>Busca por nome. 3+ caracteres usa FTS5 trigram; menos que isso, prefixo.</summary>
    public IReadOnlyList<IndexedFile> Search(string text, int limit = 60)
    {
        var q = text.Trim();
        if (q.Length == 0) return Array.Empty<IndexedFile>();
        lock (_readGate)
        {
            using var cmd = _reader.CreateCommand();
            if (q.Length >= 3 && !q.Contains('"'))
            {
                cmd.CommandText = """
                    SELECT f.path, f.name, f.is_dir, f.mtime, f.volume, v.label, v.root FROM files_fts
                    JOIN files f ON f.id = files_fts.rowid
                    LEFT JOIN volumes v ON v.id = f.volume
                    WHERE files_fts MATCH $q LIMIT $l
                    """;
                cmd.Parameters.AddWithValue("$q", "\"" + q + "\"");
            }
            else
            {
                cmd.CommandText = """
                    SELECT f.path, f.name, f.is_dir, f.mtime, f.volume, v.label, v.root FROM files f
                    LEFT JOIN volumes v ON v.id = f.volume
                    WHERE f.name LIKE $q ESCAPE '\' LIMIT $l
                    """;
                cmd.Parameters.AddWithValue("$q", EscapeLike(q) + "%");
            }
            cmd.Parameters.AddWithValue("$l", limit);
            var list = new List<IndexedFile>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var path = r.GetString(0);
                var vol = r.IsDBNull(4) ? null : r.GetString(4);
                var label = r.IsDBNull(5) ? null : r.GetString(5);
                var offline = false;
                if (vol is not null && path.StartsWith(OfflinePrefix(vol), StringComparison.OrdinalIgnoreCase))
                {
                    if (r.IsDBNull(6)) continue;
                    path = NormRoot(r.GetString(6)) + path[OfflinePrefix(vol).Length..];
                    offline = true;
                }
                list.Add(new IndexedFile(path, r.GetString(1), r.GetInt64(2) == 1, r.GetInt64(3), vol, label, offline));
            }
            return list;
        }
    }

    public IReadOnlyList<VolumeRecord> GetVolumes()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT id, label, root, online, removable, offline_since FROM volumes";
            var list = new List<VolumeRecord>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var since = r.GetInt64(5);
                list.Add(new VolumeRecord(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3) == 1, r.GetInt64(4) == 1,
                    since > 0 ? new DateTime(since, DateTimeKind.Utc) : default));
            }
            return list;
        }
    }

    /// <summary>A unidade saiu: seus itens continuam pesquisaveis, mas sob um caminho virtual (nao dependem mais da letra).</summary>
    public void SetVolumeOffline(string volumeId)
    {
        lock (_gate)
        {
            var vol = GetVolumes().FirstOrDefault(x => x.Id == volumeId);
            if (vol is null) return;
            var root = NormRoot(vol.Root);
            using var tx = _db.BeginTransaction();
            Run(tx, @"UPDATE files SET path = $off || substr(path, $len + 1) WHERE volume=$v AND path LIKE $like ESCAPE '\'",
                ("$off", OfflinePrefix(volumeId)), ("$len", root.Length), ("$v", volumeId), ("$like", EscapeLike(root) + "%"));
            Run(tx, "UPDATE volumes SET online=0, offline_since=$t WHERE id=$v", ("$v", volumeId), ("$t", DateTime.UtcNow.Ticks));
            tx.Commit();
        }
    }

    /// <summary>Apaga a unidade e todos os seus itens (ignorada, desligada na configuracao ou ausente ha tempo demais).</summary>
    public void ForgetVolume(string volumeId)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            Run(tx, "DELETE FROM files WHERE volume=$v", ("$v", volumeId));
            Run(tx, "DELETE FROM volumes WHERE id=$v", ("$v", volumeId));
            tx.Commit();
        }
    }

    /// <summary>So para testes: simula uma unidade que saiu ha mais tempo.</summary>
    internal void BackdateOfflineSince(string volumeId, DateTime utc)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            Run(tx, "UPDATE volumes SET offline_since=$t WHERE id=$v", ("$t", utc.Ticks), ("$v", volumeId));
            tx.Commit();
        }
    }

    public void ForgetAllVolumes()
    {
        foreach (var v in GetVolumes()) ForgetVolume(v.Id);
    }

    /// <summary>A unidade chegou em <paramref name="root"/> (a letra pode ser outra): traz os itens de volta para ela.</summary>
    public void SetVolumeOnline(string volumeId, string root, string label, bool removable = true)
    {
        lock (_gate)
        {
            root = NormRoot(root);
            var off = OfflinePrefix(volumeId);
            using var tx = _db.BeginTransaction();
            // sobras de uma varredura cancelada fora do lugar certo, e itens de outros discos que ocupavam esta letra
            Run(tx, @"DELETE FROM files WHERE volume=$v AND path NOT LIKE $offLike ESCAPE '\' AND path NOT LIKE $like ESCAPE '\'",
                ("$v", volumeId), ("$offLike", EscapeLike(off) + "%"), ("$like", EscapeLike(root) + "%"));
            Run(tx, @"DELETE FROM files WHERE path LIKE $like ESCAPE '\' AND (volume IS NULL OR volume<>$v)",
                ("$like", EscapeLike(root) + "%"), ("$v", volumeId));
            Run(tx, @"UPDATE files SET path = $root || substr(path, $len + 1) WHERE volume=$v AND path LIKE $offLike ESCAPE '\'",
                ("$root", root), ("$len", off.Length), ("$v", volumeId), ("$offLike", EscapeLike(off) + "%"));
            Run(tx, "INSERT OR REPLACE INTO volumes(id, label, root, online, removable, offline_since) VALUES ($v, $l, $r, 1, $k, 0)",
                ("$v", volumeId), ("$l", label), ("$r", root), ("$k", removable ? 1 : 0));
            tx.Commit();
        }
    }

    private int Run(SqliteTransaction tx, string sql, params (string Name, object Value)[] args)
    {
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        return cmd.ExecuteNonQuery();
    }

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private void Exec(string sql) { using var c = _db.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
    private object Scalar(string sql) { using var c = _db.CreateCommand(); c.CommandText = sql; return c.ExecuteScalar()!; }

    public void Dispose()
    {
        if (!ReferenceEquals(_reader, _db)) _reader.Dispose();
        _db.Dispose();
    }
}
