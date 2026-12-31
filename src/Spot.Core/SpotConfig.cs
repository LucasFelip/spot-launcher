using System.Text.Json;

namespace Spot.Core;

/// <summary>%LOCALAPPDATA%\Spot\config.json: registro do app no Entra ID, prefixos de shell e pastas indexadas.</summary>
public sealed class SpotConfig
{
    public const string DefaultSearchUrl = "https://www.bing.com/search?q={texto}";

    public M365Section M365 { get; set; } = new();
    public WebSection Web { get; set; } = new();
    public PrefixSection TerminalPrefixes { get; set; } = new();
    public List<string> IndexRoots { get; set; } = new();
    public List<string> IndexExcludes { get; set; } = new();
    /// <summary>Chave geral: indexa pendrives e HDs/SSDs externos enquanto estiverem conectados. Desligada, apaga o que ja foi indexado deles.</summary>
    public bool IndexExternalDrives { get; set; } = true;
    /// <summary>Pendrives e cartoes de memoria.</summary>
    public bool IndexRemovableDrives { get; set; } = true;
    /// <summary>HDs e SSDs externos (o Windows os trata como discos fixos).</summary>
    public bool IndexFixedDrives { get; set; } = true;
    /// <summary>Volumes que nunca entram no indice, pelo numero de serie (ex.: "A1B2C3D4") ou pelo nome da unidade.</summary>
    public List<string> IgnoredVolumes { get; set; } = new();
    /// <summary>Esquece unidades desconectadas ha mais de N dias (0 = guardar para sempre).</summary>
    public int OfflineRetentionDays { get; set; }
    /// <summary>Mostra na busca os arquivos de unidades desconectadas.</summary>
    public bool ShowOfflineResults { get; set; } = true;

    public sealed class WebSection
    {
        /// <summary>Buscador: URL https com {texto} no lugar do termo.</summary>
        public string SearchUrl { get; set; } = DefaultSearchUrl;
    }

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

        if (cfg.OfflineRetentionDays < 0) cfg.OfflineRetentionDays = 0;
        cfg.IgnoredVolumes ??= new();
        cfg.Web ??= new();

        var p = cfg.TerminalPrefixes;
        if (string.IsNullOrWhiteSpace(p.PowerShell)) p.PowerShell = ">";
        if (string.IsNullOrWhiteSpace(p.Cmd)) p.Cmd = "cmd>";
        if (string.IsNullOrWhiteSpace(p.Wsl)) p.Wsl = "wsl>";
        if (new[] { p.PowerShell, p.Cmd, p.Wsl }.Distinct(StringComparer.OrdinalIgnoreCase).Count() < 3)
            cfg.TerminalPrefixes = new PrefixSection();
        return cfg;
    }

    /// <summary>Endereco de busca para o texto; um modelo invalido vale como o padrao.</summary>
    public string SearchUrlFor(string text)
    {
        var template = Web.SearchUrl;
        if (template is null || !template.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || !template.Contains("{texto}"))
            template = DefaultSearchUrl;
        return template.Replace("{texto}", Uri.EscapeDataString(text));
    }

    /// <summary>Cria um config.json de exemplo se ainda nao existir.</summary>
    public static void WriteTemplateIfMissing(string path)
    {
        if (File.Exists(path)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(new SpotConfig(), Opts));
    }
}
