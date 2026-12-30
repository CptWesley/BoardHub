using BoardHub.Core;
using BoardHub.Core.Internal;
using BoardHub.Gitea;

namespace BoardHub.Forgejo;

/// <summary>
/// Reads issues and pull requests from codeberg.org or another Forgejo instance. Workspaces are repositories:
/// "owner/repository".
/// </summary>
public sealed class ForgejoPlatform : IPlatform
{
    private static readonly Uri DefaultAddress = new("https://codeberg.org/");

    private readonly WebApiClient _api;

    /// <summary>Initializes a new instance of the <see cref="ForgejoPlatform"/> class.</summary>
    /// <param name="options">The options; null for the defaults, which give anonymous access to codeberg.org without a cache.</param>
    /// <exception cref="ArgumentException">The base address is not an absolute HTTP address.</exception>
    public ForgejoPlatform(ForgejoPlatformOptions? options = null)
        : this(options, SharedHttpClientFactory.CreateClient)
    {
    }

    internal ForgejoPlatform(ForgejoPlatformOptions? options, Func<HttpClient> createClient) => _api = GiteaPlatform.CreateApi(
        Parsing.BaseAddress(options?.BaseAddress ?? DefaultAddress, nameof(options)),
        options?.Authentication is { } authentication ? authentication.AuthenticateAsync : null,
        options?.Cache,
        options?.TimeProvider,
        createClient);

    /// <inheritdoc/>
    public string Name => "Forgejo";

    /// <inheritdoc/>
    public Task<IWorkspace?> GetWorkspaceAsync(string path, CancellationToken cancellationToken = default) =>
        GiteaPlatform.FindWorkspaceAsync(_api, path, cancellationToken);
}
