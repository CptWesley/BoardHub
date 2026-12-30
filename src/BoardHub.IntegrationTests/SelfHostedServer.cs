using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;

namespace BoardHub.IntegrationTests;

/// <summary>
/// Runs the server of a vendor in a container and fills it with the <see cref="Scenario"/>. To add a vendor, derive from this
/// and from <see cref="SelfHostedTests{TServer}"/>.
/// </summary>
public abstract class SelfHostedServer : IAsyncLifetime
{
    /// <summary>
    /// Whether to leave the container running for the next run, instead of removing it. Off by default, as it occupies memory
    /// until it is removed by hand.
    /// </summary>
    private static readonly bool Reuse = Environment.GetEnvironmentVariable("BOARDHUB_REUSE_CONTAINERS") == "true";

    private HttpClient? _client;
    private IContainer? _container;

    public Uri BaseAddress
    {
        get => field ?? throw NotStarted();
        private set;
    }

    public Scenario Scenario
    {
        get => field ?? throw NotStarted();
        private set;
    }

    /// <summary>The image, with the tag of an exact version, so that it is downloaded once and results are reproducible.</summary>
    protected abstract string Image { get; }

    /// <summary>The name of the container when it is reused.</summary>
    protected abstract string Name { get; }

    /// <summary>The port the server listens on inside the container.</summary>
    protected abstract int ContainerPort { get; }

    /// <summary>The port on the host when the container is reused; otherwise any free port is used.</summary>
    protected abstract int ReusePort { get; }

    /// <summary>A path that anyone can get as soon as the server is ready.</summary>
    protected abstract string ReadyPath { get; }

    protected IContainer Container => _container ?? throw NotStarted();

    /// <summary>Creates a platform for this server.</summary>
    /// <param name="token">The token to authenticate with; null for anonymous access.</param>
    /// <param name="cache">The cache; null for none.</param>
    public abstract IPlatform CreatePlatform(string? token, IPlatformRequestCache? cache = null);

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // Servers put their own address in links, so it has to be known before they start.
        // ponytail: assumes Docker publishes ports on this machine; use the host of the container to support remote engines.
        var port = Reuse ? ReusePort : GetFreePort();
        BaseAddress = new Uri($"http://localhost:{port}/");
        _client = new HttpClient { BaseAddress = BaseAddress };

        var builder = Configure(new ContainerBuilder(Image))
            .WithPortBinding(port, ContainerPort)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
                request => request.ForPort((ushort)ContainerPort).ForPath(ReadyPath),
                wait => wait.WithTimeout(TimeSpan.FromMinutes(15))));
        if (Reuse)
            builder = builder.WithReuse(true).WithName(Name);

        _container = builder.Build();
        await _container.StartAsync(cancellationToken);
        Scenario = await SeedAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();

        // Disposing a reusable container stops it, after which starting it again takes about as long as creating one.
        if (_container is not null && !Reuse)
            await _container.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    /// <summary>Adds the settings of the vendor, which must be the same on every run for the container to be reused.</summary>
    protected abstract ContainerBuilder Configure(ContainerBuilder builder);

    /// <summary>
    /// Creates a new workspace with everything in the <see cref="Scenario"/>, and waits until the server has processed it. A
    /// reused server still has the workspaces of earlier runs.
    /// </summary>
    protected abstract Task<Scenario> SeedAsync(CancellationToken cancellationToken);

    /// <summary>Sets the token for the requests of <see cref="SendAsync"/>.</summary>
    protected void Authenticate(string token) =>
        Client().DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    /// <summary>Whether a GET request succeeds with the current token.</summary>
    protected async Task<bool> CanGetAsync(string path, CancellationToken cancellationToken)
    {
        using var response = await Client().GetAsync(path, cancellationToken);
        return response.IsSuccessStatusCode;
    }

    protected Task<JsonElement> GetAsync(string path, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, path, null, cancellationToken);

    protected Task<JsonElement> PostAsync(string path, object body, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, path, body, cancellationToken);

    /// <summary>Sends a request to the API of the vendor and returns the JSON of the response, which can be empty.</summary>
    protected async Task<JsonElement> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await Client().SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"{method} {path} failed with {response.StatusCode}: {content}");

        return content.Length == 0 ? default : JsonElement.Parse(content);
    }

    /// <summary>Repeats a request until its result is as expected, for what servers process in the background.</summary>
    protected static async Task<JsonElement> WaitForAsync(
        Func<Task<JsonElement>> send, Func<JsonElement, bool> isReady, CancellationToken cancellationToken)
    {
        JsonElement result = default;
        for (var attempt = 0; attempt < 120; attempt++)
        {
            result = await send();
            if (isReady(result))
                return result;

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }

        throw new TimeoutException($"The server did not finish processing. Last response: {result}");
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static InvalidOperationException NotStarted() => new("The server has not started.");

    private HttpClient Client() => _client ?? throw NotStarted();
}
