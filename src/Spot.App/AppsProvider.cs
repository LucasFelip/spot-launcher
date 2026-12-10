using System.Runtime.CompilerServices;
using Spot.Core;

namespace Spot.App;

/// <summary>
/// RF-06: lista a pasta virtual shell:AppsFolder (apps Win32 + Store, mesmos nomes do Iniciar).
/// Lista em cache; recarregada em segundo plano quando as pastas do menu Iniciar mudam.
/// </summary>
internal sealed class AppsProvider : IResultProvider, IDisposable
{
    private sealed record AppEntry(string Name, string ParsingName);

    private volatile AppEntry[] _apps = Array.Empty<AppEntry>();
    private readonly List<FileSystemWatcher> _watchers = new();
    private int _dirty = 1;
    private int _loading;

    public string Id => "apps";
    public string? Prefix => null;
    public TimeSpan Budget => TimeSpan.FromMilliseconds(30);
    public int Count => _apps.Length;

    public AppsProvider()
    {
        foreach (var dir in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
        })
        {
            if (!Directory.Exists(dir)) continue;
            var w = new FileSystemWatcher(dir) { IncludeSubdirectories = true, EnableRaisingEvents = true };
            FileSystemEventHandler h = (_, _) => Volatile.Write(ref _dirty, 1);
            w.Created += h; w.Deleted += h; w.Changed += h;
            w.Renamed += (_, _) => Volatile.Write(ref _dirty, 1);
            _watchers.Add(w);
        }
    }

    /// <summary>Chamado ao mostrar a janela: recarrega em segundo plano se algo mudou. Apps da Store: revarredura a cada 10 min.</summary>
    private DateTime _lastLoad = DateTime.MinValue;
    public void RefreshIfNeeded()
    {
        var stale = DateTime.UtcNow - _lastLoad > TimeSpan.FromMinutes(10);
        if (Volatile.Read(ref _dirty) == 0 && !stale) return;
        if (Interlocked.Exchange(ref _loading, 1) == 1) return;
        Volatile.Write(ref _dirty, 0);
        var t = new Thread(() =>
        {
            try { _apps = Enumerate(); _lastLoad = DateTime.UtcNow; }
            catch { Volatile.Write(ref _dirty, 1); }
            finally { Volatile.Write(ref _loading, 0); }
        }) { IsBackground = true, Name = "Spot.AppsScan" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    private static AppEntry[] Enumerate()
    {
        var shellType = Type.GetTypeFromProgID("Shell.Application")!;
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic folder = shell.NameSpace("shell:AppsFolder");
        var list = new List<AppEntry>();
        foreach (dynamic item in folder.Items())
        {
            string name = item.Name;
            string path = item.Path;
            if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(path)) list.Add(new AppEntry(name, path));
        }
        return list.GroupBy(a => a.ParsingName).Select(g => g.First()).ToArray();
    }

    public async IAsyncEnumerable<Result> QueryAsync(Query query, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask;
        foreach (var a in _apps)
        {
            ct.ThrowIfCancellationRequested();
            var s = TextMatcher.Score(query.Text, a.Name);
            if (s < 20) continue;
            yield return new Result("app:" + a.ParsingName, a.Name, "Aplicativo", ResultGroup.Apps, s,
                ActionKind.OpenApp, a.ParsingName, IconHint: "app");
        }
    }

    public void Dispose() { foreach (var w in _watchers) w.Dispose(); }
}
