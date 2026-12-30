using BoardHub.Core;
using BoardHub.Core.Internal;
using BoardHub.Gitea.Internal;

namespace BoardHub.Gitea;

/// <summary>
/// Reads issues and pull requests from gitea.com or another Gitea instance. Workspaces are repositories: "owner/repository".
/// </summary>
public sealed class GiteaPlatform : IPlatform
{
    internal static readonly Uri DefaultAddress = new("https://gitea.com/");

    private readonly WebApiClient _api;

    /// <summary>Initializes a new instance of the <see cref="GiteaPlatform"/> class.</summary>
    /// <param name="options">The options; null for the defaults, which give anonymous access to gitea.com without a cache.</param>
    /// <exception cref="ArgumentException">The base address is not an absolute HTTP address.</exception>
    public GiteaPlatform(GiteaPlatformOptions? options = null)
        : this(options, SharedHttpClientFactory.CreateClient)
    {
    }

    internal GiteaPlatform(GiteaPlatformOptions? options, Func<HttpClient> createClient) => _api = GiteaApi.CreateClient(
        Parsing.BaseAddress(options?.BaseAddress ?? DefaultAddress, nameof(options)),
        options?.Authentication is { } authentication ? authentication.AuthenticateAsync : null,
        options?.Cache,
        options?.TimeProvider,
        createClient);

    /// <inheritdoc/>
    public string Name => "Gitea";

    /// <inheritdoc/>
    public Task<IWorkspace?> GetWorkspaceAsync(string path, CancellationToken cancellationToken = default) =>
        GiteaApi.FindWorkspaceAsync(_api, path, cancellationToken);
}
