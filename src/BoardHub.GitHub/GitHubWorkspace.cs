using BoardHub.Core;
using BoardHub.Core.Internal;
using System.Runtime.CompilerServices;

namespace BoardHub.GitHub;

internal sealed class GitHubWorkspace(WebApiClient api, RepositoryDto repository) : IWorkspace
{
    public string Path => repository.FullName;

    public string Name => repository.Name;

    public string? Description => repository.Description;

    public Uri Url { get; } = new(repository.HtmlUrl);

    public async IAsyncEnumerable<IWorkItem> GetWorkItemsAsync(
        WorkItemState? state = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var filter = state switch
        {
            WorkItemState.Open => "open",
            WorkItemState.Closed => "closed",
            _ => "all",
        };

        var issues = api.GetPagedAsync<IssueDto>($"repos/{Path}/issues?state={filter}&per_page=100", cancellationToken);
        await foreach (var issue in issues.ConfigureAwait(false))
        {
            // GitHub lists every pull request as an issue too.
            if (issue.PullRequest is null)
                yield return new GitHubWorkItem(api, issue);
        }
    }

    public async Task<IWorkItem?> GetWorkItemAsync(string id, CancellationToken cancellationToken = default)
    {
        var issue = await api.FindAsync<IssueDto>(
            $"repos/{Path}/issues/{Parsing.ItemNumber(id)}", cancellationToken).ConfigureAwait(false);
        return issue is null || issue.PullRequest is not null ? null : new GitHubWorkItem(api, issue);
    }

    public async IAsyncEnumerable<IPullRequest> GetPullRequestsAsync(
        PullRequestState? state = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var filter = state switch
        {
            null => "all",
            PullRequestState.Open => "open",
            _ => "closed",
        };

        var pulls = api.GetPagedAsync<PullRequestDto>($"repos/{Path}/pulls?state={filter}&per_page=100", cancellationToken);
        await foreach (var pull in pulls.ConfigureAwait(false))
        {
            // To GitHub, merged is a form of closed.
            var pullRequest = new GitHubPullRequest(api, repository, pull);
            if (state is null || pullRequest.State == state)
                yield return pullRequest;
        }
    }

    public async Task<IPullRequest?> GetPullRequestAsync(string id, CancellationToken cancellationToken = default)
    {
        var pull = await api.FindAsync<PullRequestDto>(
            $"repos/{Path}/pulls/{Parsing.ItemNumber(id)}", cancellationToken).ConfigureAwait(false);
        return pull is null ? null : new GitHubPullRequest(api, repository, pull);
    }

    // Not an iterator itself, so that an invalid hash is reported right away instead of when enumerating.
    public IAsyncEnumerable<IPullRequest> GetPullRequestsByCommitAsync(string commitHash, CancellationToken cancellationToken = default) =>
        // From the shortest abbreviation Git allows to a full SHA-256 hash; SHA-1 hashes have 40 characters.
        FindPullRequestsByCommitAsync(Parsing.CommitHash(commitHash, 4, 64), cancellationToken);

    private async IAsyncEnumerable<IPullRequest> FindPullRequestsByCommitAsync(
        string hash,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        List<PullRequestDto> pulls;
        try
        {
            pulls = await api.GetAllPagesAsync<PullRequestDto>(
                $"repos/{Path}/commits/{hash}/pulls?per_page=100", cancellationToken).ConfigureAwait(false);
        }
        catch (PlatformException exception) when ((int?)exception.StatusCode == 422)
        {
            // Unlike for other resources, this is how GitHub reports that the commit does not exist.
            yield break;
        }

        // For a commit in a fork, GitHub returns the pull requests of the upstream repository.
        foreach (var pull in pulls.OrderByDescending(pull => pull.CreatedAt))
            yield return new GitHubPullRequest(api, pull.Base.Repo ?? repository, pull);
    }
}
