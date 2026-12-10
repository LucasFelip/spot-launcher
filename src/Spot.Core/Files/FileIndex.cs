using Microsoft.Data.Sqlite;

namespace Spot.Core.Files;

public sealed record IndexedFile(string Path, string Name, bool IsDirectory, long ModifiedTicks);

/// <summary>Indice de arquivos em SQLite com FTS5 (tokenizador trigram). Um writer por vez (lock interno).</summary>
public sealed class FileIndex : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly object _gate = new();

    public FileIndex(string path)
    {
        if (path != ":memory:") Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _db = new SqliteConnection($"Data Source={path}");
        _db.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;");
        Exec("""
            CREATE TABLE IF NOT EXISTS files(
                id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE, name TEXT NOT NULL,
                is_dir INTEGER NOT NULL, mtime INTEGER NOT NULL, gen INTEGER NOT NULL);
            CREATE VIRTUAL TABLE IF NOT EXISTS files_fts USING fts5(name, content='files', content_rowid='id', tokenize='trigram');
            CREATE TRIGGER IF NOT EXISTS files_ai AFTER INSERT ON files BEGIN
                INSERT INTO files_fts(rowid, name) VALUES (new.id, new.name); END;
            CREATE TRIGGER IF NOT EXISTS files_ad AFTER DELETE ON files BEGIN
                INSERT INTO files_fts(files_fts, rowid, name) VALUES ('delete', old.id, old.name); END;
            CREATE TRIGGER IF NOT EXISTS files_au AFTER UPDATE ON files BEGIN
                INSERT INTO files_fts(files_fts, rowid, name) VALUES ('delete', old.id, old.name);
                INSERT INTO files_fts(rowid, name) VALUES (new.id, new.name); END;
            """);
    }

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
                INSERT INTO files(path, name, is_dir, mtime, gen) VALUES ($p,$n,$d,$m,$g)
                ON CONFLICT(path) DO UPDATE SET name=excluded.name, is_dir=excluded.is_dir, mtime=excluded.mtime, gen=excluded.gen
                WHERE name<>excluded.name OR mtime<>excluded.mtime OR gen<>excluded.gen
                """;
            var p = cmd.Parameters.Add("$p", SqliteType.Text);
            var n = cmd.Parameters.Add("$n", SqliteType.Text);
            var d = cmd.Parameters.Add("$d", SqliteType.Integer);
            var m = cmd.Parameters.Add("$m", SqliteType.Integer);
            var g = cmd.Parameters.Add("$g", SqliteType.Integer);
            foreach (var f in items)
            {
                p.Value = f.Path; n.Value = f.Name; d.Value = f.IsDirectory ? 1 : 0; m.Value = f.ModifiedTicks; g.Value = generation;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public void Remove(string path)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            // remove o item e, se for pasta, tudo abaixo dela
            cmd.CommandText = "DELETE FROM files WHERE path=$p OR path LIKE $like ESCAPE '\\'";
            cmd.Parameters.AddWithValue("$p", path);
            cmd.Parameters.AddWithValue("$like", ChildrenPattern(path));
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Apaga o que existe sob <paramref name="root"/> e nao foi visto na geracao atual (arquivos removidos).</summary>
    public int RemoveStale(string root, long generation)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "DELETE FROM files WHERE gen < $g AND (path=$r OR path LIKE $like ESCAPE '\\')";
            cmd.Parameters.AddWithValue("$g", generation);
            cmd.Parameters.AddWithValue("$r", root);
            cmd.Parameters.AddWithValue("$like", ChildrenPattern(root));
            return cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Busca por nome. 3+ caracteres usa FTS5 trigram; menos que isso, prefixo.</summary>
    public IReadOnlyList<IndexedFile> Search(string text, int limit = 60)
    {
        var q = text.Trim();
        if (q.Length == 0) return Array.Empty<IndexedFile>();
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            if (q.Length >= 3 && !q.Contains('"'))
            {
                cmd.CommandText = """
                    SELECT f.path, f.name, f.is_dir, f.mtime FROM files_fts
                    JOIN files f ON f.id = files_fts.rowid
                    WHERE files_fts MATCH $q LIMIT $l
                    """;
                cmd.Parameters.AddWithValue("$q", "\"" + q + "\"");
            }
            else
            {
                cmd.CommandText = "SELECT path, name, is_dir, mtime FROM files WHERE name LIKE $q ESCAPE '\\' LIMIT $l";
                cmd.Parameters.AddWithValue("$q", EscapeLike(q) + "%");
            }
            cmd.Parameters.AddWithValue("$l", limit);
            var list = new List<IndexedFile>();
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(new IndexedFile(r.GetString(0), r.GetString(1), r.GetInt64(2) == 1, r.GetInt64(3)));
            return list;
        }
    }

    // padrao LIKE (com ESCAPE '\') para tudo abaixo de uma pasta: "<pasta escapada>\\%" -> separador literal + curinga
    private static string ChildrenPattern(string dir) => EscapeLike(dir.TrimEnd('\\')) + @"\\" + "%";

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private void Exec(string sql) { using var c = _db.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
    private object Scalar(string sql) { using var c = _db.CreateCommand(); c.CommandText = sql; return c.ExecuteScalar()!; }

    public void Dispose() => _db.Dispose();
}
