using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;
using Spot.Core.M365;

namespace Spot.App;

/// <summary>
/// Login com a conta corporativa ja conectada no Windows, via broker WAM (sem pedir senha). O token fica sob a guarda do
/// proprio sistema (WAM), nao em arquivo do Spot (RNF-09). Permissoes delegadas: User.Read, Files.Read.All, Sites.Read.All.
/// </summary>
internal sealed class MsalAuth : IM365Auth
{
    private static readonly string[] Scopes = { "User.Read", "Files.Read.All", "Sites.Read.All" };
    private readonly IPublicClientApplication? _app;

    public MsalAuth(string? clientId, string? tenantId)
    {
        if (string.IsNullOrWhiteSpace(clientId)) return;
        _app = PublicClientApplicationBuilder.Create(clientId)
            .WithAuthority(AzureCloudInstance.AzurePublic, string.IsNullOrWhiteSpace(tenantId) ? "organizations" : tenantId)
            .WithBroker(new BrokerOptions(BrokerOptions.OperatingSystems.Windows))
            .WithParentActivityOrWindow(() => Native.GetDesktopWindow())
            .WithDefaultRedirectUri()
            .Build();
    }

    public bool IsConfigured => _app is not null;

    public async Task<string?> TryGetTokenSilentAsync(CancellationToken ct)
    {
        if (_app is null) return null;
        try
        {
            var r = await _app.AcquireTokenSilent(Scopes, PublicClientApplication.OperatingSystemAccount).ExecuteAsync(ct).ConfigureAwait(false);
            return r.AccessToken;
        }
        catch (MsalUiRequiredException) { return null; }
        catch (MsalException) { return null; }   // consentimento pendente, sem rede, conta ausente...
    }

    public async Task<string?> SignInAsync(CancellationToken ct)
    {
        if (_app is null) return null;
        try
        {
            var r = await _app.AcquireTokenInteractive(Scopes).WithAccount(PublicClientApplication.OperatingSystemAccount).ExecuteAsync(ct).ConfigureAwait(false);
            return r.AccessToken;
        }
        catch (MsalException) { return null; }
    }
}
