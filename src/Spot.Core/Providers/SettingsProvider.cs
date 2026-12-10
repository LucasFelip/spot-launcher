using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Spot.Core.Providers;

public sealed class SettingsProvider : IResultProvider
{
    private sealed record Entry(string Name, string Uri, string[] Synonyms);

    private readonly Entry[] _entries;

    public SettingsProvider() : this(LoadEmbedded()) { }
    private SettingsProvider(Entry[] entries) { _entries = entries; }

    public string Id => "settings";
    public string? Prefix => null;
    public TimeSpan Budget => TimeSpan.FromMilliseconds(30);

    public async IAsyncEnumerable<Result> QueryAsync(Query query, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask;
        foreach (var e in _entries)
        {
            ct.ThrowIfCancellationRequested();
            var best = TextMatcher.Score(query.Text, e.Name);
            foreach (var s in e.Synonyms)
                best = Math.Max(best, TextMatcher.Score(query.Text, s) * 0.9); // sinonimo vale um pouco menos
            if (best < 20) continue;
            yield return new Result($"settings:{e.Uri}", e.Name, "Configurações", ResultGroup.Settings,
                best, ActionKind.OpenUri, e.Uri, IconHint: "settings");
        }
    }

    private static Entry[] LoadEmbedded()
    {
        using var s = typeof(SettingsProvider).Assembly.GetManifestResourceStream("settings.json")
            ?? throw new InvalidOperationException("settings.json nao embarcado");
        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        return JsonSerializer.Deserialize<Entry[]>(s, opts) ?? Array.Empty<Entry>();
    }
}
