using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Text.Json;

namespace BoardHub.Gitea;

/// <summary>
/// Reads issues and pull requests from gitea.com or another Gitea instance. Workspaces are repositories: "owner/repository".
/// </summary>
public sealed class GiteaPlatform : IPlatform
{
    internal static readonly Uri DefaultAddress = new("https://gitea.com/");

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly WebApiClient _api;

    /// <summary>Initializes a new instance of the <see cref="GiteaPlatform"/> class.</summary>
    /// <param name="options">The options; null for the defaults, which give anonymous access to gitea.com without a cache.</param>
    /// <exception cref="ArgumentException">The base address is not an absolute HTTP address.</exception>
    public GiteaPlatform(GiteaPlatformOptions? options = null)
        : this(options, SharedHttpClientFactory.CreateClient)
    {
    }

    internal GiteaPlatform(GiteaPlatformOptions? options, Func<HttpClient> createClient) => _api = CreateApi(
        Parsing.BaseAddress(options?.BaseAddress ?? DefaultAddress, nameof(options)),
        options?.Authentication is { } authentication ? authentication.AuthenticateAsync : null,
        options?.Cache,
        options?.TimeProvider,
        createClient);

    /// <inheritdoc/>
    public string Name => "Gitea";

    /// <inheritdoc/>
    public Task<IWorkspace?> GetWorkspaceAsync(string path, CancellationToken cancellationToken = default) =>
        FindWorkspaceAsync(_api, path, cancellationToken);

    /// <summary>Creates the client for an instance of Gitea or Forgejo, which have the same API.</summary>
    internal static WebApiClient CreateApi(
        Uri baseAddress,
        Func<HttpRequestMessage, TimeProvider, CancellationToken, Task>? authenticateAsync,
        IPlatformRequestCache? cache,
        TimeProvider? timeProvider,
        Func<HttpClient> createClient)
    {
        var clock = timeProvider ?? TimeProvider.System;
        return new WebApiClient(new Uri(baseAddress, "api/v1/"), JsonOptions, PrepareRequestAsync, createClient, clock, cache);

        Task PrepareRequestAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.UserAgent.ParseAdd("BoardHub");
            return authenticateAsync?.Invoke(request, clock, cancellationToken) ?? Task.CompletedTask;
        }
    }

    internal static async Task<IWorkspace?> FindWorkspaceAsync(WebApiClient api, string path, CancellationToken cancellationToken)
    {
        var (owner, name) = Parsing.WorkspacePath(path, "owner/repository");
        var repository = await api.FindAsync<RepositoryDto>(
            $"repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}", cancellationToken).ConfigureAwait(false);
        return repository is null ? null : new GiteaWorkspace(api, repository);
    }
}
