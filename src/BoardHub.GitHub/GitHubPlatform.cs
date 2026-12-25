using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Text.Json;

namespace BoardHub.GitHub;

/// <summary>Reads issues and pull requests from github.com. Workspaces are repositories: "owner/repository".</summary>
public sealed class GitHubPlatform : IPlatform
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly WebApiClient _api;

    /// <summary>Initializes a new instance of the <see cref="GitHubPlatform"/> class.</summary>
    /// <param name="authentication">
    /// Authenticates the requests; null for anonymous access, which only reaches public repositories and has a low rate limit.
    /// </param>
    /// <param name="cache">Keeps responses to avoid repeated requests; null to send every request.</param>
    public GitHubPlatform(IGitHubAuthentication? authentication = null, IPlatformRequestCache? cache = null)
        : this(authentication, SharedHttpClientFactory.CreateClient, cache)
    {
    }

    internal GitHubPlatform(
        IGitHubAuthentication? authentication,
        Func<HttpClient> createClient,
        IPlatformRequestCache? cache = null)
    {
        _api = new WebApiClient(new Uri("https://api.github.com/"), JsonOptions, PrepareRequestAsync, createClient, cache);

        Task PrepareRequestAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.UserAgent.ParseAdd("BoardHub");
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            return authentication?.AuthenticateAsync(request, cancellationToken) ?? Task.CompletedTask;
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
