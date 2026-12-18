using System.Text.Json;

namespace Spot.Core;

/// <summary>%LOCALAPPDATA%\Spot\config.json: registro do app no Entra ID, prefixos de shell e pastas indexadas.</summary>
public sealed class SpotConfig
{
    public M365Section M365 { get; set; } = new();
    public PrefixSection TerminalPrefixes { get; set; } = new();
    public List<string> IndexRoots { get; set; } = new();
    public List<string> IndexExcludes { get; set; } = new();
    /// <summary>Indexa pendrives e HDs/SSDs externos enquanto estiverem conectados.</summary>
    public bool IndexExternalDrives { get; set; } = true;

    public sealed class M365Section
    {
        public string? ClientId { get; set; }
        public string? TenantId { get; set; }
        public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId);
    }

    public sealed class PrefixSection
    {
        public string PowerShell { get; set; } = ">";
        public string Cmd { get; set; } = "cmd>";
        public string Wsl { get; set; } = "wsl>";
    }

    private static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, WriteIndented = true };

    /// <summary>Arquivo ausente ou invalido = padroes. Prefixos vazios ou repetidos voltam ao padrao (evita ambiguidade).</summary>
    public static SpotConfig Load(string path)
    {
        SpotConfig cfg;
        try { cfg = File.Exists(path) ? JsonSerializer.Deserialize<SpotConfig>(File.ReadAllText(path), Opts) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or JsonException) { cfg = new(); }

        var p = cfg.TerminalPrefixes;
        if (string.IsNullOrWhiteSpace(p.PowerShell)) p.PowerShell = ">";
        if (string.IsNullOrWhiteSpace(p.Cmd)) p.Cmd = "cmd>";
        if (string.IsNullOrWhiteSpace(p.Wsl)) p.Wsl = "wsl>";
        if (new[] { p.PowerShell, p.Cmd, p.Wsl }.Distinct(StringComparer.OrdinalIgnoreCase).Count() < 3)
            cfg.TerminalPrefixes = new PrefixSection();
        return cfg;
    }

    /// <summary>Cria um config.json de exemplo se ainda nao existir.</summary>
    public static void WriteTemplateIfMissing(string path)
    {
        if (File.Exists(path)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(new SpotConfig(), Opts));
    }
}
