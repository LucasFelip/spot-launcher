using Microsoft.Win32;
using Spot.Core;
using Spot.Core.M365;
using Spot.Core.Providers;

namespace Spot.App;

/// <summary>
/// RF-10/13: Recomendacoes = recentes locais (atalhos em Recent) + lista de recentes do Office no registro
/// (inclui arquivos do SharePoint/OneDrive abertos no Word/Excel/PowerPoint) + arquivos recentes do M365 via Search API.
/// </summary>
internal static class RecentsService
{
    public static GraphProvider? Graph { get; set; }
    private static volatile IReadOnlyList<DriveFile> _m365 = Array.Empty<DriveFile>();

    private sealed record Entry(Result Result, DateTime When);

    /// <summary>Atualiza os recentes do M365 em segundo plano (usa o cache de 10 min do GraphProvider).</summary>
    public static async Task RefreshM365Async()
    {
        if (Graph is null) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            _m365 = await Graph.GetRecentFilesAsync(10, cts.Token).ConfigureAwait(false) ?? Array.Empty<DriveFile>();
        }
        catch (Exception) { /* sem rede ou sem login: mantem o que ja havia */ }
    }

    public static IReadOnlyList<Result> Load(int max = 6)
    {
        var all = new List<Entry>();
        all.AddRange(LocalRecent());
        all.AddRange(OfficeMruEntries());
        foreach (var f in _m365) all.Add(new Entry(GraphProvider.ToResult(f, 0), f.LastModified ?? DateTime.MinValue));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return all.OrderByDescending(e => e.When)
                  .Where(e => seen.Add(e.Result.Target))
                  .Take(max).Select(e => e.Result).ToList();
    }

    private static IEnumerable<Entry> LocalRecent()
    {
        var dir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        if (!Directory.Exists(dir)) yield break;

        dynamic? shell = null;
        try { shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!); } catch { }
        if (shell is null) yield break;

        foreach (var lnk in new DirectoryInfo(dir).EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc).Take(40))
        {
            string target;
            try { target = shell.CreateShortcut(lnk.FullName).TargetPath; } catch { continue; }
            if (string.IsNullOrWhiteSpace(target)) continue;
            var isDir = Directory.Exists(target);
            if (!isDir && !File.Exists(target)) continue;
            yield return new Entry(LocalResult(target, isDir), lnk.LastWriteTimeUtc);
        }
    }

    private static IEnumerable<Entry> OfficeMruEntries()
    {
        var found = new List<Entry>();
        foreach (var app in new[] { "Word", "Excel", "PowerPoint" })
        {
            try
            {
                using var root = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Office\16.0\{app}\User MRU");
                if (root is null) continue;
                foreach (var provider in root.GetSubKeyNames())
                {
                    using var mru = root.OpenSubKey($@"{provider}\File MRU");
                    if (mru is null) continue;
                    foreach (var name in mru.GetValueNames().Where(n => n.StartsWith("Item ", StringComparison.OrdinalIgnoreCase)))
                    {
                        if (mru.GetValue(name) is not string raw || OfficeMru.Parse(raw) is not { } item) continue;
                        var when = item.OpenedUtc ?? DateTime.MinValue;
                        if (item.Path.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                        {
                            var title = Uri.UnescapeDataString(Path.GetFileName(new Uri(item.Path).AbsolutePath));
                            found.Add(new Entry(new Result("m365:mru:" + item.Path, title, "Recente do Office · OneDrive / SharePoint", ResultGroup.M365, 0,
                                ActionKind.OpenM365, item.Path, IconHint: "cloudfile"), when));
                        }
                        else if (File.Exists(item.Path)) found.Add(new Entry(LocalResult(item.Path, false), when));
                    }
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or UriFormatException) { }
        }
        return found;
    }

    private static Result LocalResult(string target, bool isDir) =>
        new("file:" + target, Path.GetFileName(target.TrimEnd('\\')) is { Length: > 0 } n ? n : target,
            Path.GetDirectoryName(target.TrimEnd('\\')), ResultGroup.Files, 0, ActionKind.OpenPath, target,
            IconHint: isDir ? "folder" : "file");
}
