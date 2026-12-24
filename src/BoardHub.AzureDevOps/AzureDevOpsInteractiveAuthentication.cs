using System.Net;
using System.Net.Http.Headers;
using BoardHub.Core;
using BoardHub.Core.Internal;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensibility;

namespace BoardHub.AzureDevOps;

/// <summary>
/// Lets a user sign in to Microsoft Entra with the default browser of this device, through MSAL. The first request opens
/// it and waits until the user is done; so does a later one when the session has ended and can't be renewed. A closed
/// browser goes unnoticed, so cancel the request to stop waiting. Tokens are only kept in memory, so share one instance
/// between platforms. Personal Microsoft accounts are not supported; use a personal access token.
/// </summary>
public sealed class AzureDevOpsInteractiveAuthentication : IAzureDevOpsAuthentication
{
    // The fixed ID of Azure DevOps in every tenant, with the permissions of the app registration.
    private static readonly string[] Scopes = ["499b84ac-1321-427f-aa17-267ca6975798/.default"];

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IPublicClientApplication _application;
    private readonly ICustomWebUi? _webUi;
    private IAccount? _account;

    /// <param name="clientId">
    /// The client ID of an Entra app registration that has the redirect URI http://localhost for mobile and desktop
    /// applications, and the delegated Azure DevOps permissions vso.work and vso.code.
    /// </param>
    /// <param name="tenant">
    /// The ID or domain of the tenant to sign in to. The default accepts any work or school account, which requires a
    /// multitenant app registration.
    /// </param>
    public AzureDevOpsInteractiveAuthentication(string clientId, string tenant = "organizations")
        : this(clientId, tenant, SharedHttpClientFactory.CreateClient, null)
    {
    }

    /// <param name="webUi">Replaces the browser.</param>
    internal AzureDevOpsInteractiveAuthentication(
        string clientId, string tenant, Func<HttpClient> createClient, ICustomWebUi? webUi)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new ArgumentException("The client ID is empty.", nameof(clientId));
        if (string.IsNullOrWhiteSpace(tenant))
            throw new ArgumentException("The tenant is empty.", nameof(tenant));

        _webUi = webUi;
        _application = PublicClientApplicationBuilder.Create(clientId)
            .WithAuthority($"https://login.microsoftonline.com/{Uri.EscapeDataString(tenant)}")
            // MSAL listens on a free port, which Entra ignores for localhost.
            .WithRedirectUri("http://localhost")
            .WithHttpClientFactory(new HttpClientFactory(createClient))
            .Build();
    }

    public async Task AuthenticateAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // MSAL would open a browser for each concurrent request.
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await AcquireTokenAsync(cancellationToken).ConfigureAwait(false);
            _account = result.Account;
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", result.AccessToken);
        }
        catch (MsalException exception)
        {
            throw new PlatformException(
                $"The sign-in to Microsoft Entra failed: {exception.Message}",
                exception is MsalServiceException { StatusCode: > 0 and var status } ? (HttpStatusCode)status : null,
                exception);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<AuthenticationResult> AcquireTokenAsync(CancellationToken cancellationToken)
    {
        string? claims = null;
        if (_account is not null)
        {
            try
            {
                // Returns the cached token, or renews it when it is about to expire.
                return await _application.AcquireTokenSilent(Scopes, _account)
                    .ExecuteAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (MsalUiRequiredException exception)
            {
                // What the user still has to prove, such as a second factor.
                claims = exception.Claims;
            }
        }

        var builder = _application.AcquireTokenInteractive(Scopes).WithAccount(_account).WithClaims(claims);
        // On .NET Framework, MSAL would otherwise show an embedded Internet Explorer.
        builder = _webUi is null ? builder.WithUseEmbeddedWebView(false) : builder.WithCustomWebUi(_webUi);
        return await builder.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed class HttpClientFactory(Func<HttpClient> createClient) : IMsalHttpClientFactory
    {
        public HttpClient GetHttpClient() => createClient();
    }
}
