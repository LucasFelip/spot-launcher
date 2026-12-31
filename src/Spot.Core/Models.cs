namespace Spot.Core;

/// <summary>Ordem de desempate dos grupos (spec: Apps, Configuracoes, Arquivos locais, M365, Acoes).</summary>
public enum ResultGroup { Apps = 0, Settings = 1, Files = 2, M365 = 3, Actions = 4 }

/// <summary>O que a UI deve fazer ao ativar o resultado.</summary>
public enum ActionKind
{
    OpenApp,        // Target = AUMID (Store) ou caminho/atalho (Win32)
    OpenPath,       // Target = caminho de arquivo/pasta (abre com o app padrao)
    OpenM365,       // Target = webUrl de um arquivo do M365 (app do Office instalado, senao navegador)
    OpenUri,        // Target = ms-settings:..., shell:::{GUID}, http(s)://...
    CopyText,       // Target = texto a copiar (resultado da conta)
    RunCommand,     // Target = comando de terminal (abre o painel)
    AppCommand,     // Target = clipboard:pause | clipboard:resume | clipboard:clear
    SystemCommand,  // Target = lock | sleep | restart | shutdown | emptybin
}

/// <summary>Shell de um comando de terminal (RF-24): prefixos ">" PowerShell, "cmd>" cmd, "wsl>" WSL.</summary>
public enum TerminalShell { PowerShell = 0, Cmd = 1, Wsl = 2 }

/// <summary>RF-25: o resultado abre um endereco digitado; Explicit = com http://, https:// ou www.</summary>
public enum AddressMatch { None, Domain, Explicit }

public sealed record Query(string Raw, string Text, string? Prefix);

public sealed record Result(
    string Id,
    string Title,
    string? Subtitle,
    ResultGroup Group,
    double MatchScore,
    ActionKind Action,
    string Target,
    bool RequiresConfirmation = false,
    bool AlwaysLast = false,
    bool IsInline = false,
    string? IconHint = null,
    TerminalShell? Shell = null,
    AddressMatch Address = AddressMatch.None,
    string? SecondaryTarget = null);   // Ctrl+Enter

public interface IResultProvider
{
    string Id { get; }
    /// <summary>">" no terminal, "cb " no clipboard; null = busca geral.</summary>
    string? Prefix { get; }
    /// <summary>Tempo maximo antes de o motor seguir sem o provedor.</summary>
    TimeSpan Budget { get; }
    IAsyncEnumerable<Result> QueryAsync(Query query, CancellationToken ct);
}
