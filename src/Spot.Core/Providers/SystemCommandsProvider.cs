using System.Runtime.CompilerServices;

namespace Spot.Core.Providers;

/// <summary>RF-19: bloquear, suspender, reiniciar, desligar, esvaziar lixeira (destrutivos pedem confirmacao).</summary>
public sealed class SystemCommandsProvider : IResultProvider
{
    private sealed record Cmd(string Key, string Title, string[] Names, bool Confirm);

    private static readonly Cmd[] Commands =
    {
        new("lock", "Bloquear", new[] { "bloquear", "lock", "travar tela" }, false),
        new("sleep", "Suspender", new[] { "suspender", "sleep", "dormir", "hibernar" }, false),
        new("restart", "Reiniciar", new[] { "reiniciar", "restart", "reboot" }, true),
        new("shutdown", "Desligar", new[] { "desligar", "shutdown", "power off" }, true),
        new("emptybin", "Esvaziar lixeira", new[] { "esvaziar lixeira", "lixeira", "empty recycle bin" }, true),
    };

    public string Id => "system";
    public string? Prefix => null;
    public TimeSpan Budget => TimeSpan.FromMilliseconds(30);

    public async IAsyncEnumerable<Result> QueryAsync(Query query, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask;
        foreach (var c in Commands)
        {
            var best = c.Names.Concat(new[] { c.Title }).Max(n => TextMatcher.Score(query.Text, n));
            if (best < 50) continue; // comandos de sistema: so correspondencia clara, sem busca aproximada
            yield return new Result($"system:{c.Key}", c.Title,
                c.Confirm ? "Comando do sistema · pede confirmação" : "Comando do sistema",
                ResultGroup.Actions, best, ActionKind.SystemCommand, c.Key, RequiresConfirmation: c.Confirm, IconHint: "power");
        }
    }
}
