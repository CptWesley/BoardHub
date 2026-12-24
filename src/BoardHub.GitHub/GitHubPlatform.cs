using System.Text.Json;
using BoardHub.Core;
using BoardHub.Core.Internal;

namespace BoardHub.GitHub;

/// <summary>Reads issues and pull requests from github.com. Workspaces are repositories: "owner/repository".</summary>
public sealed class GitHubPlatform : IPlatform
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly WebApiClient _api;

    public GitHubPlatform(IGitHubAuthentication authentication)
        : this(authentication, SharedHttpClientFactory.CreateClient)
    {
    }

    internal GitHubPlatform(IGitHubAuthentication authentication, Func<HttpClient> createClient)
    {
        if (authentication is null)
            throw new ArgumentNullException(nameof(authentication));

        _api = new WebApiClient(new Uri("https://api.github.com/"), JsonOptions, PrepareRequestAsync, createClient);

        Task PrepareRequestAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.UserAgent.ParseAdd("BoardHub");
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            return authentication.AuthenticateAsync(request, cancellationToken);
        }
    }

    public string Name => "GitHub";

    public async Task<IWorkspace?> GetWorkspaceAsync(string path, CancellationToken cancellationToken = default)
    {
        var (owner, name) = Parsing.WorkspacePath(path, "owner/repository");
        var repository = await _api.FindAsync<RepositoryDto>(
            $"repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}", cancellationToken).ConfigureAwait(false);
        return repository is null ? null : new GitHubWorkspace(_api, repository);
    }
}
