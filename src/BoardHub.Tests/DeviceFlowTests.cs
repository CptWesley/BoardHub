using BoardHub.AzureDevOps;
using BoardHub.Core;
using BoardHub.Gitea;
using BoardHub.GitHub;
using BoardHub.GitLab;
using System.Net;

namespace BoardHub.Tests;

public class DeviceFlowTests
{
    private const string GitHubCode = "POST /login/device/code";
    private const string GitHubToken = "POST /login/oauth/access_token";
    private const string EntraCode = "POST /contoso.com/oauth2/v2.0/devicecode";
    private const string EntraToken = "POST /contoso.com/oauth2/v2.0/token";
    private const string Code = """
        {"device_code":"device","user_code":"WDJB-MJHT","verification_uri":"https://github.com/login/device","expires_in":900,"interval":5}
        """;

    private const string Pending = """{"error":"authorization_pending"}""";

    private readonly StubServer _server = new();
    private readonly List<DeviceCodePrompt> _prompts = [];
    private readonly StubTimeProvider _time = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private GitHubDeviceFlowAuthentication CreateGitHub(Uri? address = null) =>
        new("client", PromptAsync, "repo", address, _server.CreateClient);

    private Task PromptAsync(DeviceCodePrompt prompt, CancellationToken cancellationToken)
    {
        _prompts.Add(prompt);
        return Task.CompletedTask;
    }

