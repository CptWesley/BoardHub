using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Text.Json;

namespace BoardHub.GitHub;

/// <summary>
/// Reads issues and pull requests from github.com or a GitHub Enterprise Server. Workspaces are repositories:
/// "owner/repository".
/// </summary>
public sealed class GitHubPlatform : IPlatform
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly WebApiClient _api;

    /// <summary>Initializes a new instance of the <see cref="GitHubPlatform"/> class.</summary>
    /// <param name="options">The options; null for the defaults, which give anonymous access to github.com without a cache.</param>
    /// <exception cref="ArgumentException">The base address is not an absolute HTTP address.</exception>
    public GitHubPlatform(GitHubPlatformOptions? options = null)
        : this(options, SharedHttpClientFactory.CreateClient)
    {
    }

    internal GitHubPlatform(GitHubPlatformOptions? options, Func<HttpClient> createClient)
    {
        var authentication = options?.Authentication;
        var timeProvider = options?.TimeProvider ?? TimeProvider.System;
        var address = GitHubAddress.GetApi(GitHubAddress.Normalize(options?.BaseAddress, nameof(options)));
        _api = new WebApiClient(address, JsonOptions, PrepareRequestAsync, createClient, timeProvider, authentication is null, options?.Cache);

        Task PrepareRequestAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.UserAgent.ParseAdd("BoardHub");
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            return authentication?.AuthenticateAsync(request, timeProvider, cancellationToken) ?? Task.CompletedTask;
        }
    }

    /// <inheritdoc/>
    public string Name => "GitHub";

    /// <inheritdoc/>
    public async Task<IWorkspace?> GetWorkspaceAsync(string path, CancellationToken cancellationToken = default)
    {
        var (owner, name) = Parsing.WorkspacePath(path, "owner/repository");
        var repository = await _api.FindAsync<RepositoryDto>(
            $"repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}", cancellationToken).ConfigureAwait(false);
        return repository is null ? null : new GitHubWorkspace(_api, repository);
    }
}
