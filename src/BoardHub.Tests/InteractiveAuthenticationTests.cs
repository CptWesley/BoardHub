using System.Net;
using System.Text;
using System.Web;
using BoardHub.AzureDevOps;
using BoardHub.Core;
using Microsoft.Identity.Client.Extensibility;

namespace BoardHub.Tests;

public class InteractiveAuthenticationTests
{
    private const string ClientId = "11111111-1111-1111-1111-111111111111";
    private const string Tenant = "22222222-2222-2222-2222-222222222222";
    private const string RefreshEndpoint = $"POST /{Tenant}/oauth2/v2.0/token";
    private const string SignInEndpoint = RefreshEndpoint + "?haschrome=1";
    private const string Discovery =
        "GET /common/discovery/instance?api-version=1.1&authorization_endpoint=https%3A%2F%2Flogin.microsoftonline.com%2F"
        + Tenant + "%2Foauth2%2Fv2.0%2Fauthorize";

    private readonly StubServer _server = new();
    private readonly StubBrowser _browser = new();

    public InteractiveAuthenticationTests()
    {
        _server.On(Discovery, """
            {
              "tenant_discovery_endpoint": "https://login.microsoftonline.com/common/.well-known/openid-configuration",
              "metadata": [{
                "preferred_network": "login.microsoftonline.com",
                "preferred_cache": "login.windows.net",
                "aliases": ["login.microsoftonline.com", "login.windows.net"]
              }]
            }
            """);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private AzureDevOpsInteractiveAuthentication Create() => new(ClientId, Tenant, _server.CreateClient, _browser);

    private static async Task<string?> AuthenticateAsync(AzureDevOpsInteractiveAuthentication authentication)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://dev.azure.com/");
        await authentication.AuthenticateAsync(request, Token);
        return request.Headers.Authorization?.ToString();
    }

    private static string Tokens(string accessToken, int expiresIn = 3599)
    {
        var clientInfo = Encode($$"""{"uid":"user","utid":"{{Tenant}}"}""");
        var idToken = $"{Encode("""{"alg":"none"}""")}.{Encode($$"""{"oid":"user","sub":"user","tid":"{{Tenant}}","preferred_username":"user@contoso.com"}""")}.";
        return $$"""
            {
              "token_type": "Bearer", "scope": "499b84ac-1321-427f-aa17-267ca6975798/.default", "expires_in": {{expiresIn}},
              "access_token": "{{accessToken}}", "refresh_token": "refresh", "id_token": "{{idToken}}", "client_info": "{{clientInfo}}"
            }
            """;

        static string Encode(string json) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    [Fact]
    public async Task ConcurrentRequests_ShareOneSignIn()
    {
        _server
            .On(SignInEndpoint, Tokens("a"))
            .On("GET /org/_apis/projects/p?api-version=7.1", """{"name":"p"}""")
            .On("GET /org/_apis/projects/p?api-version=7.1", """{"name":"p"}""");
        var platform = new AzureDevOpsPlatform(Create(), _server.CreateClient);
        Assert.Empty(_server.Requests);

        await Task.WhenAll(platform.GetWorkspaceAsync("org/p", Token), platform.GetWorkspaceAsync("org/p", Token));

        var query = HttpUtility.ParseQueryString(Assert.Single(_browser.Opened).Query);
        Assert.Equal(ClientId, query["client_id"]);
        Assert.Contains("499b84ac-1321-427f-aa17-267ca6975798/.default", query["scope"]);
        Assert.Contains("offline_access", query["scope"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal(["Bearer a", "Bearer a"], _server.Requests.Where(r => r.Request.StartsWith("GET /org")).Select(r => r.Authorization));
    }

    [Fact]
    public async Task ExpiredToken_IsRenewedWithoutTheBrowser()
    {
        _server.On(SignInEndpoint, Tokens("a", expiresIn: 1)).On(RefreshEndpoint, Tokens("b"));
        var authentication = Create();

        Assert.Equal("Bearer a", await AuthenticateAsync(authentication));
        Assert.Equal("Bearer b", await AuthenticateAsync(authentication));
        Assert.Equal("Bearer b", await AuthenticateAsync(authentication));

        Assert.Single(_browser.Opened);
    }

    [Fact]
    public async Task EndedSession_OpensTheBrowserAgainForTheSameUser()
    {
        _server
            .On(SignInEndpoint, Tokens("a", expiresIn: 1))
            .On(RefreshEndpoint, """{"error":"invalid_grant","error_description":"Expired."}""", HttpStatusCode.BadRequest)
            .On(SignInEndpoint, Tokens("b"));
        var authentication = Create();
        await AuthenticateAsync(authentication);

        Assert.Equal("Bearer b", await AuthenticateAsync(authentication));

        Assert.Equal(2, _browser.Opened.Count);
        Assert.Equal("user@contoso.com", HttpUtility.ParseQueryString(_browser.Opened[1].Query)["login_hint"]);
    }

    [Fact]
    public async Task RejectedSignIn_FailsWithTheReason()
    {
        _server.On(
            SignInEndpoint, """{"error":"invalid_client","error_description":"Unknown application."}""", HttpStatusCode.Unauthorized);

        var exception = await Assert.ThrowsAsync<PlatformException>(() => AuthenticateAsync(Create()));

        Assert.Contains("Unknown application.", exception.Message);
        Assert.Equal(HttpStatusCode.Unauthorized, exception.StatusCode);
    }

    /// <summary>Signs in right away.</summary>
    private sealed class StubBrowser : ICustomWebUi
    {
        public List<Uri> Opened { get; } = [];

        public async Task<Uri> AcquireAuthorizationCodeAsync(Uri authorizationUri, Uri redirectUri, CancellationToken cancellationToken)
        {
            Opened.Add(authorizationUri);
            await Task.Yield();
            var state = HttpUtility.ParseQueryString(authorizationUri.Query)["state"];
            return new Uri($"{redirectUri}?code=code&state={Uri.EscapeDataString(state!)}");
        }
    }
}
