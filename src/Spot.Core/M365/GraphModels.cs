namespace Spot.Core.M365;

public sealed record DriveFile(string Id, string Name, string WebUrl, DateTime? LastModified, string? LastModifiedBy);

public interface IM365Auth
{
    /// <summary>Ha registro de aplicativo (clientId/tenantId) configurado?</summary>
    bool IsConfigured { get; }
    /// <summary>Token sem interacao (conta ja conectada no Windows via WAM); null se for preciso entrar.</summary>
    Task<string?> TryGetTokenSilentAsync(CancellationToken ct);
    /// <summary>Abre o login do sistema (WAM).</summary>
    Task<string?> SignInAsync(CancellationToken ct);
}

public interface IGraphApi
{
    /// <summary>Microsoft Search (driveItem): OneDrive, SharePoint e arquivos dos canais do Teams.</summary>
    Task<IReadOnlyList<DriveFile>> SearchFilesAsync(string token, string query, int size, bool newestFirst, CancellationToken ct);
}
