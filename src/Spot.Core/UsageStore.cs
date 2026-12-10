using System.Text.Json;

namespace Spot.Core;

/// <summary>Historico de uso: alimenta frequencia/recencia e aprendizado por consulta.</summary>
public interface IUsageStore
{
    /// <summary>Soma de exp(-idade/7d) das aberturas do item.</summary>
    double WeightedOpens(string resultId, DateTime now);
    int QueryOpens(string normalizedQuery, string resultId);
    void Record(string normalizedQuery, string resultId, DateTime now);
}

public class InMemoryUsageStore : IUsageStore
{
    private readonly List<(string Query, string Id, DateTime At)> _log = new();
    private readonly object _gate = new();

    public double WeightedOpens(string resultId, DateTime now)
    {
        lock (_gate)
            return _log.Where(e => e.Id == resultId)
                       .Sum(e => Math.Exp(-(now - e.At).TotalDays / 7.0));
    }

    public int QueryOpens(string q, string id)
    {
        lock (_gate) return _log.Count(e => e.Query == q && e.Id == id);
    }

    public void Record(string q, string id, DateTime now)
    {
        lock (_gate) _log.Add((q, id, now));
        OnChanged();
    }

    protected IReadOnlyList<(string Query, string Id, DateTime At)> Snapshot()
    {
        lock (_gate) return _log.ToList();
    }

    protected void Load(IEnumerable<(string, string, DateTime)> items)
    {
        lock (_gate) _log.AddRange(items);
    }

    protected virtual void OnChanged() { }
}

/// <summary>Persistencia simples em JSON (a Fase 2 troca por SQLite).</summary>
public sealed class JsonUsageStore : InMemoryUsageStore
{
    private sealed record Entry(string Q, string Id, DateTime At);
    private readonly string _path;

    public JsonUsageStore(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(_path))
            {
                var items = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(_path)) ?? new();
                // descarta entradas com mais de 90 dias
                Load(items.Where(e => (DateTime.UtcNow - e.At).TotalDays < 90).Select(e => (e.Q, e.Id, e.At)));
            }
        }
        catch (Exception e) when (e is IOException or JsonException) { /* historico corrompido: recomeca */ }
    }

    protected override void OnChanged()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var data = Snapshot().Select(e => new Entry(e.Query, e.Id, e.At));
            File.WriteAllText(_path, JsonSerializer.Serialize(data));
        }
        catch (IOException) { }
    }
}
