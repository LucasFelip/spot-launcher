using System.Runtime.InteropServices;
using System.Text.Json;

namespace Spot.Core.Files;

/// <summary>Uma unidade montada. <paramref name="VolumeId"/> e o numero de serie do volume (nao muda com a letra).</summary>
public sealed record VolumeEntry(string Root, string VolumeId, string Label);

public interface IVolumeSource
{
    /// <summary>Unidades externas (removiveis ou discos fixos fora do sistema) prontas para uso agora.</summary>
    IReadOnlyList<VolumeEntry> List();
}

public sealed class WindowsVolumeSource : IVolumeSource
{
    public IReadOnlyList<VolumeEntry> List()
    {
        var list = new List<VolumeEntry>();
        var system = Path.GetPathRoot(Environment.SystemDirectory);
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
                if (string.Equals(d.Name, system, StringComparison.OrdinalIgnoreCase)) continue;   // o disco do sistema ja entra pelas raizes normais
                if (!d.IsReady) continue;
                if (!GetVolumeInformationW(d.Name, null, 0, out var serial, out _, out _, null, 0)) continue;
                list.Add(new VolumeEntry(d.Name, serial.ToString("X8"), d.VolumeLabel));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return list;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeInformationW(string root, char[]? name, int nameLen, out uint serial,
        out uint maxComponent, out uint flags, char[]? fsName, int fsNameLen);
}

/// <summary>
/// Acompanha as unidades externas: indexa ao conectar e para ao desconectar. Cada volume e lembrado pelo numero de serie
/// (arquivo <c>volumes.json</c>), entao trocar a letra, ou outro disco assumir a letra, nao deixa itens velhos no indice.
/// </summary>
public sealed class ExternalDriveService : IDisposable
{
    private readonly IVolumeSource _source;
    private readonly FileIndex _index;
    private readonly IndexService _indexer;
    private readonly string _registryPath;
    private readonly Dictionary<string, string> _known;      // volumeId -> raiz em que foi indexado por ultimo
    private readonly Dictionary<string, string> _active = new(); // volumeId -> raiz ativa agora
    private readonly object _gate = new();
    private Timer? _timer;

    public ExternalDriveService(IVolumeSource source, FileIndex index, IndexService indexer, string registryPath)
    {
        _source = source; _index = index; _indexer = indexer; _registryPath = registryPath;
        _known = Load(registryPath);
    }

    /// <summary>Faz a primeira checagem e passa a conferir a cada <paramref name="interval"/> (padrao 5 s).</summary>
    public void Start(TimeSpan? interval = null)
    {
        var every = interval ?? TimeSpan.FromSeconds(5);
        _timer = new Timer(_ => Refresh(), null, TimeSpan.Zero, every);
    }

    public void Refresh()
    {
        lock (_gate)
        {
            IReadOnlyList<VolumeEntry> now;
            try { now = _source.List(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
            var changed = false;

            // saiu: para de observar e tira do indice (o item "offline" fica para uma proxima etapa)
            foreach (var (id, root) in _active.ToList())
            {
                if (now.Any(v => v.VolumeId == id && SameRoot(v.Root, root))) continue;
                _indexer.RemoveRoot(root);
                _index.Remove(root);
                _active.Remove(id);
            }

            foreach (var v in now)
            {
                if (_active.ContainsKey(v.VolumeId)) continue;

                // outro volume ocupava esta letra antes (app fechado no meio): descarta o que era dele
                foreach (var (id, root) in _known.ToList())
                    if (id != v.VolumeId && SameRoot(root, v.Root)) { _index.Remove(root); _known.Remove(id); changed = true; }
                // este volume voltou com outra letra: os caminhos antigos nao valem mais
                if (_known.TryGetValue(v.VolumeId, out var old) && !SameRoot(old, v.Root)) _index.Remove(old);

                _known[v.VolumeId] = v.Root; changed = true;
                _active[v.VolumeId] = v.Root;
                _indexer.AddRoot(v.Root);
            }

            // lembrado mas fora agora (desconectado com o app fechado): nao deixa itens fantasmas
            foreach (var (id, root) in _known.ToList())
                if (!_active.ContainsKey(id)) { _index.Remove(root); _known.Remove(id); changed = true; }

            if (changed) Save();
        }
    }

    private static bool SameRoot(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, string> Load(string path)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_registryPath))!);
            File.WriteAllText(_registryPath, JsonSerializer.Serialize(_known));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose() => _timer?.Dispose();
}