    private async Task<string?> AuthenticateAsync(IGitHubAuthentication authentication)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/");
        await authentication.AuthenticateAsync(request, _time, Token);
        return request.Headers.Authorization?.ToString();
    }

    [Fact]
    public async Task GitHub_PromptsOnceAndPollsAtTheRequestedPace()
    {
        _server
            .On(GitHubCode, Code)
            .On(GitHubToken, Pending)
            .On(GitHubToken, """{"error":"slow_down","interval":10}""")
            .On(GitHubToken, """{"access_token":"a","token_type":"bearer","scope":"repo"}""");
        var authentication = CreateGitHub();

        var headers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => AuthenticateAsync(authentication)));

        Assert.All(headers, header => Assert.Equal("Bearer a", header));
        Assert.Equal([5, 5, 10], _time.Delays);
        var prompt = Assert.Single(_prompts);
        Assert.Equal("WDJB-MJHT", prompt.UserCode);
        Assert.Equal("https://github.com/login/device", prompt.VerificationUri.AbsoluteUri);
        Assert.Equal("client_id=client&scope=repo", _server.Requests[0].Body);
        Assert.Equal(
            "client_id=client&grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Adevice_code&device_code=device",
            _server.Requests[1].Body);
    }

    [Fact]
    public async Task ExpiredToken_IsRefreshedWithTheLatestRefreshToken()
    {
        _server
            .On(GitHubCode, Code)
            .On(GitHubToken, """{"access_token":"a","expires_in":0,"refresh_token":"r1"}""")
            .On(GitHubToken, """{"access_token":"b","expires_in":0,"refresh_token":"r2"}""")
            .On(GitHubToken, """{"access_token":"c","expires_in":28800,"refresh_token":"r3"}""");
        var authentication = CreateGitHub();

        Assert.Equal("Bearer a", await AuthenticateAsync(authentication));
        Assert.Equal("Bearer b", await AuthenticateAsync(authentication));
        Assert.Equal("Bearer c", await AuthenticateAsync(authentication));
        Assert.Equal("Bearer c", await AuthenticateAsync(authentication));

        Assert.Single(_prompts);
        Assert.Contains("refresh_token=r1", _server.Requests[2].Body);
        Assert.Contains("refresh_token=r2", _server.Requests[3].Body);
    }

    [Fact]
    public async Task Token_IsRefreshedFiveMinutesBeforeItExpires()
    {
        _server
            .On(GitHubCode, Code)
            .On(GitHubToken, """{"access_token":"a","expires_in":3600,"refresh_token":"r"}""")
            .On(GitHubToken, """{"access_token":"b"}""");
        var authentication = CreateGitHub();
        await AuthenticateAsync(authentication);

        _time.Now += TimeSpan.FromSeconds(3299);
        Assert.Equal("Bearer a", await AuthenticateAsync(authentication));

        _time.Now += TimeSpan.FromSeconds(1);
        Assert.Equal("Bearer b", await AuthenticateAsync(authentication));
    }

    [Fact]
    public async Task RejectedRefreshToken_PromptsAgain()
    {
        _server
            .On(GitHubCode, Code).On(GitHubToken, """{"access_token":"a","expires_in":0,"refresh_token":"r"}""")
            .On(GitHubToken, """{"error":"bad_refresh_token"}""")
            .On(GitHubCode, Code).On(GitHubToken, """{"access_token":"b"}""");
        var authentication = CreateGitHub();

        await AuthenticateAsync(authentication);

        Assert.Equal("Bearer b", await AuthenticateAsync(authentication));
        Assert.Equal(2, _prompts.Count);
    }

    [Fact]
    public async Task OutageDuringRefresh_KeepsTheSession()
    {
        _server
            .On(GitHubCode, Code).On(GitHubToken, """{"access_token":"a","expires_in":0,"refresh_token":"r"}""")
            .On(GitHubToken, "<html>", HttpStatusCode.BadGateway, type: "text/html")
            .On(GitHubToken, """{"access_token":"b"}""");
        var authentication = CreateGitHub();
        await AuthenticateAsync(authentication);

        var exception = await Assert.ThrowsAsync<PlatformException>(() => AuthenticateAsync(authentication));

        Assert.Equal(HttpStatusCode.BadGateway, exception.StatusCode);
        Assert.Equal("Bearer b", await AuthenticateAsync(authentication));
        Assert.Single(_prompts);
    }

    [Fact]
    public async Task DeniedSignIn_FailsWithTheReason()
    {
        _server.On(GitHubCode, Code).On(GitHubToken, """{"error":"access_denied","error_description":"The user said no."}""");

        var exception = await Assert.ThrowsAsync<PlatformException>(() => AuthenticateAsync(CreateGitHub()));

        Assert.Contains("The user said no.", exception.Message);
    }

    [Fact]
    public async Task UnknownClient_FailsWithoutPrompting()
    {
        _server.On(GitHubCode, """{"error":"Not Found"}""", HttpStatusCode.NotFound);

        await Assert.ThrowsAsync<PlatformException>(() => AuthenticateAsync(CreateGitHub()));

        Assert.Empty(_prompts);
    }

    [Fact]
    public async Task AzureDevOps_SignsInToTheTenantWhenTheFirstRequestIsSent()
    {
        _server
            .On(EntraCode, Code)
            .On(EntraToken, Pending, HttpStatusCode.BadRequest)
            .On(EntraToken, """{"access_token":"a","token_type":"Bearer","expires_in":3599,"refresh_token":"r"}""")
            .On("GET /org/_apis/projects/p?api-version=7.1", """{"name":"p"}""");
        var platform = new AzureDevOpsPlatform(
            new()
            {
                Authentication = new AzureDevOpsDeviceFlowAuthentication(
                    "client", PromptAsync, "contoso.com", _server.CreateClient),
                TimeProvider = _time,
            },
            _server.CreateClient);
        Assert.Empty(_server.Requests);

        Assert.NotNull(await platform.GetWorkspaceAsync("org/p", Token));

        Assert.Single(_prompts);
        Assert.Equal(
            "client_id=client&scope=499b84ac-1321-427f-aa17-267ca6975798%2F.default+offline_access",
            _server.Requests[0].Body);
        Assert.Equal("Bearer a", _server.Requests.Last().Authorization);
        Assert.Equal([5, 5], _time.Delays);
        Assert.Equal(_time.Now.AddSeconds(900), _prompts[0].ExpiresAt);
    }

    [Fact]
    public async Task GitHub_SignsInWithTheClockOfThePlatform()
    {
        _server
            .On(GitHubCode, Code)
            .On(GitHubToken, """{"access_token":"a"}""")
            .On("GET /repos/o/r", """{"full_name":"o/r","html_url":"https://github.com/o/r"}""");
        var platform = new GitHubPlatform(
            new() { Authentication = CreateGitHub(), TimeProvider = _time }, _server.CreateClient);

        Assert.NotNull(await platform.GetWorkspaceAsync("o/r", Token));

        Assert.Equal([5], _time.Delays);
        Assert.Equal(_time.Now.AddSeconds(900), Assert.Single(_prompts).ExpiresAt);
    }

    [Fact]
    public async Task GitHub_SignsInToTheServerOfThePlatform()
    {
        var address = new Uri("https://github.example");
        _server
            .On(GitHubCode, Code)
            .On(GitHubToken, """{"access_token":"a"}""")
            .On("GET /api/v3/repos/o/r", """{"full_name":"o/r","html_url":"https://github.example/o/r"}""");
        var platform = new GitHubPlatform(
            new() { BaseAddress = address, Authentication = CreateGitHub(address), TimeProvider = _time }, _server.CreateClient);

        Assert.NotNull(await platform.GetWorkspaceAsync("o/r", Token));

        Assert.All(_server.Hosts, host => Assert.Equal("github.example", host));
        Assert.Equal("Bearer a", _server.Requests.Last().Authorization);
    }

    [Fact]
    public async Task GitLab_SignsInToTheInstanceOfThePlatform()
    {
        const string token = "POST /lab/oauth/token";
        var address = new Uri("https://git.example/lab");
        _server
            .On("POST /lab/oauth/authorize_device", Code)
            .On(token, Pending, HttpStatusCode.BadRequest)
            .On(token, """{"access_token":"a","token_type":"Bearer","expires_in":7200,"refresh_token":"r"}""")
            .On("GET /lab/api/v4/projects/g%2Fp", """{"id":1,"path_with_namespace":"g/p","web_url":"https://git.example/lab/g/p"}""");
        var platform = new GitLabPlatform(
            new()
            {
                BaseAddress = address,
                Authentication = new GitLabDeviceFlowAuthentication("client", PromptAsync, "read_api", address, _server.CreateClient),
                TimeProvider = _time,
            },
            _server.CreateClient);

        Assert.NotNull(await platform.GetWorkspaceAsync("g/p", Token));

        Assert.Single(_prompts);
        Assert.Equal("client_id=client&scope=read_api", _server.Requests[0].Body);
        Assert.Equal("Bearer a", _server.Requests.Last().Authorization);
    }

    [Fact]
    public async Task Gitea_SignsInToTheInstanceOfThePlatform()
    {
        const string token = "POST /code/login/oauth/access_token";
        var address = new Uri("https://git.example/code");
        _server
            .On("POST /code/login/oauth/device_authorization", Code)
            .On(token, Pending, HttpStatusCode.BadRequest)
            .On(token, """{"access_token":"a","token_type":"bearer","expires_in":3600,"refresh_token":"r"}""")
            .On("GET /code/api/v1/repos/o/r", """{"full_name":"o/r","html_url":"https://git.example/code/o/r"}""");
        var platform = new GiteaPlatform(
            new()
            {
                BaseAddress = address,
                Authentication = new GiteaDeviceFlowAuthentication(
                    "client", PromptAsync, "read:repository read:issue", address, _server.CreateClient),
                TimeProvider = _time,
            },
            _server.CreateClient);

        Assert.NotNull(await platform.GetWorkspaceAsync("o/r", Token));

        Assert.Single(_prompts);
        Assert.Equal("client_id=client&scope=read%3Arepository+read%3Aissue", _server.Requests[0].Body);
        Assert.Equal("Bearer a", _server.Requests.Last().Authorization);
    }

    /// <summary>A clock that only moves when a test says so. Waits are recorded and end right away.</summary>
    private sealed class StubTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 01, 01, 00, 00, 00, TimeSpan.Zero);

        public List<double> Delays { get; } = [];

        public override DateTimeOffset GetUtcNow() => Now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Delays.Add(dueTime.TotalSeconds);
            return base.CreateTimer(callback, state, TimeSpan.Zero, period);
        }
    }
}
