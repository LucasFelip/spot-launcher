using System.Text.Json;
using Spot.Core.Storage;

namespace Spot.Core;

/// <summary>
/// RF-08 / RF-11: acoes por item (Ctrl+K). Cada acao e um <see cref="Result"/> comum, entao a UI reaproveita a lista.
/// Acoes "item:*" sao AppCommand e executadas pelo app; as demais reutilizam ActionKind existentes.
/// </summary>
public static class ResultActions
{
    public const string Prefix = "item:";

    public static bool HasActions(Result r) => r.Action is ActionKind.OpenApp or ActionKind.OpenPath or ActionKind.OpenM365;

    public static IReadOnlyList<Result> For(Result r, bool isPinned)
    {
        var list = new List<Result>();
        if (!HasActions(r)) return list;
        int n = 0;
        Result A(string title, string? sub, ActionKind kind, string target, string icon) =>
            new($"act:{n++}:{r.Id}", title, sub, ResultGroup.Actions, 100 - n, kind, target, IconHint: icon);

        list.Add(A("Abrir", null, r.Action, r.Target, "open"));
        switch (r.Action)
        {
            case ActionKind.OpenApp:
                list.Add(A("Abrir como administrador", "Pede confirmação do Windows (UAC)", ActionKind.AppCommand, $"{Prefix}admin:{r.Target}", "shield"));
                if (Path.IsPathRooted(r.Target))
                    list.Add(A("Abrir local do arquivo", r.Target, ActionKind.AppCommand, $"{Prefix}reveal:{r.Target}", "reveal"));
                break;
            case ActionKind.OpenPath:
                list.Add(A("Abrir com…", "Escolher o aplicativo", ActionKind.AppCommand, $"{Prefix}openwith:{r.Target}", "openwith"));
                list.Add(A("Mostrar no Explorer", r.Target, ActionKind.AppCommand, $"{Prefix}reveal:{r.Target}", "reveal"));
                list.Add(A("Copiar caminho", r.Target, ActionKind.CopyText, r.Target, "copy"));
                break;
            case ActionKind.OpenM365:
                list.Add(A("Abrir no navegador", null, ActionKind.OpenUri, r.Target, "web"));
                list.Add(A("Copiar link", r.Target, ActionKind.CopyText, r.Target, "copy"));
                break;
        }
        list.Add(isPinned
            ? A("Desafixar", "Remover das Recomendações", ActionKind.AppCommand, $"{Prefix}unpin:{r.Id}", "pin")
            : A("Fixar", "Manter no topo das Recomendações", ActionKind.AppCommand, $"{Prefix}pin:{r.Id}", "pin"));
        return list;
    }

    /// <summary>Se for um comando "item:verbo:payload", devolve (verbo, payload).</summary>
    public static (string Verb, string Payload)? ParseCommand(string target)
    {
        if (!target.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var rest = target[Prefix.Length..];
        var i = rest.IndexOf(':');
        return i < 0 ? null : (rest[..i], rest[(i + 1)..]);
    }
}

/// <summary>Itens fixados nas Recomendacoes; guardados como JSON em settings (cabem dezenas, sem tabela propria).</summary>
public sealed class PinStore
{
    private const string Key = "pins";
    private const int Max = 12;
    private readonly LocalStore _store;
    public PinStore(LocalStore store) { _store = store; }

    public IReadOnlyList<Result> All()
    {
        try { return JsonSerializer.Deserialize<List<Result>>(_store.GetSetting(Key) ?? "[]") ?? new(); }
        catch (JsonException) { return new List<Result>(); }
    }

    public bool IsPinned(string id) => All().Any(p => p.Id == id);

    public void Pin(Result r)
    {
        var list = All().Where(p => p.Id != r.Id).ToList();
        list.Add(r with { MatchScore = 0, RequiresConfirmation = false, AlwaysLast = false });
        _store.SetSetting(Key, JsonSerializer.Serialize(list.TakeLast(Max).ToList()));
    }

    public void Unpin(string id) =>
        _store.SetSetting(Key, JsonSerializer.Serialize(All().Where(p => p.Id != id).ToList()));
}
