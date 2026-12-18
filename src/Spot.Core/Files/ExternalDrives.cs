using System.Runtime.InteropServices;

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
/// Acompanha as unidades externas: indexa ao conectar e, ao desconectar, mantem os itens pesquisaveis como "offline".
/// Cada volume e lembrado pelo numero de serie (tabela <c>volumes</c> do indice), entao trocar a letra, ou outro disco
/// assumir a letra, nao deixa itens fantasmas nem perde o que ja foi indexado.
/// </summary>
public sealed class ExternalDriveService : IDisposable
{
    private readonly IVolumeSource _source;
    private readonly FileIndex _index;
    private readonly IndexService _indexer;
    private readonly Dictionary<string, string> _active = new(); // volumeId -> raiz ativa agora
    private readonly object _gate = new();
    private Timer? _timer;

    public ExternalDriveService(IVolumeSource source, FileIndex index, IndexService indexer)
    {
        _source = source; _index = index; _indexer = indexer;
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

            // saiu agora: para de observar e passa os itens para offline
            foreach (var (id, root) in _active.ToList())
            {
                if (now.Any(v => v.VolumeId == id && SameRoot(v.Root, root))) continue;
                _indexer.RemoveRoot(root);
                _index.SetVolumeOffline(id);
                _active.Remove(id);
            }

            // ficou marcado como conectado com o app fechado: ja saiu, ou voltou com outra letra
            foreach (var vol in _index.GetVolumes())
            {
                if (!vol.Online || _active.ContainsKey(vol.Id)) continue;
                if (now.Any(v => v.VolumeId == vol.Id && SameRoot(v.Root, vol.Root))) continue;
                _index.SetVolumeOffline(vol.Id);
            }

            foreach (var v in now)
            {
                if (_active.ContainsKey(v.VolumeId)) continue;
                _index.SetVolumeOnline(v.VolumeId, v.Root, v.Label);
                _active[v.VolumeId] = v.Root;
                _indexer.AddRoot(v.Root, v.VolumeId);
            }
        }
    }

    private static bool SameRoot(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    public void Dispose() => _timer?.Dispose();
}
