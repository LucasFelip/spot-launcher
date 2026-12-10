using Microsoft.Data.Sqlite;

namespace Spot.Core.Storage;

/// <summary>Banco local unico (spot.db): historico da area de transferencia, historico e favoritos do terminal.</summary>
public sealed class LocalStore : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly object _gate = new();

    public LocalStore(string path)
    {
        if (path != ":memory:") Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _db = new SqliteConnection($"Data Source={path}");
        _db.Open();
        Run("PRAGMA journal_mode=WAL;");
        Run("""
            CREATE TABLE IF NOT EXISTS clips(id INTEGER PRIMARY KEY, text TEXT NOT NULL, at INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS cmd_history(id INTEGER PRIMARY KEY, command TEXT NOT NULL, at INTEGER NOT NULL, exit_code INTEGER, duration_ms INTEGER);
            CREATE TABLE IF NOT EXISTS cmd_favorites(alias TEXT PRIMARY KEY COLLATE NOCASE, command TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS m365_cache(key TEXT PRIMARY KEY, json TEXT NOT NULL, at INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
            """);
        // migracao: historico por shell (bancos antigos nao tem a coluna)
        try { Run("ALTER TABLE cmd_history ADD COLUMN shell INTEGER NOT NULL DEFAULT 0"); } catch (SqliteException) { /* ja existe */ }
    }

    // ---- configuracoes simples ----
    public string? GetSetting(string key) { lock (_gate) return Scalar("SELECT value FROM settings WHERE key=$k", ("$k", key)) as string; }
    public void SetSetting(string key, string value) =>
        Exec("INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$k", key), ("$v", value));

    // ---- area de transferencia (RF-17) ----
    public const int MaxClips = 200;

    /// <summary>Guarda o texto (ignora repetido consecutivo) e mantem so os 200 mais recentes.</summary>
    public void AddClip(string text, DateTime at)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        lock (_gate)
        {
            if (Scalar("SELECT text FROM clips ORDER BY id DESC LIMIT 1") is string last && last == text) return;
            Exec("INSERT INTO clips(text, at) VALUES($t,$a)", ("$t", text), ("$a", at.Ticks));
            Exec($"DELETE FROM clips WHERE id NOT IN (SELECT id FROM clips ORDER BY id DESC LIMIT {MaxClips})");
        }
    }

    public IReadOnlyList<(string Text, DateTime At)> SearchClips(string filter, int limit = 30)
    {
        lock (_gate)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "SELECT text, at FROM clips WHERE text LIKE $f ESCAPE '\\' ORDER BY id DESC LIMIT $l";
            c.Parameters.AddWithValue("$f", "%" + Like(filter) + "%");
            c.Parameters.AddWithValue("$l", limit);
            var list = new List<(string, DateTime)>();
            using var r = c.ExecuteReader();
            while (r.Read()) list.Add((r.GetString(0), new DateTime(r.GetInt64(1))));
            return list;
        }
    }

    public void ClearClips() => Exec("DELETE FROM clips");

    // ---- terminal (RF-23) ----
    public void AddHistory(string command, DateTime at, int? exitCode, long? durationMs, TerminalShell shell = TerminalShell.PowerShell)
    {
        if (string.IsNullOrWhiteSpace(command)) return;
        Exec("INSERT INTO cmd_history(command, at, exit_code, duration_ms, shell) VALUES($c,$a,$e,$d,$s)",
            ("$c", command), ("$s", (int)shell), ("$a", at.Ticks), ("$e", (object?)exitCode ?? DBNull.Value), ("$d", (object?)durationMs ?? DBNull.Value));
        Exec("DELETE FROM cmd_history WHERE id NOT IN (SELECT id FROM cmd_history ORDER BY id DESC LIMIT 1000)");
    }

    /// <summary>Comandos distintos, do mais recente para o mais antigo.</summary>
    public IReadOnlyList<string> History(string filter = "", int limit = 50, TerminalShell shell = TerminalShell.PowerShell)
    {
        lock (_gate)
        {
            using var c = _db.CreateCommand();
            c.CommandText = """
                SELECT command FROM cmd_history WHERE shell=$s AND command LIKE $f ESCAPE '\'
                GROUP BY command ORDER BY MAX(id) DESC LIMIT $l
                """;
            c.Parameters.AddWithValue("$f", "%" + Like(filter) + "%");
            c.Parameters.AddWithValue("$s", (int)shell);
            c.Parameters.AddWithValue("$l", limit);
            var list = new List<string>();
            using var r = c.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }
    }

    public void SetFavorite(string alias, string command) =>
        Exec("INSERT INTO cmd_favorites(alias, command) VALUES($a,$c) ON CONFLICT(alias) DO UPDATE SET command=$c", ("$a", alias), ("$c", command));

    public void RemoveFavorite(string alias) => Exec("DELETE FROM cmd_favorites WHERE alias=$a", ("$a", alias));

    public IReadOnlyList<(string Alias, string Command)> Favorites()
    {
        lock (_gate)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "SELECT alias, command FROM cmd_favorites ORDER BY alias";
            var list = new List<(string, string)>();
            using var r = c.ExecuteReader();
            while (r.Read()) list.Add((r.GetString(0), r.GetString(1)));
            return list;
        }
    }

    // ---- cache do Graph (10 min) ----
    public (string Json, DateTime At)? GetCache(string key)
    {
        lock (_gate)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "SELECT json, at FROM m365_cache WHERE key=$k";
            c.Parameters.AddWithValue("$k", key);
            using var r = c.ExecuteReader();
            return r.Read() ? (r.GetString(0), new DateTime(r.GetInt64(1), DateTimeKind.Utc)) : null;
        }
    }

    public void SetCache(string key, string json, DateTime at) =>
        Exec("INSERT INTO m365_cache(key,json,at) VALUES($k,$j,$a) ON CONFLICT(key) DO UPDATE SET json=$j, at=$a", ("$k", key), ("$j", json), ("$a", at.Ticks));

    /// <summary>Sair da conta: apaga tudo que veio do Graph.</summary>
    public void ClearCache() => Exec("DELETE FROM m365_cache");

    // ---- util ----
    private static string Like(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private void Run(string sql) { lock (_gate) { using var c = _db.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); } }

    private void Exec(string sql, params (string, object)[] ps)
    {
        lock (_gate)
        {
            using var c = _db.CreateCommand();
            c.CommandText = sql;
            foreach (var (n, v) in ps) c.Parameters.AddWithValue(n, v);
            c.ExecuteNonQuery();
        }
    }

    private object? Scalar(string sql, params (string, object)[] ps)
    {
        using var c = _db.CreateCommand();
        c.CommandText = sql;
        foreach (var (n, v) in ps) c.Parameters.AddWithValue(n, v);
        var r = c.ExecuteScalar();
        return r is DBNull ? null : r;
    }

    public void Dispose() => _db.Dispose();
}
